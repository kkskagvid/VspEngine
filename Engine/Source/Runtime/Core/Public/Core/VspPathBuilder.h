#pragma once

#include "Core/Core.h"
#include "Core/String/VspString.h"
#include "Core/Templates/ArrayList.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// VspPathBuilder
	// -------------------------------------------------------------------------
	// Assembles a path out of the pieces a configuration names, so no module has
	// to spell a separator, a ".." chain or a directory name itself.
	//
	// The builder is what makes a RELATIVE configuration value usable: a value is
	// appended to the directory the caller starts from, and every ".." segment the
	// result contains is folded away while the path is built - so
	// "<exe>\Engine\Intermediate\Binaries\Debug_x64" + "..\..\..\Binaries\dotnet"
	// becomes the one path that exists, not a string a later call has to
	// resolve.
	//
	// It is deliberately a small value type with no allocation of its own beyond
	// the text it hands back: a run builds a handful of paths at startup.
	//
	// Nothing throws: a component that does not fit, or an empty builder, yields an
	// empty string and the caller logs what it could not build.
	//
	// The warning the ArrayList member raises is the same one every class in this
	// module with a template member raises (see Common/VspPaths.h): the export list
	// of a DLL interface is about the public SURFACE, and the component list is a
	// private implementation detail whose template the client never names.
	// -------------------------------------------------------------------------
#pragma warning(push)
#pragma warning(disable : 4251)   // ArrayList member: header-only template.
	class RUNTIME_API VspPathBuilder
	{
	public:
		// Components one built path may hold. A configured layout needs a handful;
		// the limit is what keeps the builder a plain value.
		static constexpr uint32 k_nMaxComponentCount = 16;

		// Separator of the platform the engine is built for.
		static char GetSeparator();

		// An empty builder: call Reset() before appending anything.
		VspPathBuilder() = default;

		// A builder that starts from the given directory (or any path text).
		explicit VspPathBuilder(const VspString& sBasePath);

		// Starts a path from a directory (or any path text). An empty directory
		// yields an empty builder, which every accessor reports as unusable.
		void Reset(const VspString& sBasePath);

		// Appends one component, resolved against what is already there: a
		// component may itself carry separators and ".." segments
		// ("..\..\Binaries\dotnet"), which is exactly how a configuration writes a
		// layout relative to the executable.
		void Append(const VspString& sRelativeComponent);

		// Appends a component only when the value is not empty.
		void AppendIfNotEmpty(const VspString& sRelativeComponent);

		// The path built so far, with every ".." folded away; empty when the
		// builder has no base.
		VspString ToPath() const;

		// The path with one more component appended, which is the usual way a
		// caller turns a directory into a file path.
		VspString ToPathWith(const VspString& sRelativeComponent) const;

	private:
		// One component of the path being built, in the order it was appended.
		struct PathComponent
		{
			VspString sText;
		};

		// Splits a value on both separators and resolves "." and ".." against what
		// is already there. One component may therefore contribute many - or take
		// several away.
		void AppendRelativeText(const VspString& sRelativeText);

		// Joins the components with the platform separator, keeping the prefix
		// (a drive letter, a UNC share or a leading separator) if the base had one.
		VspString JoinComponents() const;

		// True when the base path is absolute, so the built path can be too.
		bool m_bIsAbsolute = false;

		// Root the built path starts from: empty, or a drive/UNC prefix such as
		// "C:" or "\\server\share".
		VspString m_sRootText;

		ArrayList<PathComponent> m_Components;
	};
#pragma warning(pop)
}
