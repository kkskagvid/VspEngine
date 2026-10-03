using System;
using System.Numerics;

using VspEngine;

namespace VspEditor.Viewports
{
	/// <summary>
	/// WHERE THE SCENE VIEW LOOKS FROM, as four numbers and the maths that turns
	/// them into a camera pose.
	///
	/// THE POSE IS AN ORBIT: a PIVOT the view turns around, a YAW and a PITCH
	/// that say from which direction it looks at it, and a DISTANCE that says how
	/// far away it stands. Nothing here is a game object and nothing here calls
	/// the engine: the type is pure arithmetic, so the orbit, the pan and the
	/// dolly can be checked without a window, a GPU or a scene - which is what
	/// Viewports/SceneViewSelfTest.cs does.
	///
	/// THE BASIS IS THE ENGINE'S. The engine's rotation is the Hamilton product
	/// qX * qY * qZ (see VspCore/Classes/Transform.cpp, BuildLocalMatrix: "Rotation
	/// Z, then Y, then X"), so the angles that make a camera look along THIS type's
	/// forward are NOT simply (pitch, yaw, 0) - at a yaw of 90 degrees a plain pitch
	/// would roll the camera instead of tilting it. <see cref="ComputeEulerDegrees"/>
	/// therefore solves the engine's order for the basis, and
	/// <see cref="TryComputePose"/> hands the result to whatever writes it.
	///
	/// WHAT IT NEVER DOES: touch the scene. The only method that writes anything is
	/// <see cref="ApplyTo(Camera)"/>, and the one thing it writes is the transform of
	/// the game object the VIEW'S OWN camera belongs to.
	/// </summary>
	internal sealed class SceneNavigation
	{
		/// <summary>The closest the view may dolly in, in world units.</summary>
		public const float MinimumDistance = 0.1f;

		/// <summary>The farthest the view may dolly out, in world units.</summary>
		public const float MaximumDistance = 1000.0f;

		/// <summary>
		/// How far the pitch may turn, in degrees. A view that reached the poles
		/// would lose its yaw (and therefore its sense of "which way is left"), so
		/// the orbit stops just short of them.
		/// </summary>
		public const float MinimumPitchDegrees = -89.0f;

		/// <inheritdoc cref="MinimumPitchDegrees"/>
		public const float MaximumPitchDegrees = 89.0f;

		/// <summary>How much a pixel of drag turns the view.</summary>
		public const float OrbitDegreesPerPixel = 0.35f;

		/// <summary>
		/// How much a pixel of drag moves the pivot, as a FRACTION OF THE DISTANCE:
		/// a view far from its pivot pans faster, so the picture follows the pointer
		/// at the same apparent speed wherever the camera is.
		/// </summary>
		public const float PanDistancePerPixel = 0.0015f;

		/// <summary>How much one scroll step changes the distance.</summary>
		public const float DollyPerScrollStep = 1.1f;

		private const float DegreesToRadians = MathF.PI / 180.0f;
		private const float RadiansToDegrees = 180.0f / MathF.PI;

		private const float DefaultYawDegrees = -35.0f;
		private const float DefaultPitchDegrees = 20.0f;
		private const float DefaultDistance = 10.0f;

		/// <summary>A fresh view: the default orbit around the scene origin.</summary>
		public SceneNavigation() => Reset();

		/// <summary>Which way the view is turned around the pivot, in degrees.</summary>
		public float YawDegrees { get; private set; }

		/// <summary>How far above or below the pivot the view stands, in degrees.</summary>
		public float PitchDegrees { get; private set; }

		/// <summary>How far the view stands from the pivot, in world units.</summary>
		public float Distance { get; private set; }

		/// <summary>The point the view turns around and looks at.</summary>
		public Vector3 Pivot { get; private set; }

		/// <summary>How many world units one pixel of pan moves the pivot.</summary>
		public float PanScale => Distance * PanDistancePerPixel;

		/// <summary>
		/// The direction the view looks along: the engine's forward for this
		/// heading, which is the local -Z of the camera the pose produces.
		/// </summary>
		public Vector3 Forward
		{
			get
			{
				float yaw = YawDegrees * DegreesToRadians;
				float pitch = PitchDegrees * DegreesToRadians;
				float cosPitch = MathF.Cos(pitch);
				return new Vector3(
					-MathF.Sin(yaw) * cosPitch,
					MathF.Sin(pitch),
					-MathF.Cos(yaw) * cosPitch);
			}
		}

		/// <summary>The view's right axis, in world space (always horizontal).</summary>
		public Vector3 Right
		{
			get
			{
				float yaw = YawDegrees * DegreesToRadians;
				return new Vector3(MathF.Cos(yaw), 0.0f, -MathF.Sin(yaw));
			}
		}

		/// <summary>The view's up axis, in world space.</summary>
		public Vector3 Up
		{
			get
			{
				float yaw = YawDegrees * DegreesToRadians;
				float pitch = PitchDegrees * DegreesToRadians;
				float sinPitch = MathF.Sin(pitch);
				return new Vector3(
					MathF.Sin(yaw) * sinPitch,
					MathF.Cos(pitch),
					MathF.Cos(yaw) * sinPitch);
			}
		}

		/// <summary>Puts the view back on the default orbit around the origin.</summary>
		public void Reset() => Reset(Vector3.Zero, DefaultYawDegrees, DefaultPitchDegrees, DefaultDistance);

		/// <summary>Places the view outright: what a host that knows a pose calls.</summary>
		public void Reset(Vector3 pivot, float yawDegrees, float pitchDegrees, float distance)
		{
			Pivot = IsFinite(pivot) ? pivot : Vector3.Zero;
			YawDegrees = WrapDegrees(yawDegrees);
			PitchDegrees = Math.Clamp(
				float.IsFinite(pitchDegrees) ? pitchDegrees : DefaultPitchDegrees,
				MinimumPitchDegrees,
				MaximumPitchDegrees);
			Distance = Math.Clamp(
				float.IsFinite(distance) ? distance : DefaultDistance,
				MinimumDistance,
				MaximumDistance);
		}

		/// <summary>
		/// Turns the view around its pivot: what a left-drag does. The pivot and the
		/// distance are untouched, which is what makes it an ORBIT rather than a
		/// look-around.
		/// </summary>
		public void Orbit(float deltaYawDegrees, float deltaPitchDegrees)
		{
			if (float.IsFinite(deltaYawDegrees))
			{
				YawDegrees = WrapDegrees(YawDegrees + deltaYawDegrees);
			}

			if (float.IsFinite(deltaPitchDegrees))
			{
				PitchDegrees = Math.Clamp(
					PitchDegrees + deltaPitchDegrees,
					MinimumPitchDegrees,
					MaximumPitchDegrees);
			}
		}

		/// <summary>
		/// Slides the pivot along the view's own right and up axes: what a
		/// middle- or right-drag does. The pointer drags the SCENE, so the pivot
		/// moves against the horizontal drag and with the vertical one - which is
		/// why dragging right sends the camera left.
		/// </summary>
		public void Pan(float deltaRight, float deltaUp)
		{
			if (!float.IsFinite(deltaRight) || !float.IsFinite(deltaUp))
			{
				return;
			}

			float scale = PanScale;
			Pivot += (Right * (-deltaRight * scale)) + (Up * (deltaUp * scale));
		}

		/// <summary>
		/// Moves the view towards or away from the pivot: what the wheel does.
		/// A positive step dollies IN (the distance shrinks), and the distance never
		/// leaves [<see cref="MinimumDistance"/>, <see cref="MaximumDistance"/>].
		/// </summary>
		public void Dolly(float scrollSteps)
		{
			if (!float.IsFinite(scrollSteps) || scrollSteps == 0.0f)
			{
				return;
			}

			float scaled = Distance * MathF.Pow(DollyPerScrollStep, -scrollSteps);
			if (float.IsNaN(scaled))
			{
				// A distance multiplied by an infinity of the wrong sign has no
				// answer; the view keeps where it was rather than becoming a NaN
				// that would poison every later frame.
				return;
			}

			Distance = Math.Clamp(scaled, MinimumDistance, MaximumDistance);
		}

		/// <summary>
		/// The camera pose the view describes: where the camera stands and the
		/// Euler angles (degrees) that make it look at the pivot, in the engine's
		/// rotation order. Returns false when the state is not a finite pose.
		/// </summary>
		public bool TryComputePose(out Vector3 position, out Vector3 eulerDegrees)
		{
			position = Vector3.Zero;
			eulerDegrees = Vector3.Zero;

			if (!float.IsFinite(YawDegrees) || !float.IsFinite(PitchDegrees) ||
				!float.IsFinite(Distance) || !IsFinite(Pivot))
			{
				return false;
			}

			// The camera looks ALONG forward, so it stands one distance behind the
			// pivot on that axis: position + forward * distance == pivot.
			position = Pivot - (Forward * Distance);
			eulerDegrees = ComputeEulerDegrees();
			return IsFinite(position) && IsFinite(eulerDegrees);
		}

		/// <summary>
		/// The Euler angles (degrees) the ENGINE needs to produce this view's basis.
		///
		/// The engine composes a rotation as Rx(x) * Ry(y) * Rz(z) - "Z, then Y,
		/// then X" - so the object's local axes are the columns of that product and
		/// its forward is the negated third one: (-sin y, sin x * cos y,
		/// -cos x * cos y). These are the formulas of
		/// VspCore/Math/Quaternion.cpp, ToEulerDegrees, applied to the basis this
		/// view wants, so writing the result back through Transform.LocalEulerAngles
		/// lands the camera exactly on <see cref="Forward"/>.
		/// </summary>
		public Vector3 ComputeEulerDegrees()
		{
			Vector3 right = Right;
			Vector3 up = Up;
			Vector3 back = -Forward;

			float m00 = right.X;
			float m01 = up.X;
			float m02 = back.X;
			float m10 = right.Y;
			float m11 = up.Y;
			float m12 = back.Y;
			float m22 = back.Z;

			float y = MathF.Asin(Math.Clamp(m02, -1.0f, 1.0f));

			float x;
			float z;
			if (MathF.Abs(m02) < 0.9999f)
			{
				x = MathF.Atan2(-m12, m22);
				z = MathF.Atan2(-m01, m00);
			}
			else
			{
				// Looking straight up or down: the turn has no roll to report, so
				// the whole of it is carried by the pitch.
				x = MathF.Atan2(m02 > 0.0f ? m10 : -m10, m11);
				z = 0.0f;
			}

			return new Vector3(x * RadiansToDegrees, y * RadiansToDegrees, z * RadiansToDegrees);
		}

		/// <summary>
		/// Writes the view onto a camera: its game object is moved to the pose and
		/// turned to look at the pivot. This is the ONLY method of this type that
		/// changes anything, and the only object it changes is the camera's own.
		///
		/// A view with no camera is a normal state - the panel already says so in
		/// its own line - so it is refused WITHOUT an error; a state that cannot be
		/// applied at all (a pose that is not finite, a camera whose object has no
		/// transform) IS an error and is logged.
		/// </summary>
		public bool ApplyTo(Camera? camera)
		{
			if (camera == null || !camera.IsValid)
			{
				return false;
			}

			if (!TryComputePose(out Vector3 position, out Vector3 eulerDegrees))
			{
				Debug.LogError("SceneNavigation: the view is not a finite pose, so the camera was left alone.");
				return false;
			}

			GameObject? owner = camera.OwnerGameObject;
			if (owner == null || !owner.HasValidTransform)
			{
				Debug.LogError("SceneNavigation: the camera has no game object with a transform, so it cannot be moved.");
				return false;
			}

			// POSITION is the world one; ROTATION is written as the LOCAL angles
			// because the engine's world EulerAngles is read-only, which is the only
			// Euler triple the managed API can write. For the scene-root camera an
			// editor view should own, the two spaces are the same.
			Transform transform = owner.Transform;
			transform.Position = position;
			transform.LocalEulerAngles = eulerDegrees;
			return true;
		}

		/// <summary>True when every component of the vector is a real number.</summary>
		private static bool IsFinite(Vector3 value) =>
			float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

		/// <summary>Turns an angle into the (-180, 180] range so a long drag cannot wind up.</summary>
		private static float WrapDegrees(float degrees)
		{
			if (!float.IsFinite(degrees))
			{
				return 0.0f;
			}

			degrees %= 360.0f;
			if (degrees > 180.0f)
			{
				degrees -= 360.0f;
			}
			else if (degrees <= -180.0f)
			{
				degrees += 360.0f;
			}
			return degrees;
		}
	}
}
