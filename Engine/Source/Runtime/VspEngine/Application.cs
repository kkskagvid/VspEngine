using System.Text;

namespace VspEngine
{
	/// <summary>
	/// Things a game asks the running application about itself: where its files
	/// live and which scene it has.
	///
	/// The engine owns the process (and the window, the graphics backend and the
	/// scene), so a game reads these instead of querying the operating system -
	/// and WHERE the engine looks is configuration, not code: the paths below come
	/// out of the engine's own path configuration (VspPaths.json, read by
	/// <c>Common/VspPaths</c> before anything starts), so the native half and this
	/// one always agree about the layout of a run.
	/// </summary>
	public static class Application
	{
		// Text one path is read into. A path is far shorter than this; a longer
		// one comes back empty rather than truncated.
		private const int PathBufferByteCount = 2048;

		/// <summary>
		/// Directory the running executable sits in: where a game's own files
		/// (a saved scene, a log, a texture) belong. It is also the directory every
		/// relative path of the configuration is resolved against.
		/// </summary>
		public static string ExecutableDirectory
		{
			get
			{
				byte[] directoryBuffer = new byte[PathBufferByteCount];
				int byteCount = NativeApi.VspPlatform_GetExecutableDirectoryUtf8(directoryBuffer, directoryBuffer.Length);
				return byteCount > 0 ? Encoding.UTF8.GetString(directoryBuffer, 0, byteCount) : string.Empty;
			}
		}

		/// <summary>The path configuration the engine read; empty when none was found.</summary>
		public static string PathConfigurationFile
		{
			get
			{
				byte[] pathBuffer = new byte[PathBufferByteCount];
				int byteCount = NativeApi.VspPaths_GetConfigurationFilePathUtf8(pathBuffer, pathBuffer.Length);
				return byteCount > 0 ? Encoding.UTF8.GetString(pathBuffer, 0, byteCount) : string.Empty;
			}
		}

		/// <summary>
		/// Reads one configured path by name from the engine's path configuration.
		/// The names are documented in <c>Common/VspPaths.h</c>
		/// (<c>uiLayoutDirectory</c>, <c>localeDirectory</c>, <c>fontDirectory</c>,
		/// <c>shaderDirectory</c>, ...). An unknown name comes back empty and is
		/// reported by the engine.
		/// </summary>
		public static string GetPath(string pathName)
		{
			if (string.IsNullOrEmpty(pathName))
			{
				Debug.LogError("Application.GetPath: no path name was given.");
				return string.Empty;
			}

			byte[] pathBuffer = new byte[PathBufferByteCount];
			int byteCount = NativeApi.VspPaths_GetPathUtf8(pathName, pathBuffer, pathBuffer.Length);
			return byteCount > 0 ? Encoding.UTF8.GetString(pathBuffer, 0, byteCount) : string.Empty;
		}

		/// <summary>Directory a UI layout document is resolved against.</summary>
		public static string UiLayoutDirectory => GetPath("uiLayoutDirectory");

		/// <summary>Directory a localisation catalog is read from.</summary>
		public static string LocaleDirectory => GetPath("localeDirectory");

		/// <summary>Directory a shipped typeface is looked for in.</summary>
		public static string FontDirectory => GetPath("fontDirectory");

		/// <summary>Combines the executable directory with a relative file name.</summary>
		public static string GetExecutableFilePath(string fileName) =>
			System.IO.Path.Combine(ExecutableDirectory, fileName);

		/// <summary>Game objects the scene currently holds.</summary>
		public static int GameObjectCount => (int)NativeApi.VspScene_GetLiveGameObjectCount();

		/// <summary>Cameras the scene currently holds.</summary>
		public static int CameraCount => (int)NativeApi.VspScene_GetLiveCameraCount();
	}
}
