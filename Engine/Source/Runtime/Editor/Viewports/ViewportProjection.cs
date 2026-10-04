using System;
using System.Numerics;

using VspEngine.Rendering;
using VspEngine.UI;

namespace VspEditor.Viewports
{
	/// <summary>
	/// WHERE A WORLD POINT LANDS IN A PICTURE, and which way a world axis points on
	/// the screen.
	///
	/// WHY IT IS ITS OWN CLASS. The scene view draws two things OVER the picture that
	/// have to agree with what the camera rendered into it: a selection outline around
	/// the selected object and an axis gizmo. Both are the same two questions - "where
	/// is this world point in the picture?" and "which way is this world direction on
	/// the screen?" - and both are pure arithmetic on the camera's own matrices, with
	/// no device, no draw list and no frame. Keeping them here means a self-test can
	/// check them against a known matrix instead of eyeballing a screenshot.
	///
	/// THE MAPPING IS THE PIPELINE'S OWN: a world point goes through the camera's
	/// view-projection matrix into clip space, is divided by its own w (or REFUSED when
	/// that w is not in front of the camera, which is what a point behind the eye is),
	/// and the resulting normalised device coordinates are mapped onto the rectangle the
	/// camera rendered into - x to the right, y UP in device space and DOWN in pixels,
	/// which is the one flip the two spaces disagree about.
	/// </summary>
	internal static class ViewportProjection
	{
		/// <summary>
		/// Projects a world point into a picture rectangle. False when the point is
		/// behind the camera (or on its plane), where a projection would mirror it onto
		/// the screen and draw an outline around nothing.
		/// </summary>
		public static bool TryProject(Matrix4x4 viewProjection, UiRect picture, Vector3 world, out Vector2 screen)
		{
			screen = Vector2.Zero;

			Vector4 clip = Vector4.Transform(new Vector4(world, 1.0f), viewProjection);
			if (clip.W <= 0.0001f)
			{
				return false;
			}

			float inverseW = 1.0f / clip.W;
			float normalizedX = clip.X * inverseW;
			float normalizedY = clip.Y * inverseW;
			if (float.IsNaN(normalizedX) || float.IsNaN(normalizedY) || float.IsInfinity(normalizedX) || float.IsInfinity(normalizedY))
			{
				return false;
			}

			screen = new Vector2(
				picture.Left + ((normalizedX * 0.5f) + 0.5f) * picture.Width,
				picture.Top + (0.5f - (normalizedY * 0.5f)) * picture.Height);
			return true;
		}

		/// <summary>
		/// The screen direction a world axis points in, as a unit vector with Y DOWN
		/// (the pixel convention): the axis projected onto the view's own right and up
		/// vectors, which is what the gizmo draws.
		/// </summary>
		public static Vector2 AxisScreenDirection(Vector3 worldAxis, Vector3 viewRight, Vector3 viewUp)
		{
			Vector2 direction = new Vector2(
				Vector3.Dot(worldAxis, viewRight),
				-Vector3.Dot(worldAxis, viewUp));
			float length = direction.Length();
			return length > 0.0001f ? direction / length : Vector2.Zero;
		}

		/// <summary>
		/// The world-space bounding box of a box given in LOCAL space, grown around its
		/// eight transformed corners. Transforming the CORNERS rather than the two
		/// extremes is what makes the box right under a rotation: the extreme of a
		/// rotated box is not the transform of the extreme of the unrotated one.
		/// </summary>
		public static bool TryGetWorldBounds(Vector3 localMinimum, Vector3 localMaximum, Matrix4x4 localToWorld, out Vector3 worldMinimum, out Vector3 worldMaximum)
		{
			worldMinimum = Vector3.Zero;
			worldMaximum = Vector3.Zero;

			for (int cornerIndex = 0; cornerIndex < 8; ++cornerIndex)
			{
				Vector3 corner = new Vector3(
					(cornerIndex & 1) == 0 ? localMinimum.X : localMaximum.X,
					(cornerIndex & 2) == 0 ? localMinimum.Y : localMaximum.Y,
					(cornerIndex & 4) == 0 ? localMinimum.Z : localMaximum.Z);
				Vector3 world = Vector3.Transform(corner, localToWorld);
				if (float.IsNaN(world.X) || float.IsNaN(world.Y) || float.IsNaN(world.Z))
				{
					return false;
				}

				if (cornerIndex == 0)
				{
					worldMinimum = world;
					worldMaximum = world;
					continue;
				}

				worldMinimum = Vector3.Min(worldMinimum, world);
				worldMaximum = Vector3.Max(worldMaximum, world);
			}

			return true;
		}
	}
}
