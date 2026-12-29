#pragma once

#include "Resource/Scene/Object.h"
#include "Resource/Scene/Shader.h"
#include "Core/Core.h"
#include "Core/String/String.h"
#include "Core/Templates/ArrayList.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// ShaderLibrary
	// -------------------------------------------------------------------------
	// Loads the shaders HLSLCC compiled into the engine. A compiled shader is ONE
	// runtime file next to the executable:
	//
	//   <Name>.vsfo   the shader container: every SPIR-V module of every kept
	//                 variant in its data segment, and an index table saying
	//                 which stage each of them is, how big it is and what it
	//                 reflects (see Shared/VsfoFormat.h). THIS is what the
	//                 runtime reads, and the only file a game has to ship.
	//
	// The compiler also writes <Name>.shader.json and <Name>.reflection.json next
	// to it. Those are DEBUG SIDECARS for tooling: the container already carries
	// the metadata they describe, and this library never reads them.
	//
	// Loading turns the container into a native Shader object (registered in the
	// Scene) and caches it, so a shader is read from disk once. The cache is keyed
	// by the ASSET names - the caller's file name and the container's own name -
	// and every hit is validated against the live scene object, so a shader that
	// was destroyed, or a scene that was cleared, is reloaded instead of being
	// reported as loaded.
	//
	// The engine loads a shader only when a game asks for it (Shader.Load); it
	// has no default shader and loads nothing on startup.
	// Every function reports failure through return values and logs the reason;
	// nothing throws.
	// -------------------------------------------------------------------------
#pragma warning(push)
#pragma warning(disable : 4251)   // ArrayList member: header-only template.
	class RUNTIME_API ShaderLibrary
	{
	public:
		static ShaderLibrary& Get();

		// Directory the compiled shaders are read from. Defaults to the
		// "Shaders" directory next to the executable.
		void SetShaderDirectory(const String& sShaderDirectory) { m_sShaderDirectory = sShaderDirectory; }
		const String& GetShaderDirectory() const { return m_sShaderDirectory; }

		// Builds the default shader directory from the executable location.
		void UseDefaultShaderDirectory();

		// Reads the <sShaderName>.vsfo container and its modules into a native
		// Shader. A live asset is returned from the cache instead of being read
		// twice; every failure path releases the scene shader it created, so a bad
		// asset cannot leak scene slots however often it is loaded (M-08). Returns
		// the native shader handle (0 on failure).
		NativeObjectHandle LoadShader(const String& sShaderName, String& outErrorText);

		// Handle of an already loaded shader; loads it on first use.
		NativeObjectHandle FindOrLoadShader(const String& sShaderName, String& outErrorText);
		String GetFileName(NativeObjectHandle shader) const;

		// Creates a material for an already loaded shader.
		NativeObjectHandle CreateMaterial(NativeObjectHandle uShaderHandle, String& outErrorText);

		// Releases one shader: its cache entry goes and the scene shader is
		// destroyed, so the slot can be reused. Returns false for a handle that is
		// not a live shader - a double destroy is answered, not crashed on.
		bool DestroyShader(NativeObjectHandle uShaderHandle);

		// Invalidates one name: the cached scene shader (if any) is destroyed so the
		// next load reads the file again. Returns true when something was cached.
		bool InvalidateShader(const String& sShaderName);

		// Re-reads one shader from disk: the old scene shader and cache entry are
		// destroyed first, so a changed .vsfo yields NEW metadata instead of the
		// stale cached one. Returns the new handle (0 on failure).
		NativeObjectHandle ReloadShader(const String& sShaderName, String& outErrorText);

		// Destroys every shader this library loaded and empties the cache. This is
		// the unload path a scene reset or an editor session uses: the handles stop
		// resolving instead of being silently forgotten.
		void ClearCache();

		// Entries currently in the cache (live or waiting to be validated).
		uint32 GetLoadedShaderCount() const { return static_cast<uint32>(m_Entries.GetSize()); }

	private:
		// The registry in Core/EngineServices.h owns this service's storage and
		// lifetime, so it has to be able to construct it.
		friend class EngineServices;

		ShaderLibrary() = default;

		struct Entry
		{
			// The name the CALLER requested: the file stem, which is how the asset is
			// asked for again.
			String sFileName;

			// The name the CONTAINER gives the shader, which is what the scene object
			// is named and what the cache is keyed and validated by.
			String sShaderName;

			NativeObjectHandle uShaderHandle = k_nInvalidObjectHandle;
		};

		// First entry naming sShaderName, as a file name or as a container name.
		const Entry* FindEntry(const String& sShaderName) const;
		Entry* FindMutableEntry(const String& sShaderName);

		// True when the entry's handle still resolves to the shader the entry was
		// built from, i.e. the cache may answer with it.
		bool IsEntryLive(const Entry& entry) const;

		// Destroys the scene shader an entry names and removes the entry from the
		// cache.
		void ReleaseEntry(Entry& entry);

		ArrayList<Entry> m_Entries;
		String m_sShaderDirectory;
	};
#pragma warning(pop)
}
