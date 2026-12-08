// Moved from Engine/Source/Runtime/ScriptBackend/Src/ScriptBackend.cpp so test code lives under Engine/Source/Tests.
#include <cstddef>
#include <cstdint>
#include <cstring>
#include "Core/Core.h"
#include "Core/String/String.h"
#include "Core/String/StringFormat.h"
#include "Core/Logging/Log.h"
#include "ScriptBackend/BridgeFunctions.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "BridgeProtocolTests";

	// -------------------------------------------------------------------------
	// The managed bridge table contract (M-03), checked without a managed runtime.
	// -------------------------------------------------------------------------
	// The REAL bootstrap goes through ManagedBridgeDetail::ValidateBridgeTable
	// (BridgeFunctions.h) before any slot is called. These checks hand the same
	// validator a synthetic table, so the refusal rules a run depends on are
	// tested as code: the version, the advertised and configured slot counts and
	// EVERY slot pointer are validated, and a refused table resolves NOTHING.
	// -------------------------------------------------------------------------
	int32 RunBridgeProtocolSelfTest(char* pOutUtf8, int32 nCapacityBytes)
	{
		if (pOutUtf8 == nullptr || nCapacityBytes <= 0)
		{
			LOG_ERROR(kLogTag, "RunBridgeProtocolSelfTest: a buffer of {} byte(s) cannot receive the report.", nCapacityBytes);
			return -1;
		}

		String sReport;
		int32 nCheckCount = 0;
		int32 nFailedCheckCount = 0;
		auto AppendCheck = [&sReport, &nCheckCount, &nFailedCheckCount](bool bHasPassed, const char* pDescription)
		{
			++nCheckCount;
			if (!bHasPassed)
			{
				++nFailedCheckCount;
			}
			sReport.Append(bHasPassed ? "  [PASS] " : "  [FAIL] ");
			sReport.Append(pDescription);
			sReport.Append("\n");
		};

		constexpr size_t nTableSlotCount = ManagedBridgeDetail::kBridgeTableSlotCount;
		void* aTable[nTableSlotCount] = {};
		auto ResetTable = [&aTable]()
		{
			aTable[0] = reinterpret_cast<void*>(static_cast<uintptr_t>(ManagedBridgeDetail::kBridgeProtocolVersion));
			aTable[1] = reinterpret_cast<void*>(static_cast<uintptr_t>(ManagedBridgeDetail::kBridgeFunctionSlotCount));
			for (size_t nSlot = ManagedBridgeDetail::kBridgeHeaderSlotCount; nSlot < nTableSlotCount; ++nSlot)
			{
				// A non-null sentinel: the validator only reads the pointers, so a
				// fake address is enough to prove "this slot is filled".
				aTable[nSlot] = reinterpret_cast<void*>(static_cast<uintptr_t>(0x1000u + nSlot));
			}
		};
		ResetTable();

		// 1 - a well-formed table is accepted AND resolved to the typed members.
		{
			BridgeFunctions functions;
			const ManagedBridgeDetail::BridgeTableValidation validation =
				ManagedBridgeDetail::ValidateBridgeTable(aTable, nTableSlotCount, static_cast<int32>(nTableSlotCount), functions);
			AppendCheck(
				validation.eStatus == ManagedBridgeDetail::BridgeTableStatus::Valid &&
					functions.CreateInstance != nullptr &&
					functions.NotifyAppExit != nullptr,
				"a well-formed bridge table is accepted and resolved to the typed entry points");
		}

		// 2 - a WRONG PROTOCOL VERSION is refused, and nothing is called or resolved.
		{
			aTable[0] = reinterpret_cast<void*>(static_cast<uintptr_t>(ManagedBridgeDetail::kBridgeProtocolVersion + 1u));
			BridgeFunctions functions;
			const ManagedBridgeDetail::BridgeTableValidation validation =
				ManagedBridgeDetail::ValidateBridgeTable(aTable, nTableSlotCount, static_cast<int32>(nTableSlotCount), functions);
			AppendCheck(
				validation.eStatus == ManagedBridgeDetail::BridgeTableStatus::ProtocolVersionMismatch &&
					validation.nAdvertisedVersion == ManagedBridgeDetail::kBridgeProtocolVersion + 1 &&
					functions.CreateInstance == nullptr,
				"a bridge table with the wrong protocol version is refused before any slot is used");
			aTable[0] = reinterpret_cast<void*>(static_cast<uintptr_t>(ManagedBridgeDetail::kBridgeProtocolVersion));
		}

		// 3 - a mismatched ADVERTISED FUNCTION SLOT COUNT is refused.
		{
			aTable[1] = reinterpret_cast<void*>(static_cast<uintptr_t>(ManagedBridgeDetail::kBridgeFunctionSlotCount - 1u));
			BridgeFunctions functions;
			const ManagedBridgeDetail::BridgeTableValidation validation =
				ManagedBridgeDetail::ValidateBridgeTable(aTable, nTableSlotCount, static_cast<int32>(nTableSlotCount), functions);
			AppendCheck(
				validation.eStatus == ManagedBridgeDetail::BridgeTableStatus::SlotCountMismatch &&
					functions.CreateInstance == nullptr,
				"a bridge table advertising the wrong function-slot count is refused");
			aTable[1] = reinterpret_cast<void*>(static_cast<uintptr_t>(ManagedBridgeDetail::kBridgeFunctionSlotCount));
		}

		// 4 - a table SHORTER THAN THE CALLER'S CAPACITY, and a bootstrap that
		//     ADVERTISES a table size other than the contract's, are both refused.
		{
			BridgeFunctions functions;
			const ManagedBridgeDetail::BridgeTableValidation shortCapacity =
				ManagedBridgeDetail::ValidateBridgeTable(aTable, ManagedBridgeDetail::kBridgeHeaderSlotCount, 2, functions);
			// A bootstrap whose own return value names one slot MORE than the
			// contract has is the "we were built against a different protocol"
			// case; the capacity is fine, the advertised count is not.
			const ManagedBridgeDetail::BridgeTableValidation shortReport =
				ManagedBridgeDetail::ValidateBridgeTable(
					aTable, nTableSlotCount, static_cast<int32>(nTableSlotCount) + 1, functions);
			AppendCheck(
				shortCapacity.eStatus == ManagedBridgeDetail::BridgeTableStatus::TableTooSmall &&
					shortReport.eStatus == ManagedBridgeDetail::BridgeTableStatus::AdvertisedCountMismatch &&
					functions.CreateInstance == nullptr,
				"a short bridge table is refused by both the capacity and the advertised-count check");
		}

		// 5 - EVERY function slot is validated: leave one slot null at a time and
		//     the table must be refused, naming that slot, with nothing resolved.
		for (const ManagedBridgeDetail::BridgeFunctionSlotInfo& slotInfo : ManagedBridgeDetail::kBridgeFunctionSlots)
		{
			aTable[slotInfo.nTableSlotIndex] = nullptr;
			BridgeFunctions functions;
			const ManagedBridgeDetail::BridgeTableValidation validation =
				ManagedBridgeDetail::ValidateBridgeTable(aTable, nTableSlotCount, static_cast<int32>(nTableSlotCount), functions);
			String sDescription = VspFormat::Format("the '{}' slot is validated non-null", slotInfo.pName);
			AppendCheck(
				validation.eStatus == ManagedBridgeDetail::BridgeTableStatus::NullFunctionSlot &&
					validation.pFailingSlotName == slotInfo.pName &&
					functions.CreateInstance == nullptr,
				sDescription.GetData());
			aTable[slotInfo.nTableSlotIndex] = reinterpret_cast<void*>(static_cast<uintptr_t>(0x1000u + slotInfo.nTableSlotIndex));
		}

		sReport.Append(VspFormat::Format("SUMMARY: {} of {} check(s) passed\n", nCheckCount - nFailedCheckCount, nCheckCount));

		const size_t nReportByteCount = sReport.GetByteLength();
		if (static_cast<size_t>(nCapacityBytes) <= nReportByteCount)
		{
			LOG_ERROR(kLogTag, "RunBridgeProtocolSelfTest: the report needs {} byte(s); the buffer holds {}.",
				nReportByteCount + 1u, nCapacityBytes);
			return -1;
		}

		std::memcpy(pOutUtf8, sReport.GetData(), nReportByteCount);
		pOutUtf8[nReportByteCount] = '\0';
		return nFailedCheckCount;
	}
}
