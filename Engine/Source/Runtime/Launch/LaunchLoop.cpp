#pragma warning(disable : 4996)
#include <chrono>
#include <cstdlib>

#include "Common/PlatformMisc.h"
#include "Common/VspPathBuilder.h"
#include "Common/VspPaths.h"
#include "Core/Core.h"
#include "Core/Diagnostics/ErrorHandling.h"
#include "Core/Engine.h"
#include "Core/EngineServices.h"
#include "Core/Json/JsonReader.h"
#include "Core/Logging/Log.h"
#include "Core/Logging/LogBackend.h"
#include "Core/String/VspStringFormat.h"
#include "Core/Output/OutputDevice.h"
#include "Core/String/VspString.h"
#include "Editor/EditorEngine.h"

#include "LaunchPlatform.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "Launch";

	// -------------------------------------------------------------------------
	// Command line parsing
	// -------------------------------------------------------------------------

	struct LaunchOptions
	{
		VspString sWindowTitle = "Vsp Engine";
		uint32 uWindowWidth = 1280;
		uint32 uWindowHeight = 720;
		uint32 uMaxFrameCount = 0;             // 0 = unlimited
		float fFixedDeltaMilliseconds = 0.0f;    // 0 = wall clock; > 0 = fixed frame step (deterministic runs)
		bool bShowErrorDialog = true;            // false = write errors to the log only (automation)
		bool bAllowCursorLock = true;            // false = never take the user's pointer (automation)
		bool bIsEditorHostRequested = false;     // true = the editor IS the application (VspEditor.dll is the game assembly)
		VspString sPathConfigurationPath;        // explicit VspPaths.json; empty = search for it
		VspString sEngineAssemblyPath;           // defaults to the configured location
		VspString sAssemblyPath;                 // defaults to the configured location (game Assembly)
		VspString sRuntimeConfigPath;            // defaults to the configured location
		VspString sDotNetRootPath;               // defaults to the configured location
		ArrayList<GameEngineConfig::KeySimulationStep> KeySimulationSteps;
		ArrayList<GameEngineConfig::MouseSimulationStep> MouseSimulationSteps;
		ArrayList<GameEngineConfig::ResizeSimulationStep> ResizeSimulationSteps;
		uint32 uResizeScriptCursorMilliseconds = 1500;   // First synthetic resize fires 1500 ms in.
		uint32 uKeyScriptCursorMilliseconds = 800;   // First synthetic key fires 800 ms in.
		uint32 uMouseScriptCursorMilliseconds = 800; // First synthetic mouse move fires 800 ms in.
		ArrayList<GameEngineConfig::FrameCapture> FrameCaptures;
	};

	// Parses "VK:DURATION" into a key-simulation step (VK decimal or 0x hex).
	static bool ParseKeySimulationValue(const wchar_t* pValue, GameEngineConfig::KeySimulationStep& outStep)
	{
		if (pValue == nullptr)
		{
			return false;
		}

		VspString sValue(pValue);
		const size_t nColonIndex = sValue.Find(":");
		if (nColonIndex == VspString::InvalidIndex)
		{
			return false;
		}

		VspString sKeyPart = sValue.GetSubString(0, nColonIndex);
		VspString sDurationPart = sValue.GetSubString(nColonIndex + 1, sValue.GetByteLength() - nColonIndex - 1);

		outStep.uVirtualKeyCode = static_cast<uint32>(wcstoul(sKeyPart.ToWideText().GetData(), nullptr, 0));
		outStep.uHoldMilliseconds = static_cast<uint32>(wcstoul(sDurationPart.ToWideText().GetData(), nullptr, 10));
		return true;
	}

	// Parses "X:Y" or "X:Y:MS" into a synthetic mouse-move step (client
	// coordinates, and optionally the elapsed-time offset it fires at).
	static bool ParseMouseSimulationValue(const wchar_t* pValue, GameEngineConfig::MouseSimulationStep& outStep)
	{
		if (pValue == nullptr)
		{
			return false;
		}

		VspString sValue(pValue);
		const size_t nXColonIndex = sValue.Find(":");
		if (nXColonIndex == VspString::InvalidIndex)
		{
			return false;
		}

		const size_t nYColonIndex = sValue.Find(":", nXColonIndex + 1);
		const size_t nYEndIndex = (nYColonIndex == VspString::InvalidIndex) ? sValue.GetByteLength() : nYColonIndex;

		VspString sXPart = sValue.GetSubString(0, nXColonIndex);
		VspString sYPart = sValue.GetSubString(nXColonIndex + 1, nYEndIndex - nXColonIndex - 1);

		outStep.nClientX = static_cast<int32>(wcstol(sXPart.ToWideText().GetData(), nullptr, 10));
		outStep.nClientY = static_cast<int32>(wcstol(sYPart.ToWideText().GetData(), nullptr, 10));

		// The optional third field pins the step to an elapsed-time offset
		// instead of the running cursor, which is how a test places a mouse move
		// between two key presses.
		if (nYColonIndex != VspString::InvalidIndex)
		{
			VspString sTimePart = sValue.GetSubString(nYColonIndex + 1, sValue.GetByteLength() - nYColonIndex - 1);
			outStep.uStartMilliseconds = static_cast<uint32>(wcstoul(sTimePart.ToWideText().GetData(), nullptr, 10));
			outStep.bHasExplicitStartTime = true;
		}
		return true;
	}

	// Parses "WIDTHxHEIGHT" or "WIDTHxHEIGHT:MS" into a scheduled window resize.
	// Both spellings of the separator are accepted ("x" and "X"), because a size
	// is written both ways in the wild.
	static bool ParseResizeSimulationValue(const wchar_t* pValue, GameEngineConfig::ResizeSimulationStep& outStep)
	{
		if (pValue == nullptr)
		{
			return false;
		}

		VspString sValue(pValue);
		const size_t nSeparatorIndex = sValue.Find("x") != VspString::InvalidIndex
			? sValue.Find("x")
			: sValue.Find("X");
		if (nSeparatorIndex == VspString::InvalidIndex)
		{
			return false;
		}

		const size_t nTimeIndex = sValue.Find(":", nSeparatorIndex + 1);
		const size_t nHeightEndIndex =
			(nTimeIndex == VspString::InvalidIndex) ? sValue.GetByteLength() : nTimeIndex;

		const VspString sWidthPart = sValue.GetSubString(0, nSeparatorIndex);
		const VspString sHeightPart =
			sValue.GetSubString(nSeparatorIndex + 1, nHeightEndIndex - nSeparatorIndex - 1);
		if (sWidthPart.IsEmpty() || sHeightPart.IsEmpty())
		{
			return false;
		}

		outStep.uClientWidth = static_cast<uint32>(wcstoul(sWidthPart.ToWideText().GetData(), nullptr, 10));
		outStep.uClientHeight = static_cast<uint32>(wcstoul(sHeightPart.ToWideText().GetData(), nullptr, 10));
		if (outStep.uClientWidth == 0 || outStep.uClientHeight == 0)
		{
			return false;
		}

		if (nTimeIndex != VspString::InvalidIndex)
		{
			const VspString sTimePart =
				sValue.GetSubString(nTimeIndex + 1, sValue.GetByteLength() - nTimeIndex - 1);
			outStep.uStartMilliseconds = static_cast<uint32>(wcstoul(sTimePart.ToWideText().GetData(), nullptr, 10));
		}
		return true;
	}

	// Parses "FRAME:PATH" into a capture request.
	static bool ParseCaptureValue(const wchar_t* pValue, GameEngineConfig::FrameCapture& outCapture)
	{
		if (pValue == nullptr)
		{
			return false;
		}

		VspString sValue(pValue);
		const size_t nColonIndex = sValue.Find(":");
		if (nColonIndex == VspString::InvalidIndex)
		{
			return false;
		}

		VspString sFramePart = sValue.GetSubString(0, nColonIndex);
		outCapture.uFrameIndex = static_cast<uint32>(wcstoul(sFramePart.ToWideText().GetData(), nullptr, 10));
		outCapture.sFilePath = sValue.GetSubString(nColonIndex + 1, sValue.GetByteLength() - nColonIndex - 1);
		return true;
	}

	// Handles both "--frames=N" and "--frames N" forms.
	static const wchar_t* ReadValueAfter(const wchar_t* pArgument, const wchar_t* pOptionName)
	{
		const wchar_t* pMatch = wcsstr(pArgument, pOptionName);
		if (pMatch != pArgument)
		{
			return nullptr;
		}
		return pArgument + wcslen(pOptionName);
	}

	// Splits one command line argument into its option NAME and the value written
	// into it ("--width=800" -> "--width" + "800"). An argument with no "=" comes
	// back as the name alone with an empty value, which is the shape a flag has and
	// the shape a value option has until the caller supplies the next argument.
	static void SplitCommandLineArgument(const wchar_t* pArgument, VspString& outOptionName, VspString& outInlineValue)
	{
		const VspString sArgument(pArgument);
		const size_t nEqualsIndex = sArgument.Find("=");
		if (nEqualsIndex == VspString::InvalidIndex)
		{
			outOptionName = sArgument;
			outInlineValue = VspString();
			return;
		}

		outOptionName = sArgument.GetSubString(0, nEqualsIndex);
		outInlineValue = sArgument.GetSubString(nEqualsIndex + 1, sArgument.GetByteLength() - nEqualsIndex - 1);
	}

	// True for every option this host knows.
	static bool IsKnownCommandLineOption(const VspString& sOptionName)
	{
		static constexpr const char* k_pKnownOptionNames[] =
		{
			"--frames", "--width", "--height", "--fixed-delta-time", "--title",
			"--engine-assembly", "--assembly", "--runtime-config", "--dotnet-root",
			"--paths",
			"--key", "--mouse", "--capture", "--resize", "--silent", "--no-cursor-lock",
			"--editor",
		};

		for (const char* pKnownName : k_pKnownOptionNames)
		{
			if (sOptionName.Equals(pKnownName))
			{
				return true;
			}
		}
		return false;
	}

	// ONE TABLE for both spellings of a value option: "--width=800" and "--width 800"
	// are the same option, so which of them the caller typed is the parser concern
	// and never a second list of names that can drift from the first.
	static bool DoesOptionTakeTheNextArgument(const VspString& sOptionName)
	{
		static constexpr const char* k_pValueOptionNames[] =
		{
			"--frames", "--width", "--height", "--fixed-delta-time", "--title",
			"--engine-assembly", "--assembly", "--runtime-config", "--dotnet-root",
			"--paths", "--key", "--mouse", "--capture", "--resize",
		};

		for (const char* pOptionName : k_pValueOptionNames)
		{
			if (sOptionName.Equals(pOptionName))
			{
				return true;
			}
		}
		return false;
	}

	// THE ONE PLACE AN OPTION IS APPLIED. The parser hands over the name and the
	// value, having taken the value either from the argument itself ("--width=800")
	// or from the argument after it ("--width 800"), so no field of LaunchOptions is
	// ever written from two places and the two spellings cannot disagree.
	static void ApplyCommandLineOption(LaunchOptions& options, const VspString& sOptionName, const VspString& sValue)
	{
		// ---- The flags: they carry no value and take none ----
		if (sOptionName.Equals("--silent"))
		{
			options.bShowErrorDialog = false;
			return;
		}
		if (sOptionName.Equals("--editor"))
		{
			// START THE EDITOR ITSELF. This run has no game: the editor assembly
			// (VspEditor.dll) becomes the application of the run, so what the window
			// shows is the editor and nothing else. VspCore EditorEngine decides what
			// that means; this only says that it was asked for.
			options.bIsEditorHostRequested = true;
			return;
		}
		if (sOptionName.Equals("--no-cursor-lock"))
		{
			// An automated run happens on the desktop of a person: it must not hide
			// their pointer or move it to the middle of a window.
			options.bAllowCursorLock = false;
			return;
		}

		if (!DoesOptionTakeTheNextArgument(sOptionName))
		{
			// A typo used to be accepted in silence, which made "--widht=800" look like
			// it worked. Every argument the host does not know is reported, by name.
			LOG_WARNING(kLogTag, "The command line option '{}' is not known and is ignored.", sOptionName.GetData());
			return;
		}

		// A value option the parser could not take a value for. It is reported rather
		// than applied with a value nobody typed.
		if (sValue.IsEmpty())
		{
			LOG_ERROR(kLogTag, "The command line option '{}' was given without a value; the option is ignored.",
				sOptionName.GetData());
			return;
		}

		// The wide text LIVES in this local for the whole call: ToWideText returns an
		// owning buffer by value, so a pointer taken from a temporary would dangle the
		// moment the temporary died.
		const ArrayList<wchar_t> wideValue = sValue.ToWideText();
		const wchar_t* pValue = wideValue.GetData();

		if (sOptionName.Equals("--frames"))
		{
			options.uMaxFrameCount = static_cast<uint32>(wcstoul(pValue, nullptr, 10));
		}
		else if (sOptionName.Equals("--width"))
		{
			options.uWindowWidth = static_cast<uint32>(wcstoul(pValue, nullptr, 10));
		}
		else if (sOptionName.Equals("--height"))
		{
			options.uWindowHeight = static_cast<uint32>(wcstoul(pValue, nullptr, 10));
		}
		else if (sOptionName.Equals("--fixed-delta-time"))
		{
			options.fFixedDeltaMilliseconds = static_cast<float>(wcstod(pValue, nullptr));
		}
		else if (sOptionName.Equals("--title"))
		{
			options.sWindowTitle = sValue;
		}
		else if (sOptionName.Equals("--engine-assembly"))
		{
			options.sEngineAssemblyPath = sValue;
		}
		else if (sOptionName.Equals("--assembly"))
		{
			options.sAssemblyPath = sValue;
		}
		else if (sOptionName.Equals("--runtime-config"))
		{
			options.sRuntimeConfigPath = sValue;
		}
		else if (sOptionName.Equals("--dotnet-root"))
		{
			options.sDotNetRootPath = sValue;
		}
		else if (sOptionName.Equals("--paths"))
		{
			// WHERE the run looks: the parser takes this one in its own first pass (see
			// RunLaunchLoop), so by the time the whole command line is applied the value
			// is already the one the run will use.
			options.sPathConfigurationPath = sValue;
		}
		else if (sOptionName.Equals("--key"))
		{
			GameEngineConfig::KeySimulationStep step;
			if (ParseKeySimulationValue(pValue, step))
			{
				step.uStartMilliseconds = options.uKeyScriptCursorMilliseconds;
				options.uKeyScriptCursorMilliseconds += step.uHoldMilliseconds + 300;
				options.KeySimulationSteps.Add(step);
			}
			else
			{
				// A malformed schedule used to be dropped in silence, which made a typo
				// look like a key that never fired.
				LOG_ERROR(kLogTag, "--key expects VKCODE:HOLD_MS, got '{}'; the step is ignored.", sValue.GetData());
			}
		}
		else if (sOptionName.Equals("--mouse"))
		{
			GameEngineConfig::MouseSimulationStep mouseStep;
			if (ParseMouseSimulationValue(pValue, mouseStep))
			{
				if (!mouseStep.bHasExplicitStartTime)
				{
					mouseStep.uStartMilliseconds = options.uMouseScriptCursorMilliseconds;
					options.uMouseScriptCursorMilliseconds += 100;
				}
				options.MouseSimulationSteps.Add(mouseStep);
			}
			else
			{
				LOG_ERROR(kLogTag, "--mouse expects X:Y[:START_MS], got '{}'; the step is ignored.", sValue.GetData());
			}
		}
		else if (sOptionName.Equals("--resize"))
		{
			// "WIDTHxHEIGHT[:START_MS]" - the client size the window is resized to, and
			// when. The moment is on the ENGINE clock, so a fixed-step run resizes at
			// the same frame on every machine.
			GameEngineConfig::ResizeSimulationStep resizeStep;
			if (ParseResizeSimulationValue(pValue, resizeStep))
			{
				if (resizeStep.uStartMilliseconds == 0)
				{
					resizeStep.uStartMilliseconds = options.uResizeScriptCursorMilliseconds;
					options.uResizeScriptCursorMilliseconds += 500;
				}
				options.ResizeSimulationSteps.Add(resizeStep);
			}
			else
			{
				LOG_ERROR(kLogTag, "--resize expects WIDTHxHEIGHT[:START_MS], got '{}'; the step is ignored.", sValue.GetData());
			}
		}
		else if (sOptionName.Equals("--capture"))
		{
			GameEngineConfig::FrameCapture capture;
			if (ParseCaptureValue(pValue, capture))
			{
				options.FrameCaptures.Add(capture);
			}
			else
			{
				LOG_ERROR(kLogTag, "--capture expects FRAME:PATH, got '{}'; the capture is ignored.", sValue.GetData());
			}
		}
	}

	// Locates the shipped .NET runtime. WHERE it is is configuration, not code:
	// VspPaths holds the candidate roots (the staged layout next to the executable
	// and the repository's Binaries tree among them) and the name of the directory
	// that has to be there for a root to count - so this function only asks the
	// configuration and reports what it found. --dotnet-root overrides the whole
	// probe.
	static VspString ResolveDefaultDotNetRootPath()
	{
		return VspPaths::Get().ResolveDotNetRoot();
	}

	// -------------------------------------------------------------------------
	// The launch configuration (launch.json)
	// -------------------------------------------------------------------------
	// WHERE a run starts is data, not code: the host reads this file from
	// <run directory>/Resource/launch.json before it parses the command line, so
	// the window it opens, the .NET runtime root and the assemblies it loads can
	// be pinned by a deployment without recompiling the host.
	//
	// The FILE is found through VspPaths (ResolveLaunchConfigurationPath), which
	// already knows that "Resource" means the copy staged next to the executable
	// and then the repository's own. A run without the file is still a run: every
	// member keeps the value it already had, and the host says so.
	//
	// Nothing throws: an unreadable or malformed document is reported where it is
	// detected and the built-in defaults stay in place.

	// Replaces one string member, but only when the member is present, is a
	// string and is not empty - which is how "not configured" is spelled in the
	// file without erasing a path the engine already resolved.
	static void ApplyOptionalStringMember(const JsonValue& object, const char* pMemberName, VspString& outValue)
	{
		const JsonValue& value = object[pMemberName];
		if (!value.IsValid() || value.GetType() != JsonValue::Type::String)
		{
			return;
		}

		if (!value.GetString().IsEmpty())
		{
			outValue = value.GetString();
		}
	}

	static void ApplyLaunchConfigurationFile(const VspString& sConfigurationFilePath, LaunchOptions& options)
	{
		if (sConfigurationFilePath.IsEmpty())
		{
			LOG_INFO(kLogTag, "No launch configuration is present; the built-in launch defaults are used.");
			return;
		}

		JsonValue configuration;
		VspString sErrorText;
		if (!JsonReader::ParseFile(sConfigurationFilePath, configuration, sErrorText))
		{
			LOG_ERROR(kLogTag, "The launch configuration '{}' could not be read: {}",
				sConfigurationFilePath.GetData(), sErrorText.GetData());
			return;
		}

		const JsonValue& window = configuration["window"];
		ApplyOptionalStringMember(window, "title", options.sWindowTitle);
		options.uWindowWidth = window.GetMemberUInt32("width", options.uWindowWidth);
		options.uWindowHeight = window.GetMemberUInt32("height", options.uWindowHeight);
		options.bAllowCursorLock = window.GetMemberBool("allowCursorLock", options.bAllowCursorLock);
		options.bShowErrorDialog = window.GetMemberBool("showErrorDialog", options.bShowErrorDialog);

		// Top level, beside "window" and "runtime": whether the editor IS the run (a
		// standalone editor host has no game).
		options.bIsEditorHostRequested = configuration.GetMemberBool("editorHost", options.bIsEditorHostRequested);

		const JsonValue& runtime = configuration["runtime"];
		ApplyOptionalStringMember(runtime, "dotNetRoot", options.sDotNetRootPath);
		ApplyOptionalStringMember(runtime, "engineAssembly", options.sEngineAssemblyPath);
		ApplyOptionalStringMember(runtime, "gameAssembly", options.sAssemblyPath);
		ApplyOptionalStringMember(runtime, "runtimeConfig", options.sRuntimeConfigPath);

		const JsonValue& startup = configuration["startup"];
		options.uMaxFrameCount = startup.GetMemberUInt32("maxFrameCount", options.uMaxFrameCount);
		options.fFixedDeltaMilliseconds = startup.GetMemberFloat("fixedDeltaMilliseconds", options.fFixedDeltaMilliseconds);

		// A scheduled step is listed in the order it fires; the command line
		// appends to whatever the file scheduled, so a test can keep its file and
		// add one step of its own.
		const JsonValue& keySteps = startup["keySteps"];
		for (uint32 uIndex = 0; uIndex < keySteps.GetElementCount(); ++uIndex)
		{
			const JsonValue& step = keySteps.GetElement(uIndex);
			GameEngineConfig::KeySimulationStep keyStep;
			keyStep.uVirtualKeyCode = step.GetMemberUInt32("virtualKey", 0);
			keyStep.uHoldMilliseconds = step.GetMemberUInt32("holdMilliseconds", 0);
			keyStep.uStartMilliseconds = step.GetMemberUInt32("startMilliseconds", 0);
			options.KeySimulationSteps.Add(keyStep);
		}

		const JsonValue& mouseSteps = startup["mouseSteps"];
		for (uint32 uIndex = 0; uIndex < mouseSteps.GetElementCount(); ++uIndex)
		{
			const JsonValue& step = mouseSteps.GetElement(uIndex);
			GameEngineConfig::MouseSimulationStep mouseStep;
			mouseStep.nClientX = step.GetMemberInt("clientX", 0);
			mouseStep.nClientY = step.GetMemberInt("clientY", 0);
			mouseStep.uStartMilliseconds = step.GetMemberUInt32("startMilliseconds", 0);
			mouseStep.bHasExplicitStartTime = true;
			options.MouseSimulationSteps.Add(mouseStep);
		}

		const JsonValue& frameCaptures = startup["frameCaptures"];
		for (uint32 uIndex = 0; uIndex < frameCaptures.GetElementCount(); ++uIndex)
		{
			const JsonValue& capture = frameCaptures.GetElement(uIndex);
			GameEngineConfig::FrameCapture frameCapture;
			frameCapture.uFrameIndex = capture.GetMemberUInt32("frameIndex", UINT32_MAX);
			frameCapture.sFilePath = capture.GetMemberString("filePath", "");
			options.FrameCaptures.Add(frameCapture);
		}

		LOG_INFO(kLogTag, "Launch configuration '{}' loaded ({}x{} window, {} key step(s), {} mouse step(s), {} capture(s)).",
			sConfigurationFilePath.GetData(), options.uWindowWidth, options.uWindowHeight,
			options.KeySimulationSteps.GetSize(), options.MouseSimulationSteps.GetSize(), options.FrameCaptures.GetSize());
	}

	// -------------------------------------------------------------------------
	// Main loop
	// -------------------------------------------------------------------------

	int32 RunLaunchLoop(int32 nArgumentCount, wchar_t** pArguments)
	{
		LaunchOptions options;

		// WHERE the run looks is configuration, not code: the path file is read
		// before anything else, and every path below comes out of it. The command
		// line is scanned for --paths FIRST so a run can point at a file of its
		// own; without it the configuration is searched for next to the executable
		// and in the repository tree.
		for (int32 nIndex = 1; nIndex < nArgumentCount; ++nIndex)
		{
			VspString sOptionName;
			VspString sInlineValue;
			SplitCommandLineArgument(pArguments[nIndex], sOptionName, sInlineValue);
			if (!sOptionName.Equals("--paths"))
			{
				continue;
			}

			if (!sInlineValue.IsEmpty())
			{
				options.sPathConfigurationPath = sInlineValue;
			}
			else if (nIndex + 1 < nArgumentCount)
			{
				options.sPathConfigurationPath = VspString(pArguments[nIndex + 1]);
				++nIndex;
			}
		}

		VspPaths::Get().Initialize(options.sPathConfigurationPath);

		// Default paths come from the configuration; the platform-specific lookup
		// of the executable directory itself is encapsulated in Common/PlatformMisc.
		options.sEngineAssemblyPath = VspPaths::Get().ResolveEngineAssemblyPath();
		options.sAssemblyPath = VspPaths::Get().ResolveGameAssemblyPath();
		options.sRuntimeConfigPath = VspPaths::Get().ResolveRuntimeConfigPath();
		options.sDotNetRootPath = ResolveDefaultDotNetRootPath();

		// Wire up the replaceable logging backends: debugger, console and a
		// log file next to the executable. Backends are plain borrowed
		// pointers registered with the Log facade, so the output targets can
		// be swapped at any time.
		//
		// This happens BEFORE the launch configuration and the command line are
		// read, so a typo in either is reported through a backend that already
		// exists instead of being dropped on the floor.
		OutputDeviceRegistry& deviceRegistry = OutputDeviceRegistry::Get();
		static FileOutputDevice s_FileOutputDevice;
		static MemoryOutputDevice s_MemoryOutputDevice;
#if !defined(NDEBUG)
		static OutputDeviceLogBackend s_DebugLogBackend(deviceRegistry.FindDeviceByName("Debug"));
#endif
		static OutputDeviceLogBackend s_ConsoleLogBackend(deviceRegistry.FindDeviceByName("Console"));
		static OutputDeviceLogBackend s_FileLogBackend(&s_FileOutputDevice);
		static OutputDeviceLogBackend s_MemoryLogBackend(&s_MemoryOutputDevice);

#if !defined(NDEBUG)
		// A DEBUG build logs to every target it can reach - the debugger, the
		// console and a file - because a developer running the engine wants to read
		// what happened afterwards.
		Log::AddBackend(&s_DebugLogBackend);
		Log::AddBackend(&s_ConsoleLogBackend);
#else
		// A RELEASE build has NO DebugOutputDevice (a shipping machine has no
		// debugger attached) and leaves NO log file behind for an ordinary run: the
		// console still shows the engine working, and everything else is kept in
		// memory until the process exits ABNORMALLY (ProcessFailedExit), which is
		// the only time a log is worth keeping. The device is registered under its
		// stable name so that exit path can find it.
		Log::AddBackend(&s_ConsoleLogBackend);
		Log::AddBackend(&s_MemoryLogBackend);
		deviceRegistry.RegisterDevice(&s_MemoryOutputDevice);
#endif

#if !defined(NDEBUG)
		// The clock is READ and CHECKED: localtime returns null when the value it
		// is given cannot be represented, and dereferencing that was undefined
		// behaviour on a machine whose clock is out of range. A run that cannot
		// name its own start time still runs - the log file is simply named after
		// the fallback below.
		VspString sTimeStampText("unknown-time");
		const time_t nNowTime = time(nullptr);
		if (nNowTime != static_cast<time_t>(-1))
		{
			const tm* pLocalTime = localtime(&nNowTime);
			if (pLocalTime != nullptr)
			{
				sTimeStampText = VspFormat::Format("{:04}-{:02}-{:02}-{:02}-{:02}-{:02}",
					pLocalTime->tm_year + 1900, pLocalTime->tm_mon + 1, pLocalTime->tm_mday,
					pLocalTime->tm_hour, pLocalTime->tm_min, pLocalTime->tm_sec);
			}
			else
			{
				LOG_WARNING(kLogTag, "The system clock could not be converted to local time; the log file uses a fallback name.");
			}
		}
		else
		{
			LOG_WARNING(kLogTag, "The system clock could not be read; the log file uses a fallback name.");
		}

		// THE LOG IS THE RUN'S OWN. A name built from the second a run started in is
		// not unique - two runs started in the same second would append to ONE file,
		// and a caller that reads "the newest log" would then be reading the run
		// before it, deliberate errors and all. The process id is what makes the name
		// unique, and it comes from the platform facade rather than from a platform
		// header here.
		const uint64 uProcessId = PlatformMisc::GetCurrentProcessId();
		const VspString sLogFileName = uProcessId != 0
			? VspFormat::Format("{}-{}.log", sTimeStampText.GetData(), uProcessId)
			: sTimeStampText + ".log";
		const VspString sLogFilePath = VspPathBuilder(VspPaths::Get().GetLogDirectory())
			.ToPathWith(sLogFileName);
		if (s_FileOutputDevice.Open(sLogFilePath))
		{
			Log::AddBackend(&s_FileLogBackend);
		}
		else
		{
			LOG_WARNING(kLogTag, "Failed to open the log file {}; file logging is disabled.", sLogFilePath.GetData());
		}
#endif   // !NDEBUG

		// The file first, the command line second: an explicit flag is the
		// override of the deployment's own choice, never the other way round.
		ApplyLaunchConfigurationFile(VspPaths::Get().ResolveLaunchConfigurationPath(), options);

		// ONE PASS over the command line. Each argument is split into its option name and
		// whatever value it carried; an option that takes its value from the NEXT
		// argument consumes it here, and the loop moves past it. There is no second
		// table of names and no second chain of "else if" - the duplication that used to
		// let "--width=800" and "--width 800" be two implementations of one option.
		for (int32 nIndex = 1; nIndex < nArgumentCount; ++nIndex)
		{
			VspString sOptionName;
			VspString sInlineValue;
			SplitCommandLineArgument(pArguments[nIndex], sOptionName, sInlineValue);

			VspString sValue = sInlineValue;
			if (sValue.IsEmpty() && DoesOptionTakeTheNextArgument(sOptionName) && nIndex + 1 < nArgumentCount)
			{
				sValue = VspString(pArguments[nIndex + 1]);
				++nIndex;
			}

			ApplyCommandLineOption(options, sOptionName, sValue);
		}

		// --silent also disables the fatal crash prompt (automation mode).
		Log::SetCrashPromptEnabled(options.bShowErrorDialog);

		// Enumerate ("get") the available output devices and report them.
		for (uint32 uIndex = 0; uIndex < deviceRegistry.GetDeviceCount(); ++uIndex)
		{
			LOG_INFO(kLogTag, "Available output device [{}]: {}", uIndex, deviceRegistry.GetDeviceAt(uIndex)->GetDeviceName());
		}

		// WHERE A RUN BECOMES THE EDITOR. The core decides what "host the editor" means
		// - which assembly is the application and what the window is called - and the
		// host only reports what it was asked for. A run that asked and cannot have it
		// is told why, and carries on as the game it configured rather than as
		// something it is not.
		if (EditorEngine::Get().ApplyLaunchDefaults(
			options.bIsEditorHostRequested, options.sAssemblyPath, options.sWindowTitle))
		{
			LOG_INFO(kLogTag, "Launch is hosting the editor; the editor's codecs, project and views are the run.");
		}

		LOG_INFO(kLogTag, "Launch starting (engine assembly: {}, game assembly: {}, dotnet root: {}).",
			options.sEngineAssemblyPath.GetData(), options.sAssemblyPath.GetData(), options.sDotNetRootPath.GetData());

		GameEngineConfig config;
		config.sWindowTitle = options.sWindowTitle;
		config.uWindowWidth = options.uWindowWidth;
		config.uWindowHeight = options.uWindowHeight;
		config.uMaxFrameCount = options.uMaxFrameCount;
		config.fFixedDeltaSeconds = options.fFixedDeltaMilliseconds > 0.0f
			? options.fFixedDeltaMilliseconds / 1000.0f
			: 0.0f;
		config.bAllowCursorLock = options.bAllowCursorLock;
		config.sEngineAssemblyPath = options.sEngineAssemblyPath;
		config.sAssemblyPath = options.sAssemblyPath;
		config.sRuntimeConfigPath = options.sRuntimeConfigPath;
		config.sDotNetRootPath = options.sDotNetRootPath;
		config.KeySimulationSteps = options.KeySimulationSteps;
		config.MouseSimulationSteps = options.MouseSimulationSteps;
		config.ResizeSimulationSteps = options.ResizeSimulationSteps;
		config.FrameCaptures = options.FrameCaptures;

		// The HOST owns the process environment, not the engine: this is the
		// platform entry (Launch/Windows/LaunchPlatformWindows.cpp) putting
		// DOTNET_ROOT in place before the CoreCLR bootstrap runs, so the engine
		// core never has to know how a platform resolves its runtime.
		ApplyLaunchPlatformEnvironment(options.sDotNetRootPath);

		{
			// The engine lives in its own scope: its destructor is what shuts the
			// script host, the renderer and the scene down, and it has to have run
			// before the services those point at are destroyed below.
			GameEngine engine;
			VspString sErrorText;
			if (!engine.Initialize(config, sErrorText))
			{
				// This is the FATAL case the engine's error rule names: the run cannot
				// continue. ProcessFailedExit is what that rule prescribes - it writes
				// the reason with the collected log history, flushes every backend,
				// rejects the crash prompt for an automated run (--silent), saves a
				// RELEASE run's in-memory log to a crash file and terminates with a
				// non-zero exit code. It never returns, so the host's teardown below is
				// deliberately not reached.
				ProcessFailedExit(kLogTag, sErrorText);
			}

			engine.Run();
			LOG_INFO(kLogTag, "Launch exiting cleanly after {} frames.", engine.GetFrameCount());
		}

		Log::Flush();

		// Teardown order is explicit, and it is the host that decides it:
		//   1. the engine's services are destroyed, in reverse creation order, by
		//      the registry - instead of at process exit in an order no one can
		//      see. This is the last thing the engine logs, and it is logged while
		//      the output devices still exist;
		//   2. the log backends stop being registered, because they point at
		//      output devices one of those services owned (Log does not own them).
		EngineServices::ShutdownAll();
		Log::RemoveBackend(&s_MemoryLogBackend);
		Log::RemoveBackend(&s_FileLogBackend);
		Log::RemoveBackend(&s_ConsoleLogBackend);
#if !defined(NDEBUG)
		Log::RemoveBackend(&s_DebugLogBackend);
#endif

		return 0;
	}
}
