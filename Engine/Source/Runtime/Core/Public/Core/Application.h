#pragma once

#include "Core/Core.h"
#include "Core/String/String.h"
#include "Core/Templates/ArrayList.h"

namespace Vsp
{
	struct ApplicationArguments
	{
		String sWindowTitle = "Vsp Engine";
		uint32 uWindowWidth = 1280;
		uint32 uWindowHeight = 720;
		bool bShowErrorDialog = true;
		bool bFatalExit = false;
		String sLogDirectory;

		// DIAGNOSTIC cap on the bindless sampled-image capacity (0 = measure the
		// device). Set before the RHI backend is initialized.
		uint32 uBindlessTextureCapacity = 0;

		// runtimeconfig.json used by hostfxr (staged next to the execution).
		String sRuntimeConfigPath;

		// Directory containing host\ and shared\ (the shipped .NET runtime).
		String sDotNetRootPath;

		// 0 = run until the window closes; > 0 = exit after N frames (smoke tests).
		uint32 uMaxFrameCount = 0;

		// Whether a game may hide the pointer and hold it at the centre of the
		// window (InputManager::CursorMode::Locked).
		bool bAllowCursorLock = true;

		// 0 = advance the frame clock with the wall clock. A positive value
		// advances it by exactly this many seconds every frame instead, which
		// makes an automated run independent of how fast the machine renders.
		float fFixedDeltaSeconds = 0.0f;

		// Automated acceptance-test hooks --------------------------------------
		struct KeySimulationStep
		{
			uint32 uVirtualKeyCode = 0;
			uint32 uHoldMilliseconds = 0;
			uint32 uStartMilliseconds = 0;
		};
		ArrayList<KeySimulationStep> KeySimulationSteps;

		struct MouseSimulationStep
		{
			int32 nClientX = 0;
			int32 nClientY = 0;
			uint32 uStartMilliseconds = 0;
			bool bHasExplicitStartTime = false;
		};
		ArrayList<MouseSimulationStep> MouseSimulationSteps;

		struct ResizeSimulationStep
		{
			uint32 uClientWidth = 0;
			uint32 uClientHeight = 0;
			uint32 uStartMilliseconds = 0;
		};
		ArrayList<ResizeSimulationStep> ResizeSimulationSteps;

		struct FrameCapture
		{
			uint32 uFrameIndex = UINT32_MAX;
			String sFilePath;
		};
		ArrayList<FrameCapture> FrameCaptures;

		void AddInputStep(uint32 type, uint32 valueA, uint32 valueB, uint32 startMilliseconds);

	private:
		uint32 uKeyCursor = 800;
		uint32 uMouseCursor = 800;
		uint32 uResizeCursor = 1500;
	};

	// Startup arguments, executable-relative paths and published window state.
	class RUNTIME_API Application
	{
	public:
		// Window and host settings apply in every build. Launch automation requires Debug.
		static bool ProcessArguments(const wchar_t* pCommandLine, ApplicationArguments& options);
		static bool SetEnvironment(ApplicationArguments& options, bool bLaunched);
		static String ResolvePath(const String& sRelativePath);
		static String GetPath(const String& sName);

		// -------- A game reads --------

		// The window's client area, in pixels. 0 until the engine has published it.
		static uint32 GetWindowWidth();
		static uint32 GetWindowHeight();

		// Width / height, or 0 when the height is 0 - which is what a caller that
		// divides by it wants, instead of an infinity.
		static float GetAspectRatio();

		// The window's title, as the configuration named it.
		static const String& GetWindowTitle();

		// Where the window sits on the desktop, in screen pixels, as the last move
		// event reported it. 0 until the engine has published a position.
		static int32 GetWindowPositionX();
		static int32 GetWindowPositionY();

		// True while the platform window reports focus. It starts true: a run whose
		// window has not said otherwise is the one the user is looking at.
		static bool IsWindowFocused();

		// False once the run has been asked to end, or the window was closed.
		static bool IsRunning();

		// Values are shared with EngineExitReason and the managed AppExit callback.
		enum class ExitReason : int32
		{
			Unknown = 0,
			WindowClosed = 1,
			ApplicationRequest = 2,
			FrameBudget = 3,
			FatalError = 4,
			External = 5,
		};

		// EngineRuntime installs the handler before starting services.
		using ExitRequestHandler = bool (*)(void* pHandlerUserData, ExitReason eReason);

		static void SetExitRequestHandler(ExitRequestHandler pHandler, void* pHandlerUserData);

		// Keep the first reason and finish the frame. Fatal errors stop immediately.
		static bool RequestExit(ExitReason eReason);

		// The compatibility spelling of RequestExit(ExitReason::ApplicationRequest).
		static void RequestExit();

		// The recorded reason, or Unknown before anything asked the run to end.
		static ExitReason GetExitReason();

		// -------- The engine publishes --------
		static void PublishWindowSize(uint32 uWidth, uint32 uHeight);
		static void PublishWindowTitle(const String& sTitle);
		static void PublishWindowPosition(int32 nPositionX, int32 nPositionY);
		static void PublishWindowFocus(bool bIsFocused);
	};
}
