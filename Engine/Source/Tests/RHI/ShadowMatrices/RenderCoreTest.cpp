// Moved from Engine/Source/Runtime/RHI/Src/Rhi/RenderCore.cpp so test code lives under Engine/Source/Tests.
#include <cmath>
#include <cstring>
#include "Core/Core.h"
#include "Core/String/String.h"
#include "Core/String/StringFormat.h"
#include "Core/Logging/Log.h"
#include "RHI/RhiTypes.h"
#include "RHI/RenderCore.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "RenderCoreTests";

	namespace
	{
		void TransformPoint(const float matrix[16], const float position[3], float outPosition[3])
		{
			outPosition[0] = (matrix[0] * position[0]) + (matrix[4] * position[1]) + (matrix[8] * position[2]) + matrix[12];
			outPosition[1] = (matrix[1] * position[0]) + (matrix[5] * position[1]) + (matrix[9] * position[2]) + matrix[13];
			outPosition[2] = (matrix[2] * position[0]) + (matrix[6] * position[1]) + (matrix[10] * position[2]) + matrix[14];
		}

		bool IsFiniteMatrix(const float matrix[16])
		{
			for (uint32 uElementIndex = 0u; uElementIndex < 16u; ++uElementIndex)
			{
				if (!std::isfinite(matrix[uElementIndex]))
				{
					return false;
				}
			}
			return true;
		}
	}

	int32 RunShadowSelfTest(char* pOutUtf8, int32 nCapacityBytes)
	{
		if (pOutUtf8 == nullptr || nCapacityBytes <= 0)
		{
			LOG_ERROR(kLogTag, "RunShadowSelfTest: a buffer of {} byte(s) cannot receive the report.", nCapacityBytes);
			return -1;
		}

		String report;
		int32 checkCount = 0;
		int32 failedCheckCount = 0;

		auto AddCheck = [&report, &checkCount, &failedCheckCount](bool bHasPassed, const char* pDescription)
		{
			++checkCount;
			if (!bHasPassed)
			{
				++failedCheckCount;
			}
			report.Append(bHasPassed ? "  [PASS] " : "  [FAIL] ");
			report.Append(pDescription);
			report.Append("\n");
		};

		// 1 - a frame with no camera has no shadow matrices to build.
		float lightView[16] = {};
		float lightViewProjection[16] = {};
		RhiFrameCamera cameraWithout = {};
		AddCheck(
			!RenderCore::BuildLightSpaceMatrices(cameraWithout, nullptr, lightView, lightViewProjection),
			"a frame with no camera builds no shadow matrices");

		// A camera at the origin looking down -Z, seeing 100 units ahead, lit from
		// straight above - the simplest scene a shadow box can be fitted to.
		RhiFrameCamera camera = {};
		camera.bIsSet = true;
		camera.fPosition[0] = 0.0f;
		camera.fPosition[1] = 0.0f;
		camera.fPosition[2] = 0.0f;
		camera.fNearClipPlane = 0.1f;
		camera.fFarClipPlane = 100.0f;

		const float lightDown[4] = { 0.0f, -1.0f, 0.0f, 1.0f };
		const bool bBuilt = RenderCore::BuildLightSpaceMatrices(camera, lightDown, lightView, lightViewProjection);
		AddCheck(bBuilt, "a frame with a camera and a light builds both matrices");
		AddCheck(IsFiniteMatrix(lightView) && IsFiniteMatrix(lightViewProjection),
			"both matrices hold finite numbers");

		// 2 - the box is centred on the camera: the camera's own position lands in
		// the middle of the light's view and inside the [0, 1] depth range.
		float cameraInLightSpace[3] = {};
		TransformPoint(lightViewProjection, camera.fPosition, cameraInLightSpace);
		AddCheck(
			std::fabs(cameraInLightSpace[0]) < 0.001f && std::fabs(cameraInLightSpace[1]) < 0.001f &&
				cameraInLightSpace[2] > 0.0f && cameraInLightSpace[2] < 1.0f,
			"the camera's position lands in the middle of the light's box, inside the depth range");

		// 3 - the light's direction is the box's depth axis: a point one unit along
		// the way the light TRAVELS is deeper than the centre - the light's own view
		// looks along its direction, so "further from the light" is "deeper".
		const float alongLight[3] = { camera.fPosition[0], camera.fPosition[1] - 1.0f, camera.fPosition[2] };
		float alongLightInLightSpace[3] = {};
		TransformPoint(lightViewProjection, alongLight, alongLightInLightSpace);
		AddCheck(
			alongLightInLightSpace[2] > cameraInLightSpace[2],
			"a point the light travels towards is deeper than the centre");

		// 4 - and one unit the other way is shallower, which is what "depth along the
		// light" means: the axis really is the light's direction and not its negative.
		const float againstLight[3] = { camera.fPosition[0], camera.fPosition[1] + 1.0f, camera.fPosition[2] };
		float againstLightInLightSpace[3] = {};
		TransformPoint(lightViewProjection, againstLight, againstLightInLightSpace);
		AddCheck(
			againstLightInLightSpace[2] < cameraInLightSpace[2] && againstLightInLightSpace[2] > 0.0f,
			"a point the light travels away from is shallower than the centre, and still inside the range");

		report.Append(VspFormat::Format("SUMMARY: {} of {} check(s) passed\n", checkCount - failedCheckCount, checkCount));

		const size_t nReportByteCount = report.GetByteLength();
		if (static_cast<size_t>(nCapacityBytes) <= nReportByteCount)
		{
			LOG_ERROR(kLogTag, "RunShadowSelfTest: the report needs {} byte(s); the buffer holds {}.",
				nReportByteCount + 1u, nCapacityBytes);
			return -1;
		}

		memcpy(pOutUtf8, report.GetData(), nReportByteCount);
		pOutUtf8[nReportByteCount] = '\0';
		return failedCheckCount;
	}

	// -------------------------------------------------------------------------
	// RHI handle self-test
	// -------------------------------------------------------------------------
	// The handle contract RhiTypes.h declares, checked without a device: the
	// encode/decode of every field, a create -> destroy -> re-create sequence, and
	// the stale handle that sequence leaves behind. It runs over the SAME helpers
	// the Vulkan renderer's resource tables use (AcquireRhiHandleSlot,
	// RhiHandleSlot::Release and ResolveRhiHandle), so a pass here is the lookup
	// rule every resource table runs - not a second implementation of it.
	namespace
	{
		// One entry of the fake table: the slot contract is all the helpers read,
		// so the test needs neither a device nor a resource.
		struct RhiHandleSelfTestEntry : RhiHandleSlot
		{
		};

		uint32 AcquireSelfTestHandle(ArrayList<RhiHandleSelfTestEntry>& Table, RhiHandleKind eKind)
		{
			RhiHandleSelfTestEntry entry;
			entry.bIsActive = true;
			return AcquireRhiHandleSlot(Table, entry, eKind);
		}
	}

	int32 RunRhiHandleSelfTest(char* pOutUtf8, int32 nCapacityBytes)
	{
		if (pOutUtf8 == nullptr || nCapacityBytes <= 0)
		{
			LOG_ERROR(kLogTag, "RunRhiHandleSelfTest: a buffer of {} byte(s) cannot receive the report.", nCapacityBytes);
			return -1;
		}

		String report;
		int32 checkCount = 0;
		int32 failedCheckCount = 0;

		auto AddCheck = [&report, &checkCount, &failedCheckCount](bool bHasPassed, const char* pDescription)
		{
			++checkCount;
			if (!bHasPassed)
			{
				++failedCheckCount;
			}
			report.Append(bHasPassed ? "  [PASS] " : "  [FAIL] ");
			report.Append(pDescription);
			report.Append("\n");
		};

		// 1 - the layout: every field round-trips, and slot 0 of generation 0 is
		// still a handle (0 is reserved for "invalid").
		const uint32 uSample = MakeRhiHandle(RhiHandleKind::Buffer, 3u, 7u);
		AddCheck(GetRhiHandleKind(uSample) == RhiHandleKind::Buffer && GetRhiHandleGeneration(uSample) == 3u &&
			GetRhiHandleSlotIndex(uSample) == 7u,
			"a handle round-trips its kind, generation and slot");
		AddCheck(MakeRhiHandle(RhiHandleKind::Buffer, 0u, 0u) != k_nInvalidRhiHandle,
			"the first slot of generation 0 is still a non-zero (valid) handle");
		AddCheck(MakeRhiHandle(RhiHandleKind::Buffer, 0u, 0u) != MakeRhiHandle(RhiHandleKind::Texture, 0u, 0u),
			"the same slot and generation of two kinds are two different handles");

		// 2 - create / destroy / re-create over the shared slot helpers. This is the
		// acceptance sequence: the re-created resource takes the released SLOT, and
		// the handle of the destroyed resource has to stop resolving.
		ArrayList<RhiHandleSelfTestEntry> table;
		const uint32 uFirst = AcquireSelfTestHandle(table, RhiHandleKind::Buffer);
		uint32 uSlotIndex = UINT32_MAX;
		AddCheck(table.GetSize() == 1u && table[0].bIsActive,
			"creating a resource occupies one live slot");
		AddCheck(ResolveRhiHandle(RhiHandleKind::Buffer, uFirst, table, uSlotIndex) == RhiHandleResolution::Resolved,
			"the handle of a live resource resolves");
		AddCheck(uSlotIndex == GetRhiHandleSlotIndex(uFirst),
			"it resolves to the slot the handle was made for");

		table[0].Release();
		AddCheck(!table[0].bIsActive, "destroying a resource releases its slot");
		uSlotIndex = UINT32_MAX;
		AddCheck(ResolveRhiHandle(RhiHandleKind::Buffer, uFirst, table, uSlotIndex) == RhiHandleResolution::SlotReleased,
			"the handle of the destroyed resource no longer resolves");

		const uint32 uSecond = AcquireSelfTestHandle(table, RhiHandleKind::Buffer);
		AddCheck(table.GetSize() == 1u, "creating again reuses the released slot instead of growing the table");
		AddCheck(GetRhiHandleSlotIndex(uSecond) == GetRhiHandleSlotIndex(uFirst),
			"the new resource lives in the same slot");
		AddCheck(GetRhiHandleGeneration(uSecond) ==
			((GetRhiHandleGeneration(uFirst) + 1u) & k_nRhiHandleGenerationMask),
			"reusing the slot bumps the generation");
		AddCheck(uSecond != uFirst, "the new resource has a different handle");

		// THE ACCEPTANCE CHECK: the stale handle names the slot the new resource took
		// over, and the full-handle compare has to reject it. VulkanRenderer::
		// FindResource turns exactly this resolution into a null result and, with
		// k_bLogRejectedRhiHandle on (Debug builds), one Log line naming it.
		uSlotIndex = UINT32_MAX;
		AddCheck(ResolveRhiHandle(RhiHandleKind::Buffer, uFirst, table, uSlotIndex) ==
			RhiHandleResolution::StaleGeneration,
			"a stale handle is rejected even though its slot is occupied again");
		AddCheck(ResolveRhiHandle(RhiHandleKind::Buffer, uSecond, table, uSlotIndex) ==
			RhiHandleResolution::Resolved,
			"the handle of the re-created resource resolves");

		// 3 - the kind tag, the range and the "no handle" rule.
		AddCheck(ResolveRhiHandle(RhiHandleKind::Texture, uSecond, table, uSlotIndex) ==
			RhiHandleResolution::KindMismatch,
			"another kind's tag on the same slot and generation is rejected");
		AddCheck(ResolveRhiHandle(RhiHandleKind::Buffer, MakeRhiHandle(RhiHandleKind::Buffer, 0u, 999u), table,
			uSlotIndex) == RhiHandleResolution::SlotOutOfRange,
			"a handle whose slot is outside the table is rejected");
		AddCheck(ResolveRhiHandle(RhiHandleKind::Buffer, k_nInvalidRhiHandle, table, uSlotIndex) ==
			RhiHandleResolution::InvalidHandle,
			"handle 0 is \"no handle\", not a resolution");

		// 4 - the generation is an 8-bit field: it wraps at the field, never into the
		// kind tag (and never goes backwards except for that documented wrap).
		RhiHandleSelfTestEntry wrappedSlot;
		wrappedSlot.bIsActive = true;
		wrappedSlot.uGeneration = k_nRhiHandleGenerationMask;
		wrappedSlot.Release();
		AddCheck(wrappedSlot.uGeneration == 0u,
			"the generation wraps at its 8-bit field instead of overflowing into the kind tag");

		report.Append(VspFormat::Format("SUMMARY: {} of {} check(s) passed\n", checkCount - failedCheckCount, checkCount));

		const size_t nReportByteCount = report.GetByteLength();
		if (static_cast<size_t>(nCapacityBytes) <= nReportByteCount)
		{
			LOG_ERROR(kLogTag, "RunRhiHandleSelfTest: the report needs {} byte(s); the buffer holds {}.",
				nReportByteCount + 1u, nCapacityBytes);
			return -1;
		}

		memcpy(pOutUtf8, report.GetData(), nReportByteCount);
		pOutUtf8[nReportByteCount] = '\0';
		return failedCheckCount;
	}
}
