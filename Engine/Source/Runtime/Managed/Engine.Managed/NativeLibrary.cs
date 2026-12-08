namespace VspEngine
{
	/// <summary>
	/// The one place the native library name is written.
	///
	/// Every P/Invoke in the managed layer binds to the same dynamic library,
	/// Engine.Native.dll. Keeping the name here - instead of one private copy per
	/// binding file - means a rename is one edit and the build-time interop
	/// surface check (Engine/Tools/Build/VerifyInteropSurface.ps1) compares one
	/// contract, not twenty-four copies of it.
	/// </summary>
	internal static class NativeLibrary
	{
		/// <summary>File name (without extension) of the native runtime image.</summary>
		internal const string Name = "Engine.Native";
	}
}
