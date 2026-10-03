using System;
using System.Numerics;
using System.Text;

using VspEditor.Viewports;

using VspEngine;

namespace VspTests
{
	/// <summary>
	/// ASKS THE SCENE VIEW'S NAVIGATION AND ITS TRANSFORM TOOLBAR TO ANSWER FOR
	/// THEMSELVES.
	///
	/// Both are pure where it matters. <see cref="SceneNavigation"/> is four numbers
	/// and the maths that turns them into a camera pose, so the orbit, the pan, the
	/// dolly, the basis and the Euler angles the engine needs can all be checked
	/// without a window, a GPU or a scene - and the Euler angles are checked the
	/// strong way, by running them through the ENGINE's own rotation formulas (the
	/// ones VspCore/Classes/Transform.cpp bakes into a local matrix) and asking
	/// whether the camera really looks along the view's forward.
	///
	/// The toolbar writes to a scene object, which a check without a scene cannot
	/// own - so the check runs against the <see cref="ITransformTarget"/> seam
	/// instead: a recorder counts every read and every write, which is what proves
	/// that an edit replaces ONE component of ONE channel, and that an edit with
	/// nothing selected changes nothing at all.
	///
	/// THE ERRORS a few of these checks print are DELIBERATE: proving that a broken
	/// edit is refused means handing the toolbar one. The line before them says so,
	/// which is what tells a reader - and a log checker - which is which.
	///
	/// Returns the number of checks that FAILED and fills <paramref name="reportText"/>
	/// with one line per check plus the summary.
	/// </summary>
	public static class SceneViewSelfTest
	{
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

			SceneNavigation navigation = new SceneNavigation();

			// 1 - an orbit turns the view, and ONLY turns it.
			navigation.Reset(new Vector3(1.5f, -2.0f, 3.25f), 35.0f, 20.0f, 12.0f);
			float yawBefore = navigation.YawDegrees;
			float pitchBefore = navigation.PitchDegrees;
			float distanceBefore = navigation.Distance;
			Vector3 pivotBefore = navigation.Pivot;
			navigation.Orbit(30.0f, 12.0f);
			Check(
				AreClose(navigation.YawDegrees, yawBefore + 30.0f) &&
				AreClose(navigation.PitchDegrees, pitchBefore + 12.0f) &&
				AreClose(navigation.Distance, distanceBefore) &&
				AreClose(navigation.Pivot, pivotBefore),
				"an orbit turns the yaw and the pitch and leaves the distance and the pivot alone");

			// 2 - the pitch never reaches the poles, where the yaw would be lost.
			navigation.Reset(Vector3.Zero, 0.0f, 0.0f, 10.0f);
			navigation.Orbit(0.0f, 500.0f);
			bool isPitchClampedHigh = AreClose(navigation.PitchDegrees, SceneNavigation.MaximumPitchDegrees);
			navigation.Orbit(0.0f, -1000.0f);
			bool isPitchClampedLow = AreClose(navigation.PitchDegrees, SceneNavigation.MinimumPitchDegrees);
			Check(isPitchClampedHigh && isPitchClampedLow,
				"an orbit clamps the pitch to [-89, 89] degrees, so the view never turns past its poles");

			// 3 - a long drag cannot wind the yaw up without bound.
			navigation.Reset(Vector3.Zero, 170.0f, 0.0f, 10.0f);
			navigation.Orbit(180.0f, 0.0f);
			Check(AreClose(navigation.YawDegrees, -10.0f) && MathF.Abs(navigation.YawDegrees) <= 180.0f,
				"an orbit wraps the yaw into (-180, 180] so a long drag cannot wind up");

			// 4 - the pan moves the PIVOT, along the view's own right and up axes,
			//     by an amount that grows with the distance.
			navigation.Reset(new Vector3(0.0f, 5.0f, 0.0f), 40.0f, 15.0f, 8.0f);
			Vector3 pivotBeforePan = navigation.Pivot;
			Vector3 panRight = navigation.Right;
			Vector3 panUp = navigation.Up;
			float panScale = navigation.PanScale;
			navigation.Pan(60.0f, -25.0f);
			Vector3 expectedPivot = pivotBeforePan
				+ (panRight * (-60.0f * panScale))
				+ (panUp * (-25.0f * panScale));
			Check(AreClose(navigation.Pivot, expectedPivot, 0.001f),
				"a pan moves the pivot along the view's right and up axes, scaled by the distance");

			// 5 - and a pan is not a turn.
			Check(
				AreClose(navigation.YawDegrees, 40.0f) &&
				AreClose(navigation.PitchDegrees, 15.0f) &&
				AreClose(navigation.Distance, 8.0f),
				"a pan leaves the yaw, the pitch and the distance alone");

			// 6 - the dolly changes the distance and never leaves its range.
			navigation.Reset(Vector3.Zero, 0.0f, 0.0f, 10.0f);
			navigation.Dolly(1.0f);
			bool didDollyMove = navigation.Distance < 10.0f && navigation.Distance > SceneNavigation.MinimumDistance;
			navigation.Dolly(1000000.0f);
			bool isDollyClampedIn = AreClose(navigation.Distance, SceneNavigation.MinimumDistance);
			navigation.Dolly(-1000000.0f);
			bool isDollyClampedOut = AreClose(navigation.Distance, SceneNavigation.MaximumDistance);
			Check(didDollyMove && isDollyClampedIn && isDollyClampedOut,
				"a dolly changes the distance and clamps it to [0.1, 1000]");

			// 7 - the basis a pan and a pose are built from is a unit basis.
			navigation.Reset(Vector3.Zero, 123.0f, -47.0f, 5.0f);
			Vector3 basisForward = navigation.Forward;
			Vector3 basisRight = navigation.Right;
			Vector3 basisUp = navigation.Up;
			bool isUnitBasis = AreClose(basisForward.Length(), 1.0f, 0.0001f)
				&& AreClose(basisRight.Length(), 1.0f, 0.0001f)
				&& AreClose(basisUp.Length(), 1.0f, 0.0001f);
			bool isPerpendicular = MathF.Abs(Vector3.Dot(basisForward, basisRight)) < 0.0001f
				&& MathF.Abs(Vector3.Dot(basisForward, basisUp)) < 0.0001f
				&& MathF.Abs(Vector3.Dot(basisRight, basisUp)) < 0.0001f;
			Check(isUnitBasis && isPerpendicular,
				"the view's forward, right and up are a unit basis, so a pan has three clean directions");

			// 8 - the camera stands exactly one distance behind the pivot, looking
			//     along forward, which is the pose ApplyTo writes.
			navigation.Reset(new Vector3(-3.0f, 2.0f, 7.0f), 25.0f, -30.0f, 14.0f);
			bool hasPose = navigation.TryComputePose(out Vector3 posePosition, out Vector3 _);
			Check(hasPose && AreClose(posePosition, navigation.Pivot - (navigation.Forward * navigation.Distance), 0.001f),
				"the pose stands the camera at pivot - forward * distance");

			// 9 - the angles the pose writes are the ENGINE's order, proved by
			//     feeding them back through the engine's own rotation formulas:
			//     the object's axes have to come out as this view's basis, which is
			//     what makes the camera actually look at the pivot. The pair at 90
			//     degrees of yaw is the case a plain (pitch, yaw, 0) gets wrong.
			bool doesEngineBasisMatch = true;
			float[] caseYaws = { 0.0f, 35.0f, 90.0f, -135.0f, 179.0f };
			float[] casePitches = { 0.0f, 20.0f, 0.0f, -60.0f, 45.0f };
			for (int caseIndex = 0; caseIndex < caseYaws.Length; ++caseIndex)
			{
				navigation.Reset(Vector3.Zero, caseYaws[caseIndex], casePitches[caseIndex], 3.0f);
				if (!navigation.TryComputePose(out Vector3 _, out Vector3 caseEuler))
				{
					doesEngineBasisMatch = false;
					break;
				}

				EngineBasis(caseEuler, out Vector3 engineRight, out Vector3 engineUp, out Vector3 engineForward);
				doesEngineBasisMatch = doesEngineBasisMatch
					&& AreClose(engineRight, navigation.Right, 0.001f)
					&& AreClose(engineUp, navigation.Up, 0.001f)
					&& AreClose(engineForward, navigation.Forward, 0.001f);
			}
			Check(doesEngineBasisMatch,
				"the pose's Euler angles are the engine's order: the engine's own rotation formulas reproduce the view's basis");

			// 10 - a view with no camera is refused, not thrown.
			navigation.Reset(Vector3.Zero, 0.0f, 0.0f, 5.0f);
			Check(!navigation.ApplyTo(null),
				"applying a view with no camera is refused instead of thrown");

			// 11 - the edit rule: ONE component of ONE channel, everything else kept.
			TransformValues original = new TransformValues(
				new Vector3(1.0f, 2.0f, 3.0f),
				new Vector3(4.0f, 5.0f, 6.0f),
				new Vector3(7.0f, 8.0f, 9.0f));
			RecordingTransformTarget recorder = new RecordingTransformTarget(true, original);
			bool wasApplied = TransformToolbar.TryApplyComponent(recorder, TransformChannel.Position, 1, 42.0f, out string _);
			Check(
				wasApplied &&
				recorder.WriteCount == 1 &&
				recorder.LastWrittenChannel == TransformChannel.Position &&
				AreClose(recorder.LastWrittenValue, new Vector3(1.0f, 42.0f, 3.0f)) &&
				AreClose(recorder.Values.EulerAngles, original.EulerAngles) &&
				AreClose(recorder.Values.LocalScale, original.LocalScale),
				"an edit replaces the one component it was given and leaves the other two alone");

			// 12 - and the two channels that were not edited are not even read.
			recorder = new RecordingTransformTarget(true, original);
			TransformToolbar.TryApplyComponent(recorder, TransformChannel.Rotation, 0, 90.0f, out string _);
			Check(
				recorder.ReadCount == 1 &&
				recorder.WriteCount == 1 &&
				recorder.LastWrittenChannel == TransformChannel.Rotation &&
				AreClose(recorder.Values.Position, original.Position),
				"an edit touches exactly one channel: one read and one write, of the channel being edited");

			// 13 - nothing selected: nothing is written, and there is a reason.
			bool wasRefusedWithNoSelection = !TransformToolbar.TryApplyComponent(
				null, TransformChannel.Position, 0, 1.0f, out string noSelectionReason);
			Check(wasRefusedWithNoSelection && noSelectionReason.Length > 0,
				"an edit with nothing selected changes nothing and says why");

			// 14 - a transform that is gone cannot be edited either.
			RecordingTransformTarget deadTarget = new RecordingTransformTarget(false, original);
			bool wasRefusedOnDeadTarget = !TransformToolbar.TryApplyComponent(
				deadTarget, TransformChannel.Position, 0, 1.0f, out string _);
			Check(wasRefusedOnDeadTarget && deadTarget.ReadCount == 0 && deadTarget.WriteCount == 0,
				"an edit against a transform that is gone reads nothing and writes nothing");

			// WHAT FOLLOWS PRINTS ENGINE ERRORS ON PURPOSE: the checks below hand
			// the toolbar input it must REFUSE, and the engine prints an error where
			// it detects one (that is the rule this whole codebase follows), so a run
			// of these self-tests logs errors that are deliberate and pass.
			Debug.Log("Scene view: the errors logged until the next check summary are DELIBERATE: "
				+ "the self-test is proving that a broken edit is refused.");

			// 15 - an axis that does not exist is refused.
			RecordingTransformTarget badAxisTarget = new RecordingTransformTarget(true, original);
			bool wasRefusedOnBadAxis = !TransformToolbar.TryApplyComponent(
				badAxisTarget, TransformChannel.Position, 5, 1.0f, out string badAxisReason);
			Check(wasRefusedOnBadAxis && badAxisTarget.WriteCount == 0 && badAxisReason.Length > 0,
				"an edit for an axis that does not exist is refused and writes nothing");

			// 16 - a value that is not a number is refused: a NaN in a transform is
			//      a NaN in everything that reads it afterwards.
			RecordingTransformTarget badValueTarget = new RecordingTransformTarget(true, original);
			bool wasRefusedOnBadValue = !TransformToolbar.TryApplyComponent(
				badValueTarget, TransformChannel.Scale, 2, float.NaN, out string badValueReason);
			Check(wasRefusedOnBadValue && badValueTarget.WriteCount == 0 && badValueReason.Length > 0,
				"an edit with a value that is not a number is refused and writes nothing");

			// 17 - the live target is inert until a transform is handed to it.
			TransformTarget liveTarget = new TransformTarget(null);
			liveTarget.Write(TransformChannel.Position, new Vector3(9.0f, 9.0f, 9.0f));
			Check(
				!liveTarget.IsValid &&
				liveTarget.Transform == null &&
				AreClose(liveTarget.Read(TransformChannel.Position), Vector3.Zero),
				"a live target with no transform is invalid, reads zero and writes nothing");

			report.Append("SUMMARY: ").Append(checkCount - failedCheckCount).Append(" of ").Append(checkCount).Append(" check(s) passed\n");
			reportText = report.ToString();
			return failedCheckCount;
		}

		/// <summary>
		/// The engine's own rotation, applied to Euler degrees: the three axes of
		/// Rx(x) * Ry(y) * Rz(z), which is the order the engine composes with
		/// ("Rotation Z, then Y, then X" - VspCore/Classes/Transform.cpp,
		/// BuildLocalMatrix, and the same formulas VspCore/Math/Quaternion.cpp,
		/// ToEulerDegrees, inverts). This is the second opinion the pose is checked
		/// against; the view's own forward is the negated third axis.
		/// </summary>
		private static void EngineBasis(Vector3 eulerDegrees, out Vector3 right, out Vector3 up, out Vector3 forward)
		{
			const float DegreesToRadians = MathF.PI / 180.0f;

			float x = eulerDegrees.X * DegreesToRadians;
			float y = eulerDegrees.Y * DegreesToRadians;
			float z = eulerDegrees.Z * DegreesToRadians;

			float sinX = MathF.Sin(x);
			float cosX = MathF.Cos(x);
			float sinY = MathF.Sin(y);
			float cosY = MathF.Cos(y);
			float sinZ = MathF.Sin(z);
			float cosZ = MathF.Cos(z);

			right = new Vector3(
				cosY * cosZ,
				(cosX * sinZ) + (sinX * sinY * cosZ),
				(sinX * sinZ) - (cosX * sinY * cosZ));
			up = new Vector3(
				-cosY * sinZ,
				(cosX * cosZ) - (sinX * sinY * sinZ),
				(sinX * cosZ) + (cosX * sinY * sinZ));
			forward = new Vector3(-sinY, sinX * cosY, -cosX * cosY);
		}

		private static bool AreClose(float left, float right, float tolerance = 0.0001f) =>
			MathF.Abs(left - right) <= tolerance;

		private static bool AreClose(Vector3 left, Vector3 right, float tolerance = 0.0001f) =>
			Vector3.Distance(left, right) <= tolerance;

		/// <summary>
		/// A target that remembers what it was asked: how many channels were read,
		/// how many were written, which one, and what the values are now. It is the
		/// whole reason the toolbar writes through an interface.
		/// </summary>
		private sealed class RecordingTransformTarget : ITransformTarget
		{
			private TransformValues values;

			public RecordingTransformTarget(bool isValid, TransformValues values)
			{
				IsValid = isValid;
				this.values = values;
			}

			public bool IsValid { get; set; }

			public int ReadCount { get; private set; }

			public int WriteCount { get; private set; }

			public TransformChannel LastWrittenChannel { get; private set; }

			public Vector3 LastWrittenValue { get; private set; }

			public TransformValues Values => values;

			public Vector3 Read(TransformChannel channel)
			{
				++ReadCount;
				return values.Get(channel);
			}

			public void Write(TransformChannel channel, Vector3 value)
			{
				++WriteCount;
				LastWrittenChannel = channel;
				LastWrittenValue = value;
				values = values.With(channel, value);
			}
		}
	}
}
