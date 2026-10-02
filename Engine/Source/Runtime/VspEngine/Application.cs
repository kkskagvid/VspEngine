using System.Text;

namespace VspEngine
{
	/// <summary>
	/// Things a game asks the running application about itself: the window it
	/// draws into, whether the run is still going, where its files live and which
	/// scene it has.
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

		// Text the window title is read into. A title is far shorter than this; a
		// longer one comes back empty rather than truncated.
		private const int TitleBufferByteCount = 512;

		/// <summary>
		/// The window's client width, in pixels. 0 until the engine has published
		/// the window it opened, which is the honest answer to "there is none yet".
		/// The engine publishes again whenever the window is resized, so this is
		/// never a stale size.
		/// </summary>
		public static uint WindowWidth => NativeApi.VspApplication_GetWindowWidth();

		/// <summary>The window's client height, in pixels.</summary>
		public static uint WindowHeight => NativeApi.VspApplication_GetWindowHeight();

		/// <summary>
		/// Width / height, or 0 while no window has been published - so a caller
		/// that divides by it gets zero instead of an infinity.
		/// </summary>
		public static float AspectRatio => NativeApi.VspApplication_GetAspectRatio();

		/// <summary>The window's title, as the configuration named it.</summary>
		public static string WindowTitle
		{
			get
			{
				byte[] titleBuffer = new byte[TitleBufferByteCount];
				if (NativeApi.VspApplication_GetWindowTitle(titleBuffer, titleBuffer.Length) == 0)
				{
					return string.Empty;
				}

				int byteCount = System.Array.IndexOf(titleBuffer, (byte)0);
				if (byteCount < 0)
				{
					byteCount = titleBuffer.Length;
				}
				return Encoding.UTF8.GetString(titleBuffer, 0, byteCount);
			}
		}

		/// <summary>False once the run has been asked to end, or the window closed.</summary>
		public static bool IsRunning => NativeApi.VspApplication_IsRunning() != 0;

		/// <summary>
		/// Whether THIS RUN has the in-game editor on. It is the run's
		/// configuration (<c>--editor</c>, or <c>"editor": true</c> in launch.json),
		/// not a scene setting, so a game reads it once and decides whether to draw
		/// the editor's views (<c>VspEngine.Editor.EditorWindow</c>).
		/// </summary>
		public static bool IsEditorEnabled => NativeApi.VspApplication_IsEditorEnabled() != 0;

		/// <summary>
		/// Asks the run to end after the frame in flight: the engine finishes the
		/// frame it is in, so the input edges and the frame bookkeeping stay
		/// balanced, and then leaves the loop.
		/// </summary>
		public static void RequestExit() => NativeApi.VspApplication_RequestExit();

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
