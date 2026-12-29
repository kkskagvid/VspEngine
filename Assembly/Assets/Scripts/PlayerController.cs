using System;
using System.Numerics;
using Assembly.Rendering;
using Assembly.UI;
using VspEngine;
using VspEngine.Rendering;
using VspEngine.UI;

namespace Assembly
{
	/// <summary>Drives the body and follows the player assigned in the scene.</summary>
	public sealed class PlayerController : ScriptBehaviour
	{
		private readonly DemoProjectConfig project = DemoProjectConfig.Current;
		private Rigidbody? body;
		private ThirdPersonCameraRig? rig;
		private DemoHud? hud;
		private Vector3 spawn;
		private bool reverse;
		private float elapsed;
		private int frames, lateUpdates, physicsSteps;
		private float fixedStep;

		public override void OnLateUpdate() => ++lateUpdates;

		public override void OnPhysicsUpdate(float fixedDeltaTime)
		{
			++physicsSteps;
			fixedStep = fixedDeltaTime;
		}

		public override void OnStart()
		{
			body = Rigidbody.Get(GameObject);
			spawn = Transform.Position;
			reverse = project.SpinsCounterClockwise;
			if (Camera.Main is { OwnerGameObject: { } owner } camera)
			{
				rig = ThirdPersonCameraRig.Attach(owner, camera);
				rig.FollowedObject = GameObject;
				ThirdPersonCameraRig.ApplyProjectParameters(project);
			}
			I18N.FallbackLocale = "en-US";
			I18N.Locale = string.IsNullOrEmpty(I18N.SystemLocale) ? I18N.FallbackLocale : I18N.SystemLocale;
			I18N.LoadDefaultCatalog();
			hud = new DemoHud();
			hud.SpinToggleRequested += Toggle;
			hud.ResetRequested += Reset;
			if (rig != null) hud.CameraResetRequested += rig.ResetView;
			UiSystem.ImmediateCanvas = hud.LiveCanvas;
			hud.LoadLayout();
			RenderPipelineManager.BeforeFrame += UpdateView;
			if (UiSystem.SceneInputFilter == null) Cursor.Mode = CursorMode.Locked;
			Debug.Log($"Player started on {GameObject.Name}, speed {project.MoveSpeed}, spin {project.SpinDegreesPerSecond}, mass {body?.Mass}.");
		}

		private void Toggle() => reverse = !reverse;
		private void Reset()
		{
			Transform.Position = spawn;
			Transform.LocalEulerAngles = Vector3.Zero;
			if (body != null) body.Velocity = Vector3.Zero;
		}

		private void UpdateView(ScriptableRenderContext context)
		{
			if (!GameObject.IsValid || RenderPipelineManager.HasPreviewView) return;
			rig?.SetTarget(Transform.Position);
			rig?.Update(Time.DeltaTime);
			hud?.UpdateFrame(context.BackbufferWidth, context.BackbufferHeight);
			hud?.ReportPlayerState(Transform.Position, reverse);
			if (rig != null) hud?.ReportCameraState(rig.YawDegrees, rig.PitchDegrees);
		}

		public override void OnUpdate()
		{
			if (body is not { IsValid: true }) return;
			body.AngularVelocity = Vector3.UnitY * (reverse ? project.SpinDegreesPerSecond : -project.SpinDegreesPerSecond);
			++frames;
			elapsed += Time.DeltaTime;
			if (elapsed >= project.StateLineIntervalSeconds)
			{
				elapsed = 0;
				Debug.Log(FormattableString.Invariant($"Player lifecycle - frames {frames}, late updates {lateUpdates}, physics steps {physicsSteps} at {fixedStep:F6} s each"));
				if (rig != null)
				{
					var p = Transform.Position;
					var v = body.Velocity;
					var c = rig.CameraPosition;
					var spin = reverse ? "counter-clockwise" : "clockwise";
					Debug.Log(FormattableString.Invariant($"Player simulation at ({p.X:F3}, {p.Y:F3}, {p.Z:F3}) velocity ({v.X:F3}, {v.Y:F3}, {v.Z:F3}) grounded {body.IsGrounded} spins {spin} about Y; camera yaw {rig.YawDegrees:F3} pitch {rig.PitchDegrees:F3} distance {rig.ResolvedDistance:F3} at ({c.X:F3}, {c.Y:F3}, {c.Z:F3})"));
				}
			}

			bool embedded = UiSystem.SceneInputFilter != null;
			if (embedded && UiSystem.SceneInputFilter!(new UiInputState(Input.MousePosition, false, false, false,
				string.Empty, false, false)).MousePosition.X < 0) return;
			UpdateMovement();
			if (Input.GetKeyDown(InputKey(project.InputSpinKey, KeyCode.T))) Toggle();
			if (Input.GetKeyDown(InputKey(project.InputResetKey, KeyCode.R))) Reset();
			if (!embedded)
				Cursor.Mode = Input.GetKey(InputKey(project.InputCursorToggleKey, KeyCode.LeftAlt)) ? CursorMode.Visible : CursorMode.Locked;
			if (rig == null) return;
			if (embedded ? Input.GetMouseButton(1) : Cursor.Mode == CursorMode.Locked) rig.Orbit(Input.MouseDelta);
			rig.Zoom(Input.MouseScroll.Y);
		}

		private static KeyCode InputKey(string name, KeyCode fallback) =>
			Enum.TryParse(name, true, out KeyCode key) ? key : fallback;

		private void UpdateMovement()
		{
			ThirdPersonCameraRig? rig = ThirdPersonCameraRig.Active;
			Vector3 forward = rig?.GetGroundForwardDirection() ?? new Vector3(0.0f, 0.0f, -1.0f);
			Vector3 right = rig?.GetGroundRightDirection() ?? new Vector3(1.0f, 0.0f, 0.0f);

			Vector3 movement = Vector3.Zero;
			if (Input.GetKey(InputKey(project.InputForwardKey, KeyCode.W)))
			{
				movement += forward;
			}
			if (Input.GetKey(InputKey(project.InputBackKey, KeyCode.S)))
			{
				movement -= forward;
			}
			if (Input.GetKey(InputKey(project.InputRightKey, KeyCode.D)))
			{
				movement += right;
			}
			if (Input.GetKey(InputKey(project.InputLeftKey, KeyCode.A)))
			{
				movement -= right;
			}

			if (movement.LengthSquared() <= 0.0f)
			{
				return;
			}

			Vector3 velocity = body!.Velocity;
			Vector3 pushDirection = NativeMath.Normalize(movement);
			body.Velocity = new Vector3(
				pushDirection.X * project.MoveSpeed,
				velocity.Y,
				pushDirection.Z * project.MoveSpeed);
		}

		public override void OnDestroy()
		{
			RenderPipelineManager.BeforeFrame -= UpdateView;
			if (hud != null)
			{
				UiSystem.ImmediateCanvas = null;
				UiSystem.UnloadLayout();
				hud.Dispose();
			}
			ThirdPersonCameraRig.Detach();
			Cursor.Mode = CursorMode.Visible;
			Debug.Log("Player stopped.");
		}
	}
}
