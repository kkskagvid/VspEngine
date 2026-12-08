#include "Core/RuntimePCH.h"

#include <cstdio>
#include <cstring>

#include "Core/Profiler.h"
#include "ScriptBackend/InteropExport.h"

// ---------------------------------------------------------------------------
// Profiler C ABI (native -> managed).
//
// Engine.Managed.Profiler.dll reads the profiler through Engine.Managed's single
// P/Invoke exit; these exports are the native half. Values are plain C types:
// names are copied into a caller-owned UTF-8 buffer, statistics are doubles, and
// nothing crosses the boundary by pointer into live profiler state.
// ---------------------------------------------------------------------------

CSHARP_EXPORT int32 VspProfiler_IsEnabled(void)
{
	return Vsp::Profiler::Get().IsEnabled() ? 1 : 0;
}

// Returns 1 when a snapshot was available. Every output is a plain number; the
// zone table is read through VspProfiler_GetZone by index.
CSHARP_EXPORT int32 VspProfiler_TryCapture(
	double* pOutFrameMilliseconds,
	double* pOutTotalProfiledMilliseconds,
	uint64* pOutFrameIndex,
	int32* pOutZoneCount)
{
	Vsp::ProfilerFrameSnapshot snapshot;
	if (!Vsp::Profiler::Get().CaptureSnapshot(snapshot))
	{
		if (pOutFrameMilliseconds != nullptr) { *pOutFrameMilliseconds = 0.0; }
		if (pOutTotalProfiledMilliseconds != nullptr) { *pOutTotalProfiledMilliseconds = 0.0; }
		if (pOutFrameIndex != nullptr) { *pOutFrameIndex = 0; }
		if (pOutZoneCount != nullptr) { *pOutZoneCount = 0; }
		return 0;
	}

	if (pOutFrameMilliseconds != nullptr) { *pOutFrameMilliseconds = snapshot.fFrameMilliseconds; }
	if (pOutTotalProfiledMilliseconds != nullptr) { *pOutTotalProfiledMilliseconds = snapshot.fTotalProfiledMilliseconds; }
	if (pOutFrameIndex != nullptr) { *pOutFrameIndex = snapshot.uFrameIndex; }
	if (pOutZoneCount != nullptr) { *pOutZoneCount = static_cast<int32>(snapshot.uZoneCount); }
	return 1;
}

// Copies one zone's name (NUL-terminated, truncated) and statistics. Returns 1
// when the index addresses a zone of the current snapshot.
CSHARP_EXPORT int32 VspProfiler_GetZone(
	int32 nZoneIndex,
	char* pOutNameUtf8,
	int32 nNameCapacity,
	uint64* pOutCallCount,
	double* pOutTotalMilliseconds,
	double* pOutMinimumMilliseconds,
	double* pOutMaximumMilliseconds,
	double* pOutAverageMilliseconds)
{
	Vsp::ProfilerFrameSnapshot snapshot;
	if (!Vsp::Profiler::Get().CaptureSnapshot(snapshot) ||
		nZoneIndex < 0 || static_cast<uint32>(nZoneIndex) >= snapshot.uZoneCount)
	{
		return 0;
	}

	const Vsp::ProfileZoneStats& zone = snapshot.Zones[nZoneIndex];

	if (pOutNameUtf8 != nullptr && nNameCapacity > 0)
	{
		const int32 nCopyCount = (nNameCapacity - 1 < static_cast<int32>(Vsp::k_nProfileNameCapacity - 1))
			? (nNameCapacity - 1)
			: static_cast<int32>(Vsp::k_nProfileNameCapacity - 1);
		std::memcpy(pOutNameUtf8, zone.Name, static_cast<size_t>(nCopyCount));
		pOutNameUtf8[nCopyCount] = '\0';
	}

	if (pOutCallCount != nullptr) { *pOutCallCount = zone.uCallCount; }
	if (pOutTotalMilliseconds != nullptr) { *pOutTotalMilliseconds = zone.fTotalMilliseconds; }
	if (pOutMinimumMilliseconds != nullptr) { *pOutMinimumMilliseconds = zone.fMinMilliseconds; }
	if (pOutMaximumMilliseconds != nullptr) { *pOutMaximumMilliseconds = zone.fMaxMilliseconds; }
	if (pOutAverageMilliseconds != nullptr) { *pOutAverageMilliseconds = zone.fAverageMilliseconds; }
	return 1;
}
