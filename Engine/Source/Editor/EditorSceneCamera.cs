using System;
using System.Numerics;
using VspEngine;
using VspEngine.Rendering;
using VspEngine.UI;

namespace VspEditor;

/// <summary>Editor-only orbit camera. Its pose never enters the serialized scene.</summary>
internal sealed class EditorSceneCamera
{
	private const float PitchLimit = 1.54f; // Keep the view clear of both vertical poles.
	private float m_fDistance;
	private float m_fPitch;
	private float m_fYaw;
	private static readonly float HalfAngleTangent = MathF.Tan(RenderPipelineManager.PreviewFieldOfViewRadians / 2);
	private float m_fOrthographicSize;
	private int m_iDragButton = -1;
	private enum Gesture { Orbit, Pan, Dolly }
	private Gesture drag;
	private float sensitivity, zoom, dolly, flySpeed, fastMultiplier;

	public EditorSceneCamera() => Reset();

	public void Configure()
	{
		float Read(string name) => EngineConfiguration.GetFloat(EngineConfiguration.EditorFileName, "navigation." + name);
		sensitivity = Read("radiansPerPixel");
		zoom = Read("zoomPerStep");
		dolly = Read("dollyPerPixel");
		flySpeed = Read("flySpeed");
		fastMultiplier = Read("fastMultiplier");
	}

	public void CancelDrag() => m_iDragButton = -1;
	public Vector3 Target { get; private set; }
	public bool IsOrthographic { get; private set; }
	public float OrthographicSize => IsOrthographic ? m_fOrthographicSize : 0;
	internal float HalfHeight => IsOrthographic ? m_fOrthographicSize : m_fDistance * HalfAngleTangent;

	private void SetDistance(float distance)
	{
		m_fDistance = Math.Clamp(distance, 0.15f, 4000f);
		m_fOrthographicSize = m_fDistance * HalfAngleTangent;
	}

	// Only an explicit zoom or focus changes framing. Switching lenses never moves the rig.
	public void SetOrthographic(bool enabled)
	{
		if (IsOrthographic == enabled) return;
		CancelDrag();
		IsOrthographic = enabled;
	}

	public Vector3 Eye => Target - Forward * m_fDistance;
	public Vector3 Forward { get; private set; }
	public Vector3 Right { get; private set; }
	public Vector3 Up { get; private set; }

	private void UpdateAxes()
	{
		// Yaw alone defines a horizontal right axis. Never accumulate roll or recover
		// the orientation by subtracting two potentially large world positions.
		var (sinYaw, cosYaw) = MathF.SinCos(m_fYaw);
		var (sinPitch, cosPitch) = MathF.SinCos(m_fPitch);
		Right = new Vector3(cosYaw, 0, -sinYaw);
		Forward = new Vector3(-sinYaw * cosPitch, -sinPitch, -cosYaw * cosPitch);
		Up = Vector3.Cross(Right, Forward);
	}

	public void Reset()
	{
		Target = Vector3.Zero;
		SetDistance(4.2f);
		m_fPitch = 0.4f;
		m_fYaw = 0.65f;
		UpdateAxes();
		IsOrthographic = false;
		m_iDragButton = -1;
	}

	public void Frame(GameObject? pSelection, float aspect = 1)
	{
		if (pSelection is not { IsValid: true, HasValidTransform: true }) return;
		CancelDrag();
		Transform pTransform = pSelection.Transform;
		Target = pTransform.Position;
		Vector3 vScale = Vector3.Abs(pTransform.LossyScale);
		if (MeshRenderer.FindMeshFilter(pSelection)?.Mesh is { IsValid: true } mesh)
		{
			mesh.GetBounds(out var min, out var max);
			Target = Vector3.Transform((min + max) * 0.5f, Matrix4x4.Transpose(pTransform.LocalToWorldMatrix));
			vScale *= max - min;
		}
		SetDistance(1.9f * vScale.Length() / Math.Clamp(aspect, 0.01f, 1f));
	}

	internal (Vector3 Origin, Vector3 Direction) ViewRay(UiRect bounds, Vector2 pixel)
	{
		Vector2 offset = (pixel - bounds.Center) * (2 * HalfHeight / Math.Max(1, bounds.Height));
		Vector3 shift = Right * offset.X - Up * offset.Y;
		return IsOrthographic ? (Eye + shift, Forward) : (Eye, Vector3.Normalize(Forward * m_fDistance + shift));
	}

	/// <summary>Tests mesh bounds in local space and returns the nearest object along the view ray.</summary>
	public uint Pick(SceneRecord scene, UiRect bounds, Vector2 pixel)
	{
		var (origin, direction) = ViewRay(bounds, pixel);
		return Raycast(scene, origin, direction, surface: false).Handle;
	}

	private void BeginOrbit(int button, SceneRecord scene, UiRect bounds, Vector2 pixel)
	{
		Begin(button, Gesture.Orbit);
		var (origin, direction) = ViewRay(bounds, pixel);
		var hit = Raycast(scene, origin, direction, surface: true);
		// In empty space, use the current radius along the cursor ray. A fixed
		// depth plane would increase the radius on every off-center press.
		if (hit.Handle == 0 && pixel == bounds.Center) return;
		if (hit.Handle != 0) m_fDistance = hit.Distance;

		// The clicked ray becomes the center ray. Keep the perspective eye or
		// the parallel ray's origin, and leave the orthographic lens untouched.
		Target = origin + direction * m_fDistance;
		if (IsOrthographic) return;

		float horizontal = MathF.Sqrt(direction.X * direction.X + direction.Z * direction.Z);
		if (horizontal > 0.0001f) m_fYaw = MathF.Atan2(-direction.X, -direction.Z);
		m_fPitch = Math.Clamp(MathF.Atan2(-direction.Y, horizontal), -PitchLimit, PitchLimit);
		UpdateAxes();
	}

	private (uint Handle, float Distance) Raycast(SceneRecord pScene, Vector3 origin, Vector3 vDirection, bool surface)
	{
		// Match VspRhi_SetFrameViewDirection's clip planes along the cursor ray.
		float depth = Vector3.Dot(vDirection, Forward);
		float minimum = surface ? 0.01f / depth : 0;
		float fClosest = surface ? 10000f / depth : float.PositiveInfinity;
		uint uSelection = 0;
		foreach (SceneObjectRecord pRecord in pScene.Objects)
		{
			if (!pRecord.ActiveSelf || !pRecord.Components.Exists(pComponent => pComponent.ComponentType == SceneComponentRecord.MeshRendererType && pComponent.Enabled && pComponent.RendererIsRenderable)) continue;
			GameObject? pObject = GameObject.FromHandle(pRecord.GameObjectHandle);
			if (pObject == null) continue;
			Mesh? pMesh = surface ? pObject.Renderer?.Mesh : MeshRenderer.FindMeshFilter(pObject)?.Mesh;
			if (pMesh == null || !pMesh.IsValid) continue;
			pMesh.GetBounds(out Vector3 vMin, out Vector3 vMax);
			if (!Matrix4x4.Invert(Matrix4x4.Transpose(pRecord.Transform.LocalToWorld), out Matrix4x4 mInverse)) continue;
			Vector3 vLocalEye = Vector3.Transform(origin, mInverse);
			// Keep the ray parameter in world units, including under nonuniform scale.
			Vector3 vLocalRay = Vector3.TransformNormal(vDirection, mInverse);
			float fDistance = IntersectBounds(vLocalEye, vLocalRay, vMin, vMax);
			if (fDistance >= fClosest) continue;
			if (surface)
			{
				fDistance = IntersectTriangles(vLocalEye, vLocalRay, pMesh.Vertices, pMesh.Triangles, minimum, fClosest);
				if (fDistance >= fClosest) continue;
			}
			fClosest = fDistance;
			uSelection = pRecord.GameObjectHandle;
		}
		return (uSelection, fClosest);
	}

	// Two-sided Moller-Trumbore intersection. Allow roundoff on shared edges.
	internal static float IntersectTriangles(Vector3 origin, Vector3 direction, Vector3[] vertices, uint[] indices,
		float minimum, float closest)
	{
		const float edgeTolerance = 1e-6f;
		for (int i = 0; i < indices.Length; i += 3)
		{
			Vector3 a = vertices[indices[i]];
			Vector3 ab = vertices[indices[i + 1]] - a;
			Vector3 ac = vertices[indices[i + 2]] - a;
			Vector3 p = Vector3.Cross(direction, ac);
			float determinant = Vector3.Dot(ab, p);
			if (determinant == 0) continue;
			Vector3 offset = origin - a;
			float u = Vector3.Dot(offset, p) / determinant;
			if (u < -edgeTolerance || u > 1 + edgeTolerance) continue;
			Vector3 q = Vector3.Cross(offset, ab);
			float v = Vector3.Dot(direction, q) / determinant;
			if (v < -edgeTolerance || u + v > 1 + edgeTolerance) continue;
			float distance = Vector3.Dot(ac, q) / determinant;
			if (distance >= minimum && distance < closest) closest = distance;
		}
		return closest;
	}

	internal static float IntersectBounds(Vector3 vOrigin, Vector3 vDirection, Vector3 vMinimum, Vector3 vMaximum)
	{
		float fNear = 0;
		float fFar = float.PositiveInfinity;
		for (int iAxis = 0; iAxis < 3; ++iAxis)
		{
			if (Math.Abs(vDirection[iAxis]) < 0.0000001f)
			{
				if (vOrigin[iAxis] < vMinimum[iAxis] || vOrigin[iAxis] > vMaximum[iAxis]) return float.PositiveInfinity;
				continue;
			}
			float fA = (vMinimum[iAxis] - vOrigin[iAxis]) / vDirection[iAxis];
			float fB = (vMaximum[iAxis] - vOrigin[iAxis]) / vDirection[iAxis];
			fNear = Math.Max(fNear, Math.Min(fA, fB));
			fFar = Math.Min(fFar, Math.Max(fA, fB));
			if (fNear > fFar) return float.PositiveInfinity;
		}
		return fNear;
	}

	public bool Update(UiRect bounds, UiInputState input, SceneRecord scene)
	{
		bool over = bounds.Contains(input.MousePosition);
		bool alt = Input.GetModifier(InputModifier.Alt);
		bool startingDrag = m_iDragButton < 0;
		if (over)
		{
			if (alt && input.WasMouseButtonPressed) BeginOrbit(0, scene, bounds, input.MousePosition);
			else if (alt && input.WasRightMouseButtonPressed) Begin(1, Gesture.Dolly);
			else if (input.WasRightMouseButtonPressed) BeginOrbit(1, scene, bounds, input.MousePosition);
			else if (Input.GetMouseButtonDown(2)) Begin(2, Gesture.Pan);
			if (input.ScrollDelta.Y != 0) Zoom(MathF.Pow(zoom, input.ScrollDelta.Y));
		}
		if (m_iDragButton < 0) return over && input.WasMouseButtonPressed && !alt;
		if (!Input.GetMouseButton(m_iDragButton)) { CancelDrag(); return false; }

		// Movement accumulated before the press belongs to the pointer, not the camera.
		Vector2 delta = startingDrag ? Vector2.Zero : Input.MouseDelta;
		if (drag == Gesture.Dolly) Dolly(delta);
		if (drag == Gesture.Orbit) Rotate(delta);
		if (drag == Gesture.Pan) Pan(delta, bounds.Height);
		if (drag == Gesture.Orbit && m_iDragButton == 1 && !IsOrthographic)
		{
			static float Key(KeyCode code) => Input.GetKey(code) ? 1 : 0;
			Vector3 movement = Forward * (Key(KeyCode.W) - Key(KeyCode.S))
				+ Right * (Key(KeyCode.D) - Key(KeyCode.A)) + Vector3.UnitY * (Key(KeyCode.E) - Key(KeyCode.Q));
			float speed = Input.GetModifier(InputModifier.Shift) ? flySpeed * fastMultiplier : flySpeed;
			if (movement != Vector3.Zero) Target += Vector3.Normalize(movement) * speed * Time.UnscaledDeltaTime;
		}
		return false;
	}

	internal void Rotate(Vector2 delta)
	{
		if (delta == Vector2.Zero) return;
		m_fYaw = MathF.IEEERemainder(m_fYaw - delta.X * sensitivity, MathF.Tau);
		m_fPitch = Math.Clamp(m_fPitch + delta.Y * sensitivity, -PitchLimit, PitchLimit);
		UpdateAxes();
	}

	internal void Pan(Vector2 delta, float viewportHeight)
	{
		float scale = 2 * HalfHeight / Math.Max(1, viewportHeight);
		Target += (Up * delta.Y - Right * delta.X) * scale;
	}

	internal void Dolly(Vector2 delta) => Zoom(MathF.Exp((delta.Y - delta.X) * dolly));

	private void Begin(int button, Gesture gesture)
	{
		m_iDragButton = button;
		drag = gesture;
	}

	private void Zoom(float factor)
	{
		if (factor == 1) return;
		if (IsOrthographic)
			m_fOrthographicSize = Math.Clamp(HalfHeight * factor, 0.15f * HalfAngleTangent, 4000f * HalfAngleTangent);
		else SetDistance(m_fDistance * factor);
	}
}
