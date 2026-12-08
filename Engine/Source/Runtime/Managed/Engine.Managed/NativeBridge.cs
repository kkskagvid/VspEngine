using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

using VspEngine.Rendering;

namespace VspEngine
{
	/// <summary>
	/// Managed side of the C++ &lt;-&gt; C# interop bridge.
	/// Every entry point is a static method marked with UnmanagedCallersOnly so
	/// the C++ host can fetch a raw function pointer for it through hostfxr
	/// (CoreCLR Hosting API).
	///
	/// Ownership model:
	///   - The C++ host GENERATES the non-negative InstanceID and passes it
	///     into CreateInstance.
	///   - Creating an instance also creates its native scene objects (a
	///     GameObject with its Transform plus the script Component); the host
	///     hands those handles over as well, and the created ScriptBehaviour
	///     stores nothing but the handles. Lifecycle calls pass the object's
	///     GCHandle back, so no instances Dictionary is maintained here.
	///
	/// Assembly model:
	///   - This class lives in Engine.Managed.dll, the first assembly of the
	///     run's manifest and therefore the bootstrap: the host loads it with
	///     hostfxr and asks it for the bridge table.
	///   - LoadAssembly (slot 8) loads ANY further assembly of the manifest -
	///     Engine.Managed.UI.dll, GameAssembly.dll, Editor.dll, ... - into THIS
	///     assembly's own load context, which is the context that holds the
	///     single Engine.Managed.dll copy. Loading them anywhere else would
	///     resolve a second copy of the engine whose ScriptBehaviour /
	///     IGameModule types would not match the bridge's.
	///   - It keeps the list of the assemblies it loaded. ScriptBehaviour types
	///     are enumerated across that whole list (not only one "game assembly"),
	///     and IGameModule is discovered the same way.
	///   - WHEN IGameModule IS DISCOVERED. The host has no "manifest is
	///     complete" call: it only calls slot 8 per assembly and then asks for
	///     script types. Discovery therefore happens LAZILY, on the FIRST one of
	///     GetScriptTypeCount / GetScriptTypeName / CreateInstance - which the
	///     host only asks after it loaded every manifest assembly - so every
	///     assembly's IGameModule (the game's Game, the editor's
	///     EditorGameModule) is seen, wherever in the manifest it sits. A run
	///     whose assemblies declare no IGameModule is legal: it simply renders
	///     nothing until a script installs a pipeline.
	///   - Exceptions never cross the interop boundary: every entry point
	///     contains its failures and reports them through its return value or
	///     the engine log.
	/// </summary>
	public static class NativeBridge
	{
		// The managed modules the host loaded through slot 8, in manifest order.
		// The bootstrap assembly (Engine.Managed.dll itself) is loaded by hostfxr
		// rather than through the table and is therefore NOT in this list.
		private static readonly List<Assembly> loadedAssemblies = new List<Assembly>();

		private static List<Type>? cachedScriptTypes;
		private static IGameModule? gameModule;
		private static bool hasDiscoveredGameModules;

		// The IManagedModule bootstraps this run instantiated, in load order. The
		// ordered-shutdown notification calls their OnUnload exactly once and
		// clears the list; nothing else keeps a module instance alive.
		private static readonly List<IManagedModule> loadedModules = new List<IManagedModule>();

		// The ordered-shutdown notification (M-12) is delivered EXACTLY ONCE per
		// run; the guard is reset when a native host fetches the bridge table,
		// which is the start of a run against this managed image.
		private static bool hasNotifiedAppExit;

		// True once the bridge's load context knows how to find a managed module next
		// to the executable (see EnsureDependencyResolver); the handler must not be
		// added twice, or the same module would be resolved twice.
		private static bool hasHookedDependencyResolver;

		/// <summary>The managed modules the host loaded through this bridge, in manifest order.</summary>
		public static IReadOnlyList<Assembly> LoadedAssemblies => loadedAssemblies;

		// -----------------------------------------------------------------
		// Native entry-point delegates. The C++ host calls these through
		// raw function pointers; the delegates below keep the thunks (and
		// therefore the pointers) alive for the whole process lifetime.
		// -----------------------------------------------------------------

		// NO CallingConvention.StdCall ON THESE DELEGATES. The entry points are
		// [UnmanagedCallersOnly], whose contract is the PLATFORM'S default unmanaged
		// calling convention; an explicit StdCall override disagrees with that
		// wherever the two differ. The default delegate marshalling is exactly the
		// unmanaged convention the attribute promises, so the contract here is the
		// ABSENCE of an override - and the native side's
		// CORECLR_DELEGATE_CALLTYPE says the same thing from its end.
		private delegate IntPtr CreateInstanceDelegate(int instanceId, uint gameObjectHandle, uint transformHandle, uint componentHandle, IntPtr typeNamePtr);

		private delegate int GetScriptTypeCountDelegate();

		private delegate void GetScriptTypeNameDelegate(int typeIndex, IntPtr buffer, int bufferCapacity);

		private delegate void CallLifecycleDelegate(IntPtr handlePtr);

		private delegate void CallLifecycleFixedStepDelegate(IntPtr handlePtr, float fixedDeltaTime);

		private delegate void CallRenderFrameDelegate();

		private delegate int LoadAssemblyDelegate(IntPtr assemblyPathPtr);

		private delegate void ReleaseRenderPipelineDelegate();

		private delegate void NotifyAppExitDelegate(int exitReason);

		private static readonly CreateInstanceDelegate s_CreateInstanceDelegate = CreateInstance;
		private static readonly GetScriptTypeCountDelegate s_GetScriptTypeCountDelegate = GetScriptTypeCount;
		private static readonly GetScriptTypeNameDelegate s_GetScriptTypeNameDelegate = GetScriptTypeName;
		private static readonly CallLifecycleDelegate s_CallOnInitDelegate = CallOnInit;
		private static readonly CallLifecycleDelegate s_CallOnStartDelegate = CallOnStart;
		private static readonly CallLifecycleDelegate s_CallOnUpdateDelegate = CallOnUpdate;
		private static readonly CallLifecycleDelegate s_CallOnLateUpdateDelegate = CallOnLateUpdate;
		private static readonly CallLifecycleFixedStepDelegate s_CallOnPhysicsUpdateDelegate = CallOnPhysicsUpdate;
		private static readonly CallLifecycleDelegate s_DestroyInstanceDelegate = DestroyInstance;
		private static readonly CallRenderFrameDelegate s_CallRenderFrameDelegate = CallRenderFrame;
		private static readonly LoadAssemblyDelegate s_LoadAssemblyDelegate = LoadAssembly;
		private static readonly ReleaseRenderPipelineDelegate s_ReleaseRenderPipelineDelegate = ReleaseRenderPipeline;
		private static readonly NotifyAppExitDelegate s_NotifyAppExitDelegate = NotifyAppExit;

		// -----------------------------------------------------------------
		// The bridge table (M-03)
		// -----------------------------------------------------------------
		// The table is SELF-DESCRIBING and its layout is mirrored, member for
		// member, in DotnetHost/BridgeFunctions.h:
		//
		//     slot 0      protocol version (BridgeProtocolVersion)
		//     slot 1      function-slot count (BridgeFunctionSlotCount)
		//     slot 2 + n  function slot n, in the order of the table below
		//
		// The native side validates the version, the count and EVERY slot before
		// it calls any of them, and refuses the bootstrap with one log line when
		// they disagree with its own build - so an Engine.Managed.dll staged from
		// another build fails loudly at startup instead of being called through a
		// pointer that does not mean what the host thinks.

		/// <summary>The bridge table protocol version this assembly implements.</summary>
		public const int BridgeProtocolVersion = 2;

		/// <summary>Header slots in front of the functions: [version][function slot count].</summary>
		private const int BridgeHeaderSlotCount = 2;

		/// <summary>Function slots this bridge fills.</summary>
		public const int BridgeFunctionSlotCount = 13;

		/// <summary>Total uintptr_t-wide table slots, header included.</summary>
		public const int BridgeTableSlotCount = BridgeHeaderSlotCount + BridgeFunctionSlotCount;

		/// <summary>
		/// Fills the native entry-point table with pointers to every bridge entry
		/// point, all taken from THIS (the single loaded) copy of
		/// Engine.Managed.dll, and returns the number of slots this bridge needs.
		///
		/// The caller passes its table CAPACITY in slots (header included), so a
		/// table that is too small is answered with the required size instead of
		/// being overrun; the native host checks both numbers before using the
		/// table.
		///
		/// Slot 8 used to mean "load THE game assembly". It now loads ANY assembly
		/// of the manifest (the manifest names them in order, first = the engine),
		/// so its signature and its index are unchanged but its meaning is not.
		/// </summary>
		[UnmanagedCallersOnly(EntryPoint = "GetBridgeFunctionTable")]
		public static int GetBridgeFunctionTable(IntPtr tablePtr, int slotCapacity)
		{
			// A fetch means a native host is starting a run against this bridge:
			// reset the one-shot shutdown guard so THIS run's AppExit is delivered.
			hasNotifiedAppExit = false;

			if (tablePtr == IntPtr.Zero || slotCapacity < BridgeHeaderSlotCount)
			{
				return BridgeTableSlotCount;
			}

			Marshal.WriteIntPtr(tablePtr, 0, new IntPtr(BridgeProtocolVersion));
			Marshal.WriteIntPtr(tablePtr, IntPtr.Size, new IntPtr(BridgeFunctionSlotCount));

			if (slotCapacity < BridgeTableSlotCount)
			{
				// The header above still tells the host WHAT it is talking to, which
				// is what its refusal line reports.
				return BridgeTableSlotCount;
			}

			int slotIndex = BridgeHeaderSlotCount;
			WriteFunctionSlot(tablePtr, slotIndex++, s_CreateInstanceDelegate);
			WriteFunctionSlot(tablePtr, slotIndex++, s_GetScriptTypeCountDelegate);
			WriteFunctionSlot(tablePtr, slotIndex++, s_GetScriptTypeNameDelegate);
			WriteFunctionSlot(tablePtr, slotIndex++, s_CallOnInitDelegate);
			WriteFunctionSlot(tablePtr, slotIndex++, s_CallOnStartDelegate);
			WriteFunctionSlot(tablePtr, slotIndex++, s_CallOnUpdateDelegate);
			WriteFunctionSlot(tablePtr, slotIndex++, s_DestroyInstanceDelegate);
			WriteFunctionSlot(tablePtr, slotIndex++, s_CallRenderFrameDelegate);
			WriteFunctionSlot(tablePtr, slotIndex++, s_LoadAssemblyDelegate);
			WriteFunctionSlot(tablePtr, slotIndex++, s_ReleaseRenderPipelineDelegate);
			WriteFunctionSlot(tablePtr, slotIndex++, s_CallOnLateUpdateDelegate);
			WriteFunctionSlot(tablePtr, slotIndex++, s_CallOnPhysicsUpdateDelegate);
			WriteFunctionSlot(tablePtr, slotIndex++, s_NotifyAppExitDelegate);
			return BridgeTableSlotCount;
		}

		private static void WriteFunctionSlot<TDelegate>(IntPtr tablePtr, int slotIndex, TDelegate entryPoint) where TDelegate : Delegate
		{
			Marshal.WriteIntPtr(tablePtr, slotIndex * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(entryPoint));
		}

		/// <summary>
		/// Loads one managed module of the manifest into THIS assembly's own load
		/// context - the context that holds the single Engine.Managed.dll copy -
		/// and keeps it in <see cref="LoadedAssemblies"/>. Any assembly is
		/// accepted: the engine's UI wrapper, the game assembly, the editor, an
		/// editor plugin. A path that is already loaded is a success and loads
		/// nothing twice. Returns 1 on success, 0 on failure (exceptions are
		/// contained here and reported in the log).
		///
		/// Right after a module is loaded, its <see cref="IManagedModule"/>
		/// bootstraps are called once (Engine.Managed.UI installs the
		/// frame/interface bridge this way); the script-type cache is invalidated,
		/// because a newly loaded assembly may declare more ScriptBehaviour types.
		/// </summary>
		public static int LoadAssembly(IntPtr assemblyPathPtr)
		{
			string? assemblyPath = Marshal.PtrToStringUni(assemblyPathPtr);
			if (string.IsNullOrEmpty(assemblyPath))
			{
				return 0;
			}

			string fullPath;
			try
			{
				fullPath = System.IO.Path.GetFullPath(assemblyPath);
			}
			catch
			{
				return 0;
			}

			if (!System.IO.File.Exists(fullPath))
			{
				LogImpl.VspLog_Error("NativeBridge: the managed module '" + fullPath + "' does not exist.");
				return 0;
			}

			try
			{
				AssemblyLoadContext? bridgeContext =
					AssemblyLoadContext.GetLoadContext(typeof(NativeBridge).Assembly);
				if (bridgeContext == null)
				{
					return 0;
				}

				EnsureDependencyResolver(bridgeContext);

				// The SAME module must not be loaded twice: a second copy would
				// have its own types, and a ScriptBehaviour from it would not be
				// the ScriptBehaviour the bridge knows. A path that is already in
				// the list is the ordinary "the host names a module twice" case,
				// and it is a success.
				foreach (Assembly existingAssembly in loadedAssemblies)
				{
					if (string.Equals(GetAssemblyLocation(existingAssembly), fullPath, StringComparison.OrdinalIgnoreCase))
					{
						return 1;
					}
				}

				Assembly assembly = bridgeContext.LoadFromAssemblyPath(fullPath);
				loadedAssemblies.Add(assembly);
				cachedScriptTypes = null;

				LogImpl.VspLog_Info("NativeBridge: loaded the managed module '" + assembly.GetName().Name
					+ "' from '" + fullPath + "'.");

				RunManagedModules(assembly);
				return 1;
			}
			catch (Exception exception)
			{
				LogImpl.VspLog_Error("NativeBridge: '" + fullPath + "' could not be loaded: " + exception.Message);
				return 0;
			}
		}

		/// <summary>
		/// Runs the module bootstraps of ONE freshly loaded assembly: every
		/// concrete <see cref="IManagedModule"/> it declares gets OnLoad, once.
		/// A module that throws is reported and skipped - one broken module must
		/// not fail the manifest load.
		/// </summary>
		private static void RunManagedModules(Assembly assembly)
		{
			foreach (Type candidateType in GetLoadableTypes(assembly))
			{
				if (!candidateType.IsClass || candidateType.IsAbstract ||
					!typeof(IManagedModule).IsAssignableFrom(candidateType))
				{
					continue;
				}

				try
				{
					IManagedModule? module = Activator.CreateInstance(candidateType, nonPublic: true) as IManagedModule;
					if (module == null)
					{
						continue;
					}
					module.OnLoad();

					// Kept so the ordered shutdown (NotifyAppExit) can call its
					// OnUnload: the module instance exists exactly for this run.
					loadedModules.Add(module);
				}
				catch (Exception exception)
				{
					LogImpl.VspLog_Error("ManagedModule: '" + candidateType.FullName + "' failed to load: "
						+ exception.Message);
				}
			}
		}

		/// <summary>
		/// Every type of an assembly, tolerating one that could not be loaded (a
		/// missing optional dependency): the types that DID load are still useful,
		/// and a manifest assembly must not fail a run because of one bad type.
		/// </summary>
		private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
		{
			try
			{
				return assembly.GetTypes();
			}
			catch (ReflectionTypeLoadException exception)
			{
				return exception.Types.Where(candidateType => candidateType != null)!;
			}
		}

		/// <summary>
		/// Teaches the bridge's load context to find a MANAGED MODULE NEXT TO THE
		/// EXECUTABLE by name.
		///
		/// The native host hands the runtime the assemblies it loads explicitly, but
		/// a managed module's OWN dependencies (Engine.Managed.UI's reference to
		/// Engine.Managed, the editor's plugin reference) may be asked for by simple
		/// name only. The resolver makes "a managed module of the project" mean what
		/// a reader expects it to mean: a .dll beside the executable, addressed by
		/// its assembly name.
		///
		/// It is installed once, and it answers ONLY with a file that exists, so a
		/// genuinely missing module still fails - with the platform's own message.
		/// </summary>
		private static void EnsureDependencyResolver(AssemblyLoadContext context)
		{
			if (hasHookedDependencyResolver)
			{
				return;
			}

			hasHookedDependencyResolver = true;

			context.Resolving += (AssemblyLoadContext loadContext, AssemblyName assemblyName) =>
			{
				string? executableDirectory =
					System.IO.Path.GetDirectoryName(typeof(NativeBridge).Assembly.Location);
				if (string.IsNullOrEmpty(executableDirectory) || string.IsNullOrEmpty(assemblyName.Name))
				{
					return null;
				}

				string candidatePath = System.IO.Path.Combine(executableDirectory, assemblyName.Name + ".dll");
				if (!System.IO.File.Exists(candidatePath))
				{
					return null;
				}

				LogImpl.VspLog_Info("NativeBridge: resolved the managed module '" + assemblyName.Name
					+ "' from the executable directory.");
				return loadContext.LoadFromAssemblyPath(candidatePath);
			};
		}

		private static string GetAssemblyLocation(Assembly assembly)
		{
			try
			{
				return assembly.Location;
			}
			catch
			{
				return string.Empty;
			}
		}

		/// <summary>
		/// Finds and starts the run's game module: the FIRST concrete IGameModule
		/// across the assemblies the manifest loaded (the game's Game, the editor's
		/// EditorGameModule). It runs once, on the first script-type query, which
		/// the host only makes after every manifest assembly is loaded - so a
		/// module is seen wherever in the manifest its assembly sits, and a run
		/// whose assemblies declare none is legal (it simply installs no pipeline).
		///
		/// Nothing here throws: a module that cannot start is reported in the log
		/// and the host keeps running.
		/// </summary>
		private static void DiscoverGameModule()
		{
			if (hasDiscoveredGameModules)
			{
				return;
			}

			hasDiscoveredGameModules = true;

			Type? moduleType = null;
			foreach (Assembly assembly in loadedAssemblies)
			{
				foreach (Type candidateType in GetLoadableTypes(assembly))
				{
					if (!candidateType.IsClass || candidateType.IsAbstract ||
						!typeof(IGameModule).IsAssignableFrom(candidateType))
					{
						continue;
					}

					if (moduleType != null)
					{
						LogImpl.VspLog_Error("GameModule: '" + moduleType.FullName + "' and '" +
							candidateType.FullName + "' both implement IGameModule; using the first.");
						continue;
					}

					moduleType = candidateType;
				}
			}

			if (moduleType == null)
			{
				return;
			}

			try
			{
				gameModule = Activator.CreateInstance(moduleType) as IGameModule;
				gameModule?.OnGameLoad();
			}
			catch (Exception exception)
			{
				// A game that cannot start must not tear the process down: the
				// host keeps running and the log says what happened.
				gameModule = null;
				LogImpl.VspLog_Error("GameModule: '" + moduleType.FullName + "' failed to load: " + exception.Message);
			}
		}

		/// <summary>
		/// Lets the game module release what it created. Called before the
		/// engine shuts the graphics backend down.
		/// </summary>
		private static void UnloadGameModule()
		{
			IGameModule? module = gameModule;
			gameModule = null;

			if (module == null)
			{
				return;
			}

			try
			{
				module.OnGameUnload();
			}
			catch (Exception exception)
			{
				LogImpl.VspLog_Error("GameModule: OnGameUnload failed: " + exception.Message);
			}
		}

		/// <summary>Number of concrete ScriptBehaviour types declared by the loaded modules.</summary>
		public static int GetScriptTypeCount()
		{
			return GetScriptTypes().Count;
		}

		/// <summary>
		/// Writes the full name of the script type at the given index into the
		/// buffer as UTF-16 (null terminated). Silently writes an empty string
		/// when the index or the buffer is invalid.
		/// </summary>
		public static void GetScriptTypeName(int typeIndex, IntPtr buffer, int bufferCapacity)
		{
			if (buffer == IntPtr.Zero || bufferCapacity <= 0)
				return;

			List<Type> scriptTypes = GetScriptTypes();
			string? typeName = (typeIndex >= 0 && typeIndex < scriptTypes.Count)
				? scriptTypes[typeIndex].FullName
				: null;

			if (string.IsNullOrEmpty(typeName))
			{
				Marshal.WriteInt16(buffer, 0, 0);
				return;
			}

			int unitCount = Math.Min(typeName.Length, bufferCapacity - 1);
			for (int unitIndex = 0; unitIndex < unitCount; unitIndex++)
			{
				Marshal.WriteInt16(buffer, unitIndex * 2, typeName[unitIndex]);
			}
			Marshal.WriteInt16(buffer, unitCount * 2, 0);
		}

		/// <summary>
		/// Creates a managed instance of the given script type (looked up across
		/// the loaded modules; a script may live in any assembly of the manifest,
		/// not only in a single "game assembly"). The InstanceID and the handles
		/// of the native scene objects the script is attached to are all assigned
		/// by the C++ host; the returned handle is the instance's IntPtr (GCHandle)
		/// used for all later lifecycle calls.
		/// </summary>
		public static IntPtr CreateInstance(
			int instanceId,
			uint gameObjectHandle,
			uint transformHandle,
			uint componentHandle,
			IntPtr typeNamePtr)
		{
			try
			{
				string? typeName = Marshal.PtrToStringUni(typeNamePtr);
				if (string.IsNullOrEmpty(typeName))
					return IntPtr.Zero;

				// The host only asks for type names it read from
				// GetScriptTypeName, which already ran the discovery; asking here
				// too keeps a direct by-name creation working.
				DiscoverGameModule();

				Type? type = FindScriptType(typeName);
				if (type == null || !typeof(ScriptBehaviour).IsAssignableFrom(type))
					return IntPtr.Zero;

				ScriptBehaviour? instance = Activator.CreateInstance(type) as ScriptBehaviour;
				if (instance == null)
					return IntPtr.Zero;

				// A managed engine object is a reference handle: it stores the
				// native handles and forwards everything else to them.
				instance.InstanceID = (uint)instanceId;
				instance.NativeHandle = componentHandle;

				// Pin the instance and hand its GCHandle back to the host. The
				// handle keeps the object alive until DestroyInstance frees it.
				GCHandle handle = GCHandle.Alloc(instance);
				instance.NativePtr = GCHandle.ToIntPtr(handle);
				instance.OnHandlesAssigned(gameObjectHandle, transformHandle);
				return instance.NativePtr;
			}
			catch (Exception exception)
			{
				// Instance creation failures are contained here; the host sees a
				// null handle and reports the failed type. The log line carries the
				// managed exception so the reason is visible where the type is.
				LogImpl.VspLog_Error("NativeBridge: creating the script instance failed: " + exception);
				return IntPtr.Zero;
			}
		}

		// -----------------------------------------------------------------
		// Script exception containment (M-02)
		// -----------------------------------------------------------------
		// A lifecycle hook runs USER code inside an [UnmanagedCallersOnly] frame.
		// An exception that escaped it would cross a native frame that has no
		// knowledge of managed unwinding and take the process down, so every hook
		// below contains its failures here.
		//
		// The reaction is scripting.exceptionPolicy, read through the engine's
		// configuration facade (engine.yaml - the same document the native side
		// reads, through the same loader):
		//   "log"  (default) - report and keep the run going;
		//   "stop"           - report and ask the run to END in order through the
		//                      Application::RequestExit path (M-12), never by
		//                      aborting the process.
		//
		// Every contained throw is counted per hook, and the log line carries the
		// script type, the exception type and the stack, so a swallowed bug is
		// still a bug report rather than silence.
		private enum ScriptExceptionPolicy
		{
			Log,
			Stop,
		}

		private static ScriptExceptionPolicy scriptExceptionPolicy = ScriptExceptionPolicy.Log;
		private static bool hasReadScriptExceptionPolicy;

		private static readonly Dictionary<string, int> lifecycleErrorCounts =
			new Dictionary<string, int>(StringComparer.Ordinal);

		/// <summary>
		/// How many lifecycle exceptions the named hook has contained this run.
		/// The count is what a run reports and what a self-test asserts; an unknown
		/// hook name answers 0.
		/// </summary>
		public static int GetLifecycleErrorCount(string hookName)
		{
			if (string.IsNullOrEmpty(hookName))
			{
				return 0;
			}
			return lifecycleErrorCounts.TryGetValue(hookName, out int errorCount) ? errorCount : 0;
		}

		/// <summary>Every lifecycle exception contained since this run started.</summary>
		public static int GetTotalLifecycleErrorCount()
		{
			int totalErrorCount = 0;
			foreach (int errorCount in lifecycleErrorCounts.Values)
			{
				totalErrorCount += errorCount;
			}
			return totalErrorCount;
		}

		/// <summary>
		/// The configured reaction to a contained script exception. Read once per
		/// run; a missing or unknown value means "log", because silently stopping a
		/// run on a configuration typo is worse than the typo.
		/// </summary>
		private static ScriptExceptionPolicy GetScriptExceptionPolicy()
		{
			if (hasReadScriptExceptionPolicy)
			{
				return scriptExceptionPolicy;
			}

			hasReadScriptExceptionPolicy = true;

			string policyName = EngineConfiguration.GetString(
				EngineConfiguration.EngineFileName, "scripting.exceptionPolicy");
			if (string.IsNullOrEmpty(policyName) ||
				string.Equals(policyName, "log", StringComparison.OrdinalIgnoreCase))
			{
				scriptExceptionPolicy = ScriptExceptionPolicy.Log;
				return scriptExceptionPolicy;
			}

			if (string.Equals(policyName, "stop", StringComparison.OrdinalIgnoreCase))
			{
				scriptExceptionPolicy = ScriptExceptionPolicy.Stop;
				return scriptExceptionPolicy;
			}

			LogImpl.VspLog_Error("NativeBridge: scripting.exceptionPolicy '" + policyName
				+ "' is not 'log' or 'stop'; 'log' is used.");
			scriptExceptionPolicy = ScriptExceptionPolicy.Log;
			return scriptExceptionPolicy;
		}

		/// <summary>
		/// Contains one exception thrown by a lifecycle hook: counts it, logs the
		/// script type plus the exception's own type/message/stack (once per throw;
		/// the counter shows how often the hook is failing), and takes the
		/// configured action.
		/// </summary>
		private static void ContainLifecycleException(string hookName, IntPtr handlePtr, Exception exception)
		{
			lifecycleErrorCounts.TryGetValue(hookName, out int previousErrorCount);
			lifecycleErrorCounts[hookName] = previousErrorCount + 1;

			// exception.ToString() is the report: the exception type, the message
			// and the stack frame in the user's script.
			LogImpl.VspLog_Error("ScriptBehaviour." + hookName + " threw on '" + DescribeInstanceType(handlePtr)
				+ "' (contained; " + (previousErrorCount + 1) + " error(s) in this hook): " + exception);

			if (GetScriptExceptionPolicy() == ScriptExceptionPolicy.Stop)
			{
				LogImpl.VspLog_Error("NativeBridge: scripting.exceptionPolicy is 'stop'; requesting an orderly run exit.");
				Application.RequestExit();
			}
		}

		/// <summary>The managed type behind a live script handle, for a log line; guarded because the handle may be the very thing that is broken.</summary>
		private static string DescribeInstanceType(IntPtr handlePtr)
		{
			try
			{
				GCHandle handle = GCHandle.FromIntPtr(handlePtr);
				if (handle.Target is ScriptBehaviour instance)
				{
					return instance.GetType().FullName ?? instance.GetType().Name;
				}
			}
			catch
			{
				// Fall through to the unknown-type answer.
			}
			return "<unknown script type>";
		}

		/// <summary>Invokes OnInit on the script instance addressed by its IntPtr.</summary>
		public static void CallOnInit(IntPtr handlePtr)
		{
			try
			{
				GetInstanceFromHandle(handlePtr)?.OnInit();
			}
			catch (Exception exception)
			{
				ContainLifecycleException("OnInit", handlePtr, exception);
			}
		}

		/// <summary>Invokes OnStart on the script instance addressed by its IntPtr.</summary>
		public static void CallOnStart(IntPtr handlePtr)
		{
			try
			{
				GetInstanceFromHandle(handlePtr)?.OnStart();
			}
			catch (Exception exception)
			{
				ContainLifecycleException("OnStart", handlePtr, exception);
			}
		}

		/// <summary>Invokes OnUpdate on the script instance addressed by its IntPtr.</summary>
		public static void CallOnUpdate(IntPtr handlePtr)
		{
			try
			{
				GetInstanceFromHandle(handlePtr)?.OnUpdate();
			}
			catch (Exception exception)
			{
				ContainLifecycleException("OnUpdate", handlePtr, exception);
			}
		}

		/// <summary>
		/// Invokes OnLateUpdate on the script instance addressed by its IntPtr: the
		/// host calls it at the END of every rendered frame.
		/// </summary>
		public static void CallOnLateUpdate(IntPtr handlePtr)
		{
			try
			{
				GetInstanceFromHandle(handlePtr)?.OnLateUpdate();
			}
			catch (Exception exception)
			{
				ContainLifecycleException("OnLateUpdate", handlePtr, exception);
			}
		}

		/// <summary>
		/// Invokes OnPhysicsUpdate on the script instance addressed by its IntPtr,
		/// once per FIXED physics step the host ran, with that step's length.
		/// </summary>
		public static void CallOnPhysicsUpdate(IntPtr handlePtr, float fixedDeltaTime)
		{
			try
			{
				GetInstanceFromHandle(handlePtr)?.OnPhysicsUpdate(fixedDeltaTime);
			}
			catch (Exception exception)
			{
				ContainLifecycleException("OnPhysicsUpdate", handlePtr, exception);
			}
		}

		/// <summary>
		/// Invokes OnDestroy on the script instance and releases its GCHandle,
		/// which drops the last managed reference to the instance. The handle is
		/// released even when the script's OnDestroy throws: a contained exception
		/// must not also leak the pin.
		/// </summary>
		public static void DestroyInstance(IntPtr handlePtr)
		{
			if (handlePtr == IntPtr.Zero)
			{
				return;
			}

			try
			{
				GCHandle handle = GCHandle.FromIntPtr(handlePtr);
				try
				{
					if (handle.Target is ScriptBehaviour instance)
					{
						instance.OnDestroy();
					}
				}
				catch (Exception exception)
				{
					ContainLifecycleException("OnDestroy", handlePtr, exception);
				}
				handle.Free();
			}
			catch (Exception exception)
			{
				ContainLifecycleException("DestroyInstance", handlePtr, exception);
			}
		}

		/// <summary>
		/// Runs the managed render pipeline (RenderPipelineManager) for one
		/// frame. The pipeline gathers its draw list from the native scene and
		/// records every graphics command through the wrapped graphics API.
		/// </summary>
		public static void CallRenderFrame()
		{
			try
			{
				RenderFrameDriver.RenderFrame();
			}
			catch (Exception exception)
			{
				// A broken render pipeline must not tear the process down: report
				// the failure and keep the last submitted frame state.
				LogImpl.VspLog_Error("RenderFrameDriver: " + exception.Message);
			}
		}

		/// <summary>
		/// Lets the managed render pipeline release the graphics resources it
		/// created. The host calls it before the graphics backend goes away.
		/// </summary>
		public static void ReleaseRenderPipeline()
		{
			try
			{
				RenderFrameDriver.ReleasePipelineResources();
				UnloadGameModule();
			}
			catch (Exception exception)
			{
				LogImpl.VspLog_Error("RenderFrameDriver: " + exception.Message);
			}
		}

		/// <summary>
		/// THE ORDERED-SHUTDOWN NOTIFICATION (M-12). The native host calls it
		/// exactly once, when the run starts shutting down and BEFORE any script
		/// instance is destroyed, with the EngineHost exit reason. This is the
		/// managed side's explicit teardown:
		///
		///   1. every loaded IManagedModule gets OnUnload (reverse load order);
		///   2. the game module gets OnGameUnload explicitly - it used to be a side
		///      effect of releasing the render pipeline, which made the game's
		///      teardown depend on a renderer call;
		///   3. the per-run discovery state is reset (the script-type cache and the
		///      game-module discovery flag), so a second run in this process cannot
		///      observe the first one's state.
		///
		/// It is IDEMPOTENT: the guard makes the second call a no-op, which is what
		/// lets the ordered shutdown and the later render-pipeline release both run
		/// OnGameUnload's owner without running the game's teardown twice. Every
		/// module's failure is contained and reported; nothing throws out of here.
		/// </summary>
		public static void NotifyAppExit(int exitReason)
		{
			try
			{
				if (hasNotifiedAppExit)
				{
					return;
				}
				hasNotifiedAppExit = true;

				LogImpl.VspLog_Info("NativeBridge: the run is ending (reason " + exitReason
					+ "); running the managed module teardown.");

				for (int index = loadedModules.Count - 1; index >= 0; --index)
				{
					try
					{
						loadedModules[index].OnUnload();
					}
					catch (Exception exception)
					{
						LogImpl.VspLog_Error("ManagedModule: OnUnload failed: " + exception);
					}
				}
				loadedModules.Clear();

				UnloadGameModule();

				cachedScriptTypes = null;
				hasDiscoveredGameModules = false;
			}
			catch (Exception exception)
			{
				LogImpl.VspLog_Error("NativeBridge: the AppExit notification failed: " + exception);
			}
		}

		/// <summary>
		/// The concrete script types of every module the manifest loaded, in
		/// manifest order. The list is built once per set of loaded assemblies
		/// (a later LoadAssembly invalidates it). Discovery of the game module is
		/// bound to the FIRST query, see <see cref="DiscoverGameModule"/>.
		/// </summary>
		private static List<Type> GetScriptTypes()
		{
			if (cachedScriptTypes == null)
			{
				DiscoverGameModule();

				Type baseType = typeof(ScriptBehaviour);
				cachedScriptTypes = new List<Type>();
				foreach (Assembly assembly in loadedAssemblies)
				{
					foreach (Type candidateType in GetLoadableTypes(assembly))
					{
						if (candidateType.IsClass && !candidateType.IsAbstract &&
							baseType.IsAssignableFrom(candidateType))
						{
							cachedScriptTypes.Add(candidateType);
						}
					}
				}
			}

			return cachedScriptTypes;
		}

		/// <summary>Finds a type by full name across the loaded modules; the first match wins.</summary>
		private static Type? FindScriptType(string typeName)
		{
			foreach (Assembly assembly in loadedAssemblies)
			{
				Type? type = assembly.GetType(typeName, throwOnError: false, ignoreCase: false);
				if (type != null)
				{
					return type;
				}
			}

			return null;
		}

		private static ScriptBehaviour? GetInstanceFromHandle(IntPtr handlePtr)
		{
			if (handlePtr == IntPtr.Zero)
				return null;

			GCHandle handle = GCHandle.FromIntPtr(handlePtr);
			return handle.Target as ScriptBehaviour;
		}
	}
}
