using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

using VspEngine.Rendering;

namespace VspEngine
{
	/// <summary>
	/// THE MANAGED SIDE OF THE ENGINE'S EXTERNAL CONFIGURATION.
	///
	/// THE RULE THIS CLASS EXISTS FOR: a business value or string lives in an
	/// external YAML document next to the executable (Resource/engine.yaml,
	/// Resource/ui.yaml, Resource/editor.yaml, Resource/profiler.yaml, ...), NOT in
	/// managed code - and every managed module reads it through THIS one facade.
	///
	/// THE DOCUMENTS ARE THE REPOSITORY'S YAML SUBSET (docs/Yaml-Configuration.md);
	/// the native Core/Config loader parses them and this facade asks it for dotted
	/// keys, so a managed module never parses a configuration file itself.
	///
	/// THE MANAGED LAYER IS COUPLED TO THE SCRIPT BACKEND'S C ABI AND TO NOTHING
	/// ELSE IN C++. Engine.Managed is the ONE assembly that declares any
	/// DllImport; every declaration in it - the ones below included - binds to
	/// the intermediate C ABI the SCRIPT BACKEND owns (Runtime/ScriptBackend),
	/// which Runtime/ScriptBackend implements and Engine.Native.dll exports. No managed
	/// assembly sees a C++ type, a C++ header or a second native library, so the
	/// two sides can change independently as long as that ABI holds.
	///
	/// The declarations below are the CONFIGURATION part of that ABI: the native
	/// side already parses and caches the documents (Core/Config) and exports
	/// them through Interop/ConfigExport.cpp. ui.yaml, editor.yaml and
	/// profiler.yaml are reached through this same facade.
	///
	/// SEMANTICS, and they are the native ones: a key is a DOTTED PATH into a
	/// loaded document ("window.width", "physics.gravity[1]"), file names address a
	/// document by name ("ui.yaml"), and a key that is missing returns the empty
	/// string / zero and is already reported once by Core/Config. There is no
	/// silent built-in fallback: a managed module asks for the key it needs, and a
	/// shipped document is what makes the run well-defined.
	///
	/// A module's document is loaded on first use, once (the host loads
	/// engine.yaml itself; loading it again here is harmless and keeps the facade
	/// uniform). ui.yaml, editor.yaml and profiler.yaml are the managed modules'
	/// own documents and are staged into the run's Resource directory by the
	/// build.
	/// </summary>
	public static class EngineConfiguration
	{
		/// <summary>The engine's document: loaded and validated by the host before any managed code runs.</summary>
		public const string EngineFileName = "engine.yaml";

		/// <summary>The UI wrapper's document.</summary>
		public const string UiFileName = "ui.yaml";

		/// <summary>The editor's document.</summary>
		public const string EditorFileName = "editor.yaml";

		/// <summary>The profiler plugin's document.</summary>
		public const string ProfilerFileName = "profiler.yaml";

		/// <summary>The MANAGED renderer's document (engine.yaml/render.yaml belong to the native side).</summary>
		public const string ManagedRenderFileName = "render.managed.yaml";

		// Text one string value is read into. Values the managed modules read are
		// names and labels; a longer one comes back truncated rather than
		// overflowing the buffer.
		private const int StringBufferByteCount = 1024;


		// The documents this process already tried to load. A load is attempted
		// once per name; a failed one is not retried on every getter call.
		private static readonly HashSet<string> attemptedFiles = new HashSet<string>(StringComparer.Ordinal);

		// The buffer VspConfig_GetString copies into. The facade is used from the
		// single managed thread (the engine's frame thread), so one buffer is
		// enough and no frame allocates.
		private static readonly byte[] stringBuffer = new byte[StringBufferByteCount];

		// -----------------------------------------------------------------
		// The native configuration C ABI (the SOLE P/Invoke declaration of the
		// configuration API; every managed module reaches it through this class).
		// -----------------------------------------------------------------

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		private static extern int VspConfig_GetString(
			[MarshalAs(UnmanagedType.LPUTF8Str)] string fileName,
			[MarshalAs(UnmanagedType.LPUTF8Str)] string key,
			[Out] byte[] outUtf8,
			int capacity);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		private static extern float VspConfig_GetFloat(
			[MarshalAs(UnmanagedType.LPUTF8Str)] string fileName,
			[MarshalAs(UnmanagedType.LPUTF8Str)] string key);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		private static extern int VspConfig_GetInt(
			[MarshalAs(UnmanagedType.LPUTF8Str)] string fileName,
			[MarshalAs(UnmanagedType.LPUTF8Str)] string key);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		private static extern int VspConfig_GetBool(
			[MarshalAs(UnmanagedType.LPUTF8Str)] string fileName,
			[MarshalAs(UnmanagedType.LPUTF8Str)] string key);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		private static extern int VspConfig_Has(
			[MarshalAs(UnmanagedType.LPUTF8Str)] string fileName,
			[MarshalAs(UnmanagedType.LPUTF8Str)] string key);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		private static extern int VspConfig_GetDirectory([Out] byte[] outUtf8, int capacity);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		private static extern int VspConfig_LoadFile([MarshalAs(UnmanagedType.LPUTF8Str)] string fileName);

		/// <summary>
		/// Loads one configuration document into the native cache, once. Returns
		/// true when the document is loaded (or was already). A module may rely on
		/// the getters loading their own document, but an explicit call makes the
		/// failure - a file missing from the run directory - visible where it
		/// happens.
		/// </summary>
		public static bool Prepare(string fileName)
		{
			if (string.IsNullOrEmpty(fileName) || attemptedFiles.Contains(fileName))
			{
				return true;
			}

			attemptedFiles.Add(fileName);
			return VspConfig_LoadFile(fileName) != 0;
		}

		/// <summary>True when the loaded documents name the key.</summary>
		public static bool Has(string fileName, string key)
		{
			EnsureLoaded(fileName);
			return VspConfig_Has(fileName, key) != 0;
		}

		/// <summary>
		/// The string the key names, or the empty string when it is missing (which
		/// the native side has already reported once).
		/// </summary>
		public static string GetString(string fileName, string key)
		{
			EnsureLoaded(fileName);
			int byteCount = VspConfig_GetString(fileName, key, stringBuffer, stringBuffer.Length);
			if (byteCount <= 0)
			{
				return string.Empty;
			}
			return Encoding.UTF8.GetString(stringBuffer, 0, byteCount);
		}

		/// <summary>The float the key names, or 0 when it is missing.</summary>
		public static float GetFloat(string fileName, string key)
		{
			EnsureLoaded(fileName);
			return VspConfig_GetFloat(fileName, key);
		}

		/// <summary>The integer the key names, or 0 when it is missing.</summary>
		public static int GetInt(string fileName, string key)
		{
			EnsureLoaded(fileName);
			return VspConfig_GetInt(fileName, key);
		}

		/// <summary>The boolean the key names, or false when it is missing.</summary>
		public static bool GetBool(string fileName, string key)
		{
			EnsureLoaded(fileName);
			return VspConfig_GetBool(fileName, key) != 0;
		}

		/// <summary>
		/// An RGBA colour stored as a four-element array at key ("color": [r,g,b,a]),
		/// linear in [0,1]. The components are read as key[0] .. key[3] because the
		/// configuration ABI hands out scalars, not arrays.
		/// </summary>
		public static Color GetColor(string fileName, string key)
		{
			EnsureLoaded(fileName);
			return new Color(
				VspConfig_GetFloat(fileName, key + "[0]"),
				VspConfig_GetFloat(fileName, key + "[1]"),
				VspConfig_GetFloat(fileName, key + "[2]"),
				VspConfig_GetFloat(fileName, key + "[3]"));
		}

		/// <summary>
		/// A string array stored at key ("list": ["a","b"]). The configuration ABI
		/// hands out scalars, so the elements are read as key[0], key[1], ... while
		/// the key exists; `maxCount` is the CAPACITY of the destination, not a count
		/// the document has to declare.
		/// </summary>
		public static string[] GetStringArray(string fileName, string key, int maxCount = 64)
		{
			EnsureLoaded(fileName);
			if (maxCount <= 0)
			{
				return Array.Empty<string>();
			}

			System.Collections.Generic.List<string> values = new System.Collections.Generic.List<string>(8);
			for (int index = 0; index < maxCount; ++index)
			{
				string elementKey = key + "[" + index + "]";
				if (VspConfig_Has(fileName, elementKey) == 0)
				{
					break;
				}

				int byteCount = VspConfig_GetString(fileName, elementKey, stringBuffer, stringBuffer.Length);
				values.Add(byteCount > 0 ? Encoding.UTF8.GetString(stringBuffer, 0, byteCount) : string.Empty);
			}
			return values.ToArray();
		}

		/// <summary>
		/// A two-component vector stored as an array at key ("size": [w,h]).
		/// </summary>
		public static System.Numerics.Vector2 GetVector2(string fileName, string key)
		{
			EnsureLoaded(fileName);
			return new System.Numerics.Vector2(
				VspConfig_GetFloat(fileName, key + "[0]"),
				VspConfig_GetFloat(fileName, key + "[1]"));
		}

		/// <summary>A three-component vector stored as an array at key ("v": [x,y,z]).</summary>
		public static System.Numerics.Vector3 GetVector3(string fileName, string key)
		{
			EnsureLoaded(fileName);
			return new System.Numerics.Vector3(
				VspConfig_GetFloat(fileName, key + "[0]"),
				VspConfig_GetFloat(fileName, key + "[1]"),
				VspConfig_GetFloat(fileName, key + "[2]"));
		}

		/// <summary>A four-component vector stored as an array at key ("v": [x,y,z,w]).</summary>
		public static System.Numerics.Vector4 GetVector4(string fileName, string key)
		{
			EnsureLoaded(fileName);
			return new System.Numerics.Vector4(
				VspConfig_GetFloat(fileName, key + "[0]"),
				VspConfig_GetFloat(fileName, key + "[1]"),
				VspConfig_GetFloat(fileName, key + "[2]"),
				VspConfig_GetFloat(fileName, key + "[3]"));
		}

		/// <summary>The directory the configuration documents are read from (the run's Resource directory).</summary>
		public static string GetDirectory()
		{
			int byteCount = VspConfig_GetDirectory(stringBuffer, stringBuffer.Length);
			return byteCount > 0 ? Encoding.UTF8.GetString(stringBuffer, 0, byteCount) : string.Empty;
		}

		/// <summary>Loads a module's document before its first key is read.</summary>
		private static void EnsureLoaded(string fileName)
		{
			if (string.IsNullOrEmpty(fileName) || attemptedFiles.Contains(fileName))
			{
				return;
			}

			attemptedFiles.Add(fileName);
			VspConfig_LoadFile(fileName);
		}
	}
}