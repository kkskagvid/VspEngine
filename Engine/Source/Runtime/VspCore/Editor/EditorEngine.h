#pragma once

#include "Core/Core.h"
#include "Core/String/VspString.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// EditorEngine
	// -------------------------------------------------------------------------
	// WHERE A RUN BECOMES THE EDITOR.
	//
	// The editor is a separate managed assembly (VspEditor.dll) whose EditorGameModule
	// implements IGameModule, so naming it as a run's GAME assembly is what makes the
	// editor the application: there is no game under it, and the editor's own views
	// are the whole window. That decision is a fact about the RUN - which assembly to
	// load and what the window is called - and it is made here, in the core, before
	// the engine and the script host exist.
	//
	// NOTHING IN HERE TOUCHES THE GRAPHICS BACKEND OR THE MANAGED SIDE. It answers
	// two questions - does this run host the editor, and what does it load - so the
	// host (Launch) can configure a run without knowing the editor's file name.
	// RUNTIME_API: the host (Launch.exe) links against this DLL's import library, so
	// a class the host calls has to be exported - the same rule every other class in
	// this module follows.
	class RUNTIME_API EditorEngine
	{
	public:
		static EditorEngine& Get();

		/// <summary>The assembly an editor-hosted run loads as its application.</summary>
		static const char* GetEditorAssemblyFileName();

		/// <summary>True while THIS run hosts the editor as its application.</summary>
		bool IsHosting() const { return m_bIsHosting; }

		/// <summary>
		/// Whether a path names the editor assembly: the FILE NAME has to be the
		/// editor's, in any case, with a directory in front of it or not. A path that
		/// merely contains the name - 'VspEditor.dll.bak' - does not name it.
		/// </summary>
		static bool DoesPathNameEditorAssembly(const VspString& sAssemblyPath);

		/// <summary>
		/// Whether these launch arguments ask for the editor host: either the host was
		/// asked for outright, or the run's configured game assembly IS the editor (a
		/// project that names VspEditor.dll as its game has said so already).
		/// </summary>
		static bool DoesRequestHostTheEditor(bool bIsEditorHostRequested, const VspString& sAssemblyPath);

		/// <summary>
		/// Applies the editor host's defaults to a run about to start: the editor
		/// assembly becomes the run's assembly, the editor is enabled (the editor IS
		/// the application - a run that hosts it cannot have it off), and the window
		/// gets a name of its own when the run did not choose one.
		///
		/// Returns true when the run was configured to host the editor. A run that
		/// asked for the host but whose editor assembly is not next to the executable
		/// is REPORTED and left as it was, so the failure names the path instead of
		/// the run starting as something it is not.
		/// </summary>
		bool ApplyLaunchDefaults(
			bool bIsEditorHostRequested,
			bool& bInOutIsEditorEnabled,
			VspString& outAssemblyPath,
			VspString& outWindowTitle);

		/// <summary>
		/// Runs the editor engine's own checks - the launch policy, which is arithmetic
		/// over names and flags and needs no device, no window and no files - and fills
		/// pOutUtf8 with one PASS/FAIL line per check plus a summary. Returns the number
		/// of FAILED checks, or -1 when the report did not fit its buffer.
		/// </summary>
		static int32 RunSelfTest(char* pOutUtf8, int32 nCapacityBytes);

	private:
		EditorEngine() = default;

		// True once this run was configured to host the editor. It is what a caller
		// reads afterwards instead of re-deciding.
		bool m_bIsHosting = false;
	};
}
