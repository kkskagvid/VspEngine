using System;
using System.Numerics;
using VspEngine;
using VspEngine.UI;

namespace VspEditor;

/// <summary>Editor-only orbit camera. Its pose never enters the serialized scene.</summary>
internal sealed class EditorSceneCamera
{
	private float m_fDistance = 4.2f;
	private float m_fPitch = 0.4f;
	private float m_fYaw = 0.65f;
	private int m_iDragButton = -1;
	public Vector3 Target { get; private set; }
	public Vector3 Eye => Target + m_fDistance * new Vector3(
		MathF.Sin(m_fYaw) * MathF.Cos(m_fPitch), MathF.Sin(m_fPitch), MathF.Cos(m_fYaw) * MathF.Cos(m_fPitch));

	public void Reset()
	{
		Target = Vector3.Zero;
		m_fDistance = 4.2f;
		m_fPitch = 0.4f;
		m_fYaw = 0.65f;
		m_iDragButton = -1;
	}

	public void Frame(GameObject? pSelection)
	{
		if (pSelection is not { IsValid: true, HasValidTransform: true }) { Reset(); return; }
		Transform pTransform = pSelection.Transform;
		Target = pTransform.Position;
		Vector3 vScale = Vector3.Abs(pTransform.LossyScale);
		m_fDistance = Math.Clamp(3.5f * Math.Max(vScale.X, Math.Max(vScale.Y, vScale.Z)), 0.15f, 4000f);
	}

	internal Vector3 RayDirection(UiRect pBounds, Vector2 vPixel)
	{
		Vector3 vForward = Vector3.Normalize(Target - Eye);
		Vector3 vRight = Vector3.Normalize(Vector3.Cross(vForward, Vector3.UnitY));
		Vector3 vUp = Vector3.Cross(vRight, vForward);
		Vector2 vOffset = (vPixel - pBounds.Center) * (0.9326153f / Math.Max(1, pBounds.Height));
		return Vector3.Normalize(vForward + vRight * vOffset.X - vUp * vOffset.Y);
	}

	/// <summary>Tests mesh bounds in local space and returns the nearest object along the view ray.</summary>
	public uint Pick(SceneRecord pScene, UiRect pBounds, Vector2 vPixel)
	{
		Vector3 vDirection = RayDirection(pBounds, vPixel);
		float fClosest = float.PositiveInfinity;
		uint uSelection = 0;
		foreach (SceneObjectRecord pRecord in pScene.Objects)
		{
			if (!pRecord.ActiveSelf || !pRecord.Components.Exists(pComponent => pComponent.ComponentType == SceneComponentRecord.MeshRendererType && pComponent.Enabled && pComponent.RendererIsRenderable)) continue;
			GameObject? pObject = GameObject.FromHandle(pRecord.GameObjectHandle);
			if (pObject == null) continue;
			Mesh? pMesh = MeshRenderer.FindMeshFilter(pObject)?.Mesh;
			if (pMesh == null || !pMesh.IsValid) continue;
			pMesh.GetBounds(out Vector3 vMin, out Vector3 vMax);
			if (!Matrix4x4.Invert(Matrix4x4.Transpose(pRecord.Transform.LocalToWorld), out Matrix4x4 mInverse)) continue;
			Vector3 vLocalEye = Vector3.Transform(Eye, mInverse);
			Vector3 vLocalRay = Vector3.TransformNormal(vDirection, mInverse);
			float fDistance = IntersectBounds(vLocalEye, vLocalRay, vMin, vMax);
			if (fDistance >= fClosest) continue;
			fClosest = fDistance;
			uSelection = pRecord.GameObjectHandle;
		}
		return uSelection;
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

	public void Update(UiRect pBounds, UiInputState pInput)
	{
		if (pBounds.Contains(pInput.MousePosition))
		{
			if (Input.GetMouseButtonDown(1)) m_iDragButton = 1;
			if (Input.GetMouseButtonDown(2)) m_iDragButton = 2;
			m_fDistance = Math.Clamp(m_fDistance * MathF.Pow(0.86f, pInput.ScrollDelta.Y), 0.15f, 4000f);
		}
		if (m_iDragButton < 0) return;
		if (!Input.GetMouseButton(m_iDragButton)) { m_iDragButton = -1; return; }
		Vector2 vDelta = Input.MouseDelta;
		if (m_iDragButton == 1)
		{
			m_fYaw -= vDelta.X * 0.008f;
			m_fPitch = Math.Clamp(m_fPitch + vDelta.Y * 0.008f, -1.54f, 1.54f);
		}
		else
		{
			Vector3 vForward = Vector3.Normalize(Target - Eye);
			Vector3 vRight = Vector3.Normalize(Vector3.Cross(vForward, Vector3.UnitY));
			Vector3 vUp = Vector3.Cross(vRight, vForward);
			Target += (vUp * vDelta.Y - vRight * vDelta.X) * (m_fDistance * 0.9326f / Math.Max(1, pBounds.Height));
		}
	}
}
