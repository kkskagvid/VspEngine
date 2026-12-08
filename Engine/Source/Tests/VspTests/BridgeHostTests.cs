using System;
using System.Runtime.InteropServices;
using System.Text;

using VspEngine;

namespace VspTests
{
	/// <summary>
	/// ASKS THE MANAGED BRIDGE AND THE SCRIPT HOST CONTRACT TO ANSWER FOR
	/// THEMSELVES (M-02, M-03).
	///
	/// The native side validates the bridge table before it calls any slot
	/// (BridgeFunctions.h: one layout description, static_asserts on the table
	/// size, ValidateBridgeTable). This suite checks the MANAGED half of the same
	/// contract, which is the half a run cannot prove by compiling:
	///
	///   * the protocol constants each side mirrors are one story (version, slot
	///     count, header slots), so a table written by this assembly describes
	///     itself exactly as BridgeFunctions.h expects;
	///   * every script lifecycle hook CONTAINS a throwing script instead of
	///     letting the exception escape the [UnmanagedCallersOnly] frame: the
	///     hook's user code ran, the exception was counted, and nothing threw out;
	///   * DestroyInstance releases the GCHandle even when the script's OnDestroy
	///     throws, so a contained exception does not also leak the pin.
	///
	/// The throwing script is a real ScriptBehaviour driven through the REAL
	/// bridge entry points with a real GCHandle - this is the same call path the
	/// native host takes, not a copy of it.
	/// </summary>
	public static class BridgeHostSelfTest
	{
		/// <summary>A ScriptBehaviour whose every hook throws, to prove the hooks contain it.</summary>
		private sealed class ThrowingScriptBehaviour : ScriptBehaviour
		{
			public int InitCount;
			public int StartCount;
			public int UpdateCount;
			public int LateUpdateCount;
			public int PhysicsUpdateCount;
			public int DestroyCount;

			public override void OnInit()
			{
				++InitCount;
				throw new InvalidOperationException("intentional OnInit failure (BridgeHostSelfTest)");
			}

			public override void OnStart()
			{
				++StartCount;
				throw new InvalidOperationException("intentional OnStart failure (BridgeHostSelfTest)");
			}

			public override void OnUpdate()
			{
				++UpdateCount;
				throw new InvalidOperationException("intentional OnUpdate failure (BridgeHostSelfTest)");
			}

			public override void OnLateUpdate()
			{
				++LateUpdateCount;
				throw new InvalidOperationException("intentional OnLateUpdate failure (BridgeHostSelfTest)");
			}

			public override void OnPhysicsUpdate(float fixedDeltaTime)
			{
				++PhysicsUpdateCount;
				throw new InvalidOperationException("intentional OnPhysicsUpdate failure (BridgeHostSelfTest)");
			}

			public override void OnDestroy()
			{
				++DestroyCount;
				throw new InvalidOperationException("intentional OnDestroy failure (BridgeHostSelfTest)");
			}
		}

		public static int Run(out string reportText)
		{
			StringBuilder report = new StringBuilder();
			int checkCount = 0;
			int failedCheckCount = 0;

			void Check(bool hasPassed, string description)
			{
				++checkCount;
				if (!hasPassed)
				{
					++failedCheckCount;
				}
				report.Append(hasPassed ? "  [PASS] " : "  [FAIL] ").Append(description).Append('\n');
			}

			// 1 - the table's self-description is the one BridgeFunctions.h validates.
			//     A header of two slots (version + function count) in front of the
			//     function slots is what both sides compile against.
			Check(NativeBridge.BridgeProtocolVersion == 2,
				"the managed bridge speaks protocol version 2");
			Check(NativeBridge.BridgeFunctionSlotCount == 13,
				"the managed bridge fills 13 function slots (12 lifecycle/render slots + AppExit)");
			Check(NativeBridge.BridgeTableSlotCount == NativeBridge.BridgeFunctionSlotCount + 2,
				"the bridge table is a two-slot header followed by the function slots");

			// 2 - a script that throws in EVERY hook is contained, not fatal.
			//     The counters prove the user code actually ran (the exception is
			//     thrown after the counter) and that the hook counted the failure.
			ThrowingScriptBehaviour behaviour = new ThrowingScriptBehaviour();
			GCHandle handle = GCHandle.Alloc(behaviour);
			IntPtr handlePtr = GCHandle.ToIntPtr(handle);

			bool escapedException = false;
			try
			{
				try
				{
					NativeBridge.CallOnInit(handlePtr);
					NativeBridge.CallOnStart(handlePtr);
					NativeBridge.CallOnUpdate(handlePtr);
					NativeBridge.CallOnLateUpdate(handlePtr);
					NativeBridge.CallOnPhysicsUpdate(handlePtr, 1.0f / 60.0f);
				}
				catch
				{
					escapedException = true;
				}

				Check(!escapedException,
					"no lifecycle hook lets a script exception escape the bridge");
				Check(behaviour.InitCount == 1 && behaviour.StartCount == 1 &&
					behaviour.UpdateCount == 1 && behaviour.LateUpdateCount == 1 &&
					behaviour.PhysicsUpdateCount == 1,
					"every lifecycle hook ran the throwing script exactly once");
				Check(NativeBridge.GetLifecycleErrorCount("OnInit") >= 1 &&
					NativeBridge.GetLifecycleErrorCount("OnStart") >= 1 &&
					NativeBridge.GetLifecycleErrorCount("OnUpdate") >= 1 &&
					NativeBridge.GetLifecycleErrorCount("OnLateUpdate") >= 1 &&
					NativeBridge.GetLifecycleErrorCount("OnPhysicsUpdate") >= 1,
					"every contained lifecycle exception was counted per hook");
				Check(NativeBridge.GetTotalLifecycleErrorCount() >= 5,
					"the run's total contained-exception count includes every hook");
			}
			finally
			{
				// 3 - OnDestroy ALSO throws, and DestroyInstance must still free the
				//     GCHandle: a contained exception is not a leaked pin.
				NativeBridge.DestroyInstance(handlePtr);
			}

			Check(behaviour.DestroyCount == 1,
				"DestroyInstance ran the throwing OnDestroy exactly once");
			Check(NativeBridge.GetLifecycleErrorCount("OnDestroy") >= 1,
				"a throwing OnDestroy was contained and counted");

			bool handleWasReleased = false;
			try
			{
				GCHandle releasedHandle = GCHandle.FromIntPtr(handlePtr);
				// Accessing Target of a FREED handle throws; that is the release.
				GCHandleType releasedType = releasedHandle.Target == null
					? GCHandleType.Normal
					: GCHandleType.Normal;
				handleWasReleased = releasedType == GCHandleType.Normal && releasedHandle.Target == null;
			}
			catch (InvalidOperationException)
			{
				handleWasReleased = true;
			}
			catch
			{
				handleWasReleased = false;
			}
			Check(handleWasReleased,
				"DestroyInstance released the GCHandle even though OnDestroy threw");

			// 4 - a hook called with an invalid handle is a contained no-op, not a crash.
			bool invalidHandleThrew = false;
			try
			{
				NativeBridge.CallOnUpdate(IntPtr.Zero);
				NativeBridge.DestroyInstance(IntPtr.Zero);
			}
			catch
			{
				invalidHandleThrew = true;
			}
			Check(!invalidHandleThrew,
				"a null script handle is a contained no-op in the lifecycle entry points");

			report.Append("SUMMARY: ").Append(checkCount - failedCheckCount).Append(" of ")
				.Append(checkCount).Append(" check(s) passed\n");
			reportText = report.ToString();
			return failedCheckCount;
		}
	}
}
