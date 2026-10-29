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

		[UnmanagedFunctionPointer(CallingConvention.StdCall)]
		private delegate IntPtr CreateInstanceDelegate(int instanceId, uint gameObjectHandle, uint transformHandle, uint componentHandle, IntPtr typeNamePtr);

		[UnmanagedFunctionPointer(CallingConvention.StdCall)]
		private delegate int GetScriptTypeCountDelegate();

		[UnmanagedFunctionPointer(CallingConvention.StdCall)]
		private delegate void GetScriptTypeNameDelegate(int typeIndex, IntPtr buffer, int bufferCapacity);

		[UnmanagedFunctionPointer(CallingConvention.StdCall)]
		private delegate void CallLifecycleDelegate(IntPtr handlePtr);

		[UnmanagedFunctionPointer(CallingConvention.StdCall)]
		private delegate void CallLifecycleFixedStepDelegate(IntPtr handlePtr, float fixedDeltaTime);

		[UnmanagedFunctionPointer(CallingConvention.StdCall)]
		private delegate void CallRenderFrameDelegate();

		[UnmanagedFunctionPointer(CallingConvention.StdCall)]
		private delegate int LoadAssemblyDelegate(IntPtr assemblyPathPtr);

		[UnmanagedFunctionPointer(CallingConvention.StdCall)]
		private delegate void ReleaseRenderPipelineDelegate();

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

		/// <summary>
		/// Fills the native entry-point table with pointers to every bridge
		/// entry point, all taken from THIS (the single loaded) copy of
		/// Engine.Managed.dll. Slot order (mirrored in
		/// DotnetHost/BridgeFunctions.h):
		///   0 CreateInstance, 1 GetScriptTypeCount, 2 GetScriptTypeName,
		///   3 CallOnInit, 4 CallOnStart, 5 CallOnUpdate, 6 DestroyInstance,
		///   7 CallRenderFrame, 8 LoadAssembly, 9 ReleaseRenderPipeline,
		///   10 CallOnLateUpdate, 11 CallOnPhysicsUpdate.
		///
		/// The last two are APPENDED on purpose: an existing slot keeps its index,
		/// so the table a native host built against an older bridge still lines up
		/// (and the native side refuses a table that is shorter than it needs).
		///
		/// Slot 8 used to mean "load THE game assembly". It now loads ANY assembly
		/// of the manifest (the manifest names them in order, first = the engine),
		/// so its signature and its index are unchanged but its meaning is not.
		/// </summary>
		[UnmanagedCallersOnly(EntryPoint = "GetBridgeFunctionTable")]
		public static void GetBridgeFunctionTable(IntPtr tablePtr)
		{
			if (tablePtr == IntPtr.Zero)
				return;

			int slotIndex = 0;
			Marshal.WriteIntPtr(tablePtr, (slotIndex++) * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(s_CreateInstanceDelegate));
			Marshal.WriteIntPtr(tablePtr, (slotIndex++) * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(s_GetScriptTypeCountDelegate));
			Marshal.WriteIntPtr(tablePtr, (slotIndex++) * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(s_GetScriptTypeNameDelegate));
			Marshal.WriteIntPtr(tablePtr, (slotIndex++) * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(s_CallOnInitDelegate));
			Marshal.WriteIntPtr(tablePtr, (slotIndex++) * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(s_CallOnStartDelegate));
			Marshal.WriteIntPtr(tablePtr, (slotIndex++) * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(s_CallOnUpdateDelegate));
			Marshal.WriteIntPtr(tablePtr, (slotIndex++) * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(s_DestroyInstanceDelegate));
			Marshal.WriteIntPtr(tablePtr, (slotIndex++) * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(s_CallRenderFrameDelegate));
			Marshal.WriteIntPtr(tablePtr, (slotIndex++) * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(s_LoadAssemblyDelegate));
			Marshal.WriteIntPtr(tablePtr, (slotIndex++) * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(s_ReleaseRenderPipelineDelegate));
			Marshal.WriteIntPtr(tablePtr, (slotIndex++) * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(s_CallOnLateUpdateDelegate));
			Marshal.WriteIntPtr(tablePtr, (slotIndex++) * IntPtr.Size, Marshal.GetFunctionPointerForDelegate(s_CallOnPhysicsUpdateDelegate));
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
					module?.OnLoad();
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
			catch
			{
				// Instance creation failures are contained here; the host sees
				// a null handle and reports the failed type.
				return IntPtr.Zero;
			}
		}

		/// <summary>Invokes OnInit on the script instance addressed by its IntPtr.</summary>
		public static void CallOnInit(IntPtr handlePtr)
		{
			GetInstanceFromHandle(handlePtr)?.OnInit();
		}

		/// <summary>Invokes OnStart on the script instance addressed by its IntPtr.</summary>
		public static void CallOnStart(IntPtr handlePtr)
		{
			GetInstanceFromHandle(handlePtr)?.OnStart();
		}

		/// <summary>Invokes OnUpdate on the script instance addressed by its IntPtr.</summary>
		public static void CallOnUpdate(IntPtr handlePtr)
		{
			GetInstanceFromHandle(handlePtr)?.OnUpdate();
		}

		/// <summary>
		/// Invokes OnLateUpdate on the script instance addressed by its IntPtr: the
		/// host calls it at the END of every rendered frame.
		/// </summary>
		public static void CallOnLateUpdate(IntPtr handlePtr)
		{
			GetInstanceFromHandle(handlePtr)?.OnLateUpdate();
		}

		/// <summary>
		/// Invokes OnPhysicsUpdate on the script instance addressed by its IntPtr,
		/// once per FIXED physics step the host ran, with that step's length.
		/// </summary>
		public static void CallOnPhysicsUpdate(IntPtr handlePtr, float fixedDeltaTime)
		{
			GetInstanceFromHandle(handlePtr)?.OnPhysicsUpdate(fixedDeltaTime);
		}

		/// <summary>
		/// Invokes OnDestroy on the script instance and releases its GCHandle,
		/// which drops the last managed reference to the instance.
		/// </summary>
		public static void DestroyInstance(IntPtr handlePtr)
		{
			if (handlePtr == IntPtr.Zero)
				return;

			GCHandle handle = GCHandle.FromIntPtr(handlePtr);
			if (handle.Target is ScriptBehaviour instance)
			{
				instance.OnDestroy();
			}
			handle.Free();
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
