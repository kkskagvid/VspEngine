using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

using VspEngine.Rendering;

namespace VspEngine
{
	/// <summary>Typed access to staged project YAML files under Config.</summary>
	public static class EngineConfiguration
	{
		/// <summary>The engine's document: loaded on demand.</summary>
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
		private static readonly HashSet<string> loadedFiles = new HashSet<string>(StringComparer.Ordinal);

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
		private static extern int VspConfig_LoadFile([MarshalAs(UnmanagedType.LPUTF8Str)] string fileName,
			[MarshalAs(UnmanagedType.LPUTF8Str)] string directory);

		/// <summary>
		/// Loads one configuration document into the native cache, once. Returns
		/// true when the document is loaded (or was already). A module may rely on
		/// the getters loading their own document, but an explicit call makes the
		/// failure - a file missing from the run directory - visible where it
		/// happens.
		/// </summary>
		public static bool Prepare(string fileName)
		{
			if (loadedFiles.Contains(fileName))
			{
				return true;
			}

			if (string.IsNullOrEmpty(fileName) || VspConfig_LoadFile(fileName, System.IO.Path.Combine(AppContext.BaseDirectory, "Config")) == 0) return false;
			loadedFiles.Add(fileName);
			return true;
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

		/// <summary>The directory the configuration documents are read from (the run's Config directory).</summary>
		public static string GetDirectory()
		{
			int byteCount = VspConfig_GetDirectory(stringBuffer, stringBuffer.Length);
			return byteCount > 0 ? Encoding.UTF8.GetString(stringBuffer, 0, byteCount) : string.Empty;
		}

		/// <summary>Loads a module's document before its first key is read.</summary>
		private static void EnsureLoaded(string fileName)
		{
			if (!Prepare(fileName)) throw new System.IO.InvalidDataException("Could not load Config/" + fileName);
		}
	}
}
