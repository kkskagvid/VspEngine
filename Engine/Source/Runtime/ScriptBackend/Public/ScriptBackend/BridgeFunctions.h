#pragma once

#include <cstddef>
#include <cstdint>
#include <cstring>

#include <nethost.h>
#include <hostfxr.h>
#include <coreclr_delegates.h>

#include "Core/Core.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// BridgeFunctions
	// -------------------------------------------------------------------------
	// The managed bridge's entry-point table (VspEngine.NativeBridge in
	// Engine.Managed.dll), fetched once through hostfxr's
	// load_assembly_and_get_function_pointer. Every managed entry point is marked
	// [UnmanagedCallersOnly], so the pointers follow the platform calling
	// convention (CORECLR_DELEGATE_CALLTYPE == the native default on x64).
	//
	// THE TABLE IS SELF-DESCRIBING. It is no longer a bare array of pointers
	// indexed by position:
	//
	//     slot 0         protocol version   (ManagedBridgeDetail::kBridgeProtocolVersion)
	//     slot 1         function-slot count (ManagedBridgeDetail::kBridgeFunctionSlotCount)
	//     slot 2 + n     function slot n     (ManagedBridgeDetail::kBridgeFunctionSlots[n])
	//
	// The bootstrap call passes its table CAPACITY in slots (header included), so
	// the managed side can never write past the caller's buffer, and returns the
	// number of slots THIS managed bridge needs. The host validates the version,
	// the advertised count and every slot pointer BEFORE it calls any of them;
	// a changed or reordered slot is refused at startup with one log line instead
	// of failing at the first call in a user run.
	//
	// ONE LAYOUT DESCRIPTION. kBridgeFunctionSlots is the single list that maps a
	// slot name -> its byte offset inside BridgeFunctions -> its table index; the
	// static_asserts below prove it agrees with the struct's declaration order, so
	// adding a slot is one entry plus one member, never a second index list.
	//
	// OWNERSHIP: this header belongs to DotnetHost, which must not know any
	// business system. Every value that crosses the boundary is a plain C type;
	// scene handles travel as uint32, managed handles as void*, strings as
	// UTF-16 arrays. The script-instance semantics live in Interop/ScriptHost,
	// not here.
	//
	// ASSEMBLY MODEL: the host does not hardcode an assembly name. The first
	// assembly in the manifest is the bootstrap that exports this table;
	// LoadAssembly loads any further assembly (Engine.Managed.UI.dll,
	// GameAssembly.dll, Editor.dll, ...) into the same load context.
	// -------------------------------------------------------------------------

	namespace ManagedBridgeDetail
	{
		// The version of the table layout below. BUMP IT WHENEVER A SLOT CHANGES
		// SIGNATURE, MEANING OR INDEX, or a slot is added/removed: an old staged
		// Engine.Managed.dll is then refused with one clear log instead of being
		// called through a pointer that does not mean what this build thinks.
		constexpr int32 kBridgeProtocolVersion = 2;

		// The table envelope: two uintptr_t-wide header slots, then the functions.
		constexpr size_t kBridgeHeaderSlotCount = 2;
		constexpr size_t kBridgeFunctionSlotCount = 13;
		constexpr size_t kBridgeTableSlotCount = kBridgeHeaderSlotCount + kBridgeFunctionSlotCount;

		// Collects every entry point in one call, so there is exactly ONE loaded
		// copy of the managed bridge assembly. Writes at most nSlotCapacity
		// uintptr_t-wide slots (header included) and returns the number of slots
		// the bridge needs; a caller whose capacity is smaller still learns the
		// required size and refuses the bootstrap.
		using GetBridgeFunctionTableFn = int32 (CORECLR_DELEGATE_CALLTYPE*)(
			void** ppFunctionTable,
			int32 nSlotCapacity);

		// Loads an assembly into the bridge's own load context. Returns 1 on
		// success, 0 on failure (managed exceptions never cross the boundary).
		using LoadAssemblyFn = int32 (CORECLR_DELEGATE_CALLTYPE*)(
			const char_t* pAssemblyPathUtf16);

		// Creates one script instance. Handles and ids are generated on the
		// native side; the returned pointer is the managed object's GCHandle.
		using CreateInstanceFn = void* (CORECLR_DELEGATE_CALLTYPE*)(
			int32 nInstanceId,
			uint32 uGameObjectHandle,
			uint32 uTransformHandle,
			uint32 uComponentHandle,
			const char_t* pTypeNameUtf16);

		using GetScriptTypeCountFn = int32 (CORECLR_DELEGATE_CALLTYPE*)();
		using GetScriptTypeNameFn = void (CORECLR_DELEGATE_CALLTYPE*)(
			int32 nTypeIndex,
			char_t* pBufferUtf16,
			int32 nBufferCapacityUnits);

		using CallOnInitFn = void (CORECLR_DELEGATE_CALLTYPE*)(void* pManagedHandle);
		using CallOnStartFn = void (CORECLR_DELEGATE_CALLTYPE*)(void* pManagedHandle);
		using CallOnUpdateFn = void (CORECLR_DELEGATE_CALLTYPE*)(void* pManagedHandle);
		using DestroyInstanceFn = void (CORECLR_DELEGATE_CALLTYPE*)(void* pManagedHandle);

		// Renders one frame through the managed frame driver.
		using CallRenderFrameFn = void (CORECLR_DELEGATE_CALLTYPE*)();

		// Lets the managed render pipeline release its graphics resources.
		using ReleaseRenderPipelineFn = void (CORECLR_DELEGATE_CALLTYPE*)();

		using CallOnLateUpdateFn = void (CORECLR_DELEGATE_CALLTYPE*)(void* pManagedHandle);
		using CallOnPhysicsUpdateFn = void (CORECLR_DELEGATE_CALLTYPE*)(void* pManagedHandle, float fFixedDeltaSeconds);

		// Tells the managed side that shutdown started, exactly once, BEFORE the
		// script instances are destroyed: the managed handler releases the game
		// module and the code paths that must not outlive the run. The reason is
		// an Application::ExitReason value.
		using NotifyAppExitFn = void (CORECLR_DELEGATE_CALLTYPE*)(int32 nExitReason);
	}

	// The resolved entry points. GetBridgeFunctionTable is fetched by NAME first
	// (it is the bootstrap) and is not a table slot; every other member is filled
	// from the validated table.
	struct BridgeFunctions
	{
		ManagedBridgeDetail::GetBridgeFunctionTableFn GetBridgeFunctionTable = nullptr;

		ManagedBridgeDetail::CreateInstanceFn CreateInstance = nullptr;
		ManagedBridgeDetail::GetScriptTypeCountFn GetScriptTypeCount = nullptr;
		ManagedBridgeDetail::GetScriptTypeNameFn GetScriptTypeName = nullptr;
		ManagedBridgeDetail::CallOnInitFn CallOnInit = nullptr;
		ManagedBridgeDetail::CallOnStartFn CallOnStart = nullptr;
		ManagedBridgeDetail::CallOnUpdateFn CallOnUpdate = nullptr;
		ManagedBridgeDetail::DestroyInstanceFn DestroyInstance = nullptr;
		ManagedBridgeDetail::CallRenderFrameFn CallRenderFrame = nullptr;
		ManagedBridgeDetail::LoadAssemblyFn LoadAssembly = nullptr;
		ManagedBridgeDetail::ReleaseRenderPipelineFn ReleaseRenderPipeline = nullptr;
		ManagedBridgeDetail::CallOnLateUpdateFn CallOnLateUpdate = nullptr;
		ManagedBridgeDetail::CallOnPhysicsUpdateFn CallOnPhysicsUpdate = nullptr;
		ManagedBridgeDetail::NotifyAppExitFn NotifyAppExit = nullptr;

		// True once the bootstrap AND every table slot are present. The host calls
		// this after validation; a partial table is refused, never used.
		bool IsComplete() const
		{
			return GetBridgeFunctionTable != nullptr && CreateInstance != nullptr &&
				GetScriptTypeCount != nullptr && GetScriptTypeName != nullptr &&
				CallOnInit != nullptr && CallOnStart != nullptr && CallOnUpdate != nullptr &&
				DestroyInstance != nullptr && CallRenderFrame != nullptr &&
				LoadAssembly != nullptr && ReleaseRenderPipeline != nullptr &&
				CallOnLateUpdate != nullptr && CallOnPhysicsUpdate != nullptr &&
				NotifyAppExit != nullptr;
		}
	};

	namespace ManagedBridgeDetail
	{
		// ONE description of a function slot: the name a log line reports, where
		// the pointer lives inside BridgeFunctions, and where it sits in the table.
		struct BridgeFunctionSlotInfo
		{
			const char* pName;
			size_t nByteOffset;
			size_t nTableSlotIndex;
		};

		// THE LAYOUT, in declaration order. Every entry's table index must be
		// kBridgeHeaderSlotCount + its position and its byte offset must be
		// pointer 1 + position (the bootstrap pointer is pointer 0); the
		// static_asserts below enforce both.
		inline constexpr BridgeFunctionSlotInfo kBridgeFunctionSlots[] =
		{
			{ "CreateInstance",      offsetof(BridgeFunctions, CreateInstance),      kBridgeHeaderSlotCount + 0 },
			{ "GetScriptTypeCount",  offsetof(BridgeFunctions, GetScriptTypeCount),  kBridgeHeaderSlotCount + 1 },
			{ "GetScriptTypeName",   offsetof(BridgeFunctions, GetScriptTypeName),   kBridgeHeaderSlotCount + 2 },
			{ "CallOnInit",          offsetof(BridgeFunctions, CallOnInit),          kBridgeHeaderSlotCount + 3 },
			{ "CallOnStart",         offsetof(BridgeFunctions, CallOnStart),         kBridgeHeaderSlotCount + 4 },
			{ "CallOnUpdate",        offsetof(BridgeFunctions, CallOnUpdate),        kBridgeHeaderSlotCount + 5 },
			{ "DestroyInstance",     offsetof(BridgeFunctions, DestroyInstance),     kBridgeHeaderSlotCount + 6 },
			{ "CallRenderFrame",     offsetof(BridgeFunctions, CallRenderFrame),     kBridgeHeaderSlotCount + 7 },
			{ "LoadAssembly",        offsetof(BridgeFunctions, LoadAssembly),        kBridgeHeaderSlotCount + 8 },
			{ "ReleaseRenderPipeline", offsetof(BridgeFunctions, ReleaseRenderPipeline), kBridgeHeaderSlotCount + 9 },
			{ "CallOnLateUpdate",    offsetof(BridgeFunctions, CallOnLateUpdate),    kBridgeHeaderSlotCount + 10 },
			{ "CallOnPhysicsUpdate", offsetof(BridgeFunctions, CallOnPhysicsUpdate), kBridgeHeaderSlotCount + 11 },
			{ "NotifyAppExit",       offsetof(BridgeFunctions, NotifyAppExit),       kBridgeHeaderSlotCount + 12 },
		};

		constexpr size_t kBridgeFunctionSlotInfoCount =
			sizeof(kBridgeFunctionSlots) / sizeof(kBridgeFunctionSlots[0]);

		// COMPILE-TIME PROOF THAT THE TABLE AND THE STRUCT AGREE. A member added
		// to BridgeFunctions without its description entry (or listed in another
		// order) makes this file fail to compile, which is the point.
		static_assert(kBridgeFunctionSlotInfoCount == kBridgeFunctionSlotCount,
			"every managed bridge function slot needs exactly one layout entry");
		static_assert(sizeof(BridgeFunctions) == (1 + kBridgeFunctionSlotCount) * sizeof(void*),
			"BridgeFunctions must be the bootstrap pointer plus one pointer per function slot, with no padding");

		constexpr bool IsBridgeFunctionLayoutConsistent()
		{
			for (size_t nSlot = 0; nSlot < kBridgeFunctionSlotInfoCount; ++nSlot)
			{
				if (kBridgeFunctionSlots[nSlot].nTableSlotIndex != kBridgeHeaderSlotCount + nSlot)
				{
					return false;
				}
				if (kBridgeFunctionSlots[nSlot].nByteOffset != (1 + nSlot) * sizeof(void*))
				{
					return false;
				}
			}
			return true;
		}

		static_assert(IsBridgeFunctionLayoutConsistent(),
			"the layout description and BridgeFunctions' declaration order disagree");

		// What ValidateBridgeTable found.
		enum class BridgeTableStatus
		{
			Valid = 0,
			TableTooSmall,             // the caller's capacity cannot hold the table
			AdvertisedCountMismatch,   // the bootstrap's returned slot count is not the contract's
			ProtocolVersionMismatch,   // slot 0 disagrees with kBridgeProtocolVersion
			SlotCountMismatch,         // slot 1 (or the bootstrap's return) disagrees with kBridgeFunctionSlotCount
			NullFunctionSlot,          // one of the function slots is null
		};

		struct BridgeTableValidation
		{
			BridgeTableStatus eStatus = BridgeTableStatus::TableTooSmall;
			int32 nAdvertisedTableSlotCount = -1;   // what the bootstrap's return said
			int32 nAdvertisedVersion = -1;          // table slot 0
			int32 nAdvertisedFunctionSlotCount = -1; // table slot 1
			const char* pFailingSlotName = nullptr;  // the null slot, when NullFunctionSlot
		};

		// VALIDATES THE TABLE WITHOUT CALLING ANY OF IT. Reads the envelope and
		// every slot pointer, and fills outFunctions only when the whole table is
		// valid; a mismatch names the reason, the expected/actual version or count,
		// and the null slot, so the caller can log ONE line and refuse to start.
		inline BridgeTableValidation ValidateBridgeTable(
			void* const* ppTable,
			size_t nTableCapacitySlots,
			int32 nAdvertisedTableSlotCount,
			BridgeFunctions& outFunctions)
		{
			BridgeTableValidation validation;
			validation.nAdvertisedTableSlotCount = nAdvertisedTableSlotCount;

			// The envelope is readable only when two slots fit; report what was
			// there so the log can name the version/count that was advertised.
			if (ppTable != nullptr && nTableCapacitySlots >= kBridgeHeaderSlotCount)
			{
				validation.nAdvertisedVersion = static_cast<int32>(reinterpret_cast<uintptr_t>(ppTable[0]));
				validation.nAdvertisedFunctionSlotCount = static_cast<int32>(reinterpret_cast<uintptr_t>(ppTable[1]));
			}

			if (ppTable == nullptr ||
				nTableCapacitySlots < kBridgeTableSlotCount ||
				nAdvertisedTableSlotCount < static_cast<int32>(kBridgeTableSlotCount))
			{
				validation.eStatus = BridgeTableStatus::TableTooSmall;
				return validation;
			}

			if (nAdvertisedTableSlotCount != static_cast<int32>(kBridgeTableSlotCount))
			{
				validation.eStatus = BridgeTableStatus::AdvertisedCountMismatch;
				return validation;
			}

			if (validation.nAdvertisedVersion != kBridgeProtocolVersion)
			{
				validation.eStatus = BridgeTableStatus::ProtocolVersionMismatch;
				return validation;
			}

			if (static_cast<size_t>(validation.nAdvertisedFunctionSlotCount) != kBridgeFunctionSlotCount)
			{
				validation.eStatus = BridgeTableStatus::SlotCountMismatch;
				return validation;
			}

			for (size_t nSlot = 0; nSlot < kBridgeFunctionSlotInfoCount; ++nSlot)
			{
				if (ppTable[kBridgeFunctionSlots[nSlot].nTableSlotIndex] == nullptr)
				{
					validation.eStatus = BridgeTableStatus::NullFunctionSlot;
					validation.pFailingSlotName = kBridgeFunctionSlots[nSlot].pName;
					return validation;
				}
			}

			// The table is valid: copy each slot into the typed member it belongs
			// to. memcpy keeps the write well-defined; the offsets were proven
			// above to be the members' own offsets.
			unsigned char* pFunctionsBytes = reinterpret_cast<unsigned char*>(&outFunctions);
			for (size_t nSlot = 0; nSlot < kBridgeFunctionSlotInfoCount; ++nSlot)
			{
				std::memcpy(
					pFunctionsBytes + kBridgeFunctionSlots[nSlot].nByteOffset,
					&ppTable[kBridgeFunctionSlots[nSlot].nTableSlotIndex],
					sizeof(void*));
			}

			validation.eStatus = BridgeTableStatus::Valid;
			return validation;
		}
	}
}
