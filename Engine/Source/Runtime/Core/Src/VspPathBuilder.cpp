#include "Core/RuntimePCH.h"

#include <cstdio>

#include "Core/VspPathBuilder.h"

namespace Vsp
{
	namespace
	{
#if VSP_PLATFORM_WINDOWS
		constexpr char k_cSeparator = '\\';
		constexpr char k_cOtherSeparator = '/';
#else
		constexpr char k_cSeparator = '/';
		constexpr char k_cOtherSeparator = '\\';
#endif

		// True for either separator a configuration may have been written with: a
		// value copied from a build script uses the platform's, and one copied
		// from a CMake file may well use the other.
		bool IsSeparator(char cCharacter)
		{
			return cCharacter == k_cSeparator || cCharacter == k_cOtherSeparator;
		}

		// True when the text names the current directory (".") and therefore
		// contributes nothing.
		bool IsCurrentDirectorySegment(const VspString& sText)
		{
			return sText.Equals(".");
		}

		// True when the text names the parent directory ("..") and therefore takes
		// one component away.
		bool IsParentDirectorySegment(const VspString& sText)
		{
			return sText.Equals("..");
		}
	}

	char VspPathBuilder::GetSeparator()
	{
		return k_cSeparator;
	}

	VspPathBuilder::VspPathBuilder(const VspString& sBasePath)
	{
		Reset(sBasePath);
	}

	void VspPathBuilder::Reset(const VspString& sBasePath)
	{
		m_bIsAbsolute = false;
		m_sRootText = VspString();
		m_Components.Clear();

		if (sBasePath.IsEmpty())
		{
			return;
		}

		// A Windows path may carry a root the components cannot describe: a drive
		// ("C:") or a UNC share ("\\server\share"). It is kept as the prefix the
		// join puts back in front of the first component.
		const char* pText = sBasePath.GetData();
		const size_t nByteCount = sBasePath.GetByteLength();

		size_t nRootEndIndex = 0;
		if (nByteCount >= 2 && pText[1] == ':')
		{
			nRootEndIndex = 2;   // "C:"
		}
		else if (nByteCount >= 2 && IsSeparator(pText[0]) && IsSeparator(pText[1]))
		{
			// "\\server\share": the root ends after the share name.
			size_t nIndex = 2;
			for (int nNameIndex = 0; nNameIndex < 2 && nIndex < nByteCount; ++nNameIndex)
			{
				while (nIndex < nByteCount && !IsSeparator(pText[nIndex]))
				{
					++nIndex;
				}
				while (nIndex < nByteCount && IsSeparator(pText[nIndex]))
				{
					++nIndex;
				}
			}
			nRootEndIndex = nIndex;
		}

		if (nRootEndIndex > 0)
		{
			m_bIsAbsolute = true;
			m_sRootText = VspString(pText, nRootEndIndex);
			AppendRelativeText(VspString(pText + nRootEndIndex, nByteCount - nRootEndIndex));
			return;
		}

		if (IsSeparator(pText[0]))
		{
			// "/a/b": relative to the root of the current drive.
			m_bIsAbsolute = true;
		}
		AppendRelativeText(sBasePath);
	}

	void VspPathBuilder::Append(const VspString& sRelativeComponent)
	{
		if (sRelativeComponent.IsEmpty())
		{
			return;
		}
		if (!m_bIsAbsolute && m_Components.IsEmpty() && m_sRootText.IsEmpty())
		{
			// Nothing to build on: a path without a base has no meaning, so the
			// caller gets an empty one instead of a path relative to wherever the
			// process happens to run.
			return;
		}

		AppendRelativeText(sRelativeComponent);
	}

	void VspPathBuilder::AppendIfNotEmpty(const VspString& sRelativeComponent)
	{
		Append(sRelativeComponent);
	}

	void VspPathBuilder::AppendRelativeText(const VspString& sRelativeText)
	{
		// Both separators are accepted, and a ".." pops from a working copy of the
		// components while the loop walks: splitting the text into segments and
		// resolving them ONE AT A TIME in a second pass is what keeps the order of
		// ".." and ordinary segments intact.
		struct TextSegment
		{
			size_t nStartIndex = 0;
			size_t nByteCount = 0;
		};

		ArrayList<TextSegment> segments;
		{
			const char* pText = sRelativeText.GetData();
			const size_t nByteCount = sRelativeText.GetByteLength();

			size_t nIndex = 0;
			while (nIndex < nByteCount)
			{
				while (nIndex < nByteCount && IsSeparator(pText[nIndex]))
				{
					++nIndex;
				}
				if (nIndex >= nByteCount)
				{
					break;
				}

				const size_t nSegmentStart = nIndex;
				while (nIndex < nByteCount && !IsSeparator(pText[nIndex]))
				{
					++nIndex;
				}
				segments.Add(TextSegment{ nSegmentStart, nIndex - nSegmentStart });
			}
		}

		for (size_t nSegmentIndex = 0; nSegmentIndex < segments.GetSize(); ++nSegmentIndex)
		{
			const TextSegment& segment = segments[nSegmentIndex];
			const VspString sComponent(sRelativeText.GetData() + segment.nStartIndex, segment.nByteCount);

			if (IsCurrentDirectorySegment(sComponent))
			{
				continue;   // "." changes nothing.
			}
			if (IsParentDirectorySegment(sComponent))
			{
				// ".." takes one component away; with nothing left to take it is
				// not a path anyone can build, so it is dropped rather than kept -
				// keeping it would hand the file system a path with a ".." in it.
				if (!m_Components.IsEmpty())
				{
					m_Components.PopBack();
				}
				continue;
			}
			if (m_Components.GetSize() >= k_nMaxComponentCount)
			{
				// A path deeper than the builder keeps is a configuration mistake;
				// the rest is dropped, which the empty result reports.
				return;
			}

			m_Components.Add(PathComponent{ sComponent });
		}
	}

	VspString VspPathBuilder::JoinComponents() const
	{
		if (!m_bIsAbsolute && m_Components.IsEmpty())
		{
			return VspString();
		}

		VspString sPath = m_sRootText;

		for (size_t nComponentIndex = 0; nComponentIndex < m_Components.GetSize(); ++nComponentIndex)
		{
			// ONE separator, always: a rooted path has none yet and gets its leading
			// one here, a drive root ("C:") or a share root ("\\server\share") gets
			// the separator between it and the component that follows.
			sPath.Append(&k_cSeparator, 1);
			sPath.Append(m_Components[nComponentIndex].sText.GetData(), m_Components[nComponentIndex].sText.GetByteLength());
		}
		return sPath;
	}

	VspString VspPathBuilder::ToPath() const
	{
		return JoinComponents();
	}

	VspString VspPathBuilder::ToPathWith(const VspString& sRelativeComponent) const
	{
		VspPathBuilder builder = *this;
		builder.Append(sRelativeComponent);
		return builder.ToPath();
	}
}
