using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using VspEngine;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor
{
	/// <summary>
	/// THE INSPECTOR VIEW: what the selected object IS, as the components it is made of.
	///
	/// It is READ-ONLY on purpose. The editor reaches the scene through the
	/// engine's public capture (<see cref="SceneSerializer.CaptureScene"/>), which
	/// records what the object is and where it sits but has no setter, and an
	/// inspector that silently wrote would be a second way to change the scene that
	/// the game cannot see coming. What it does show is the truth about the object,
	/// read through the same managed API the game uses.
	///
	/// WHAT IS DRAWN IS WHAT THE RECORD CARRIES. A component the capture did not
	/// record is not invented: an object with a camera shows its field of view and its
	/// clipping planes because those are in the record, and no Clear Flags row appears
	/// because nothing recorded one. A field a person can read and no one can set is
	/// useful; a field that shows a plausible constant is a lie.
	///
	/// Every value comes from the SAME capture the hierarchy view drew this frame,
	/// so the inspector follows the game instead of freezing on what the object
	/// looked like when it was selected.
	/// </summary>
	internal sealed class InspectorPanel : EditorPanel
	{
		private const int ComponentHeadIdBase = 4100;

		private readonly HashSet<string> collapsedComponents = new HashSet<string>(StringComparer.Ordinal);

		/// <summary>How many rows the last draw wrote (what the host reports).</summary>
		public int FieldCount { get; private set; }

		public void Draw(ImmediateUi ui, Font? font, UiRect bounds, SceneRecord scene, uint gameObjectHandle)
		{
			DrawFrame(ui, bounds, font, "Inspector");

			UiRect contentBounds = GetContentBounds(bounds);
			FieldCount = 0;

			if (gameObjectHandle == 0u)
			{
				EditorDraw.LabelRow(ui, font, new UiRect(contentBounds.Left + 4.0f, contentBounds.Top, contentBounds.Width - 8.0f, RowHeight),
					"Nothing is selected.", EditorPalette.TextDim);
				return;
			}

			SceneObjectRecord? selectedObject = FindObject(scene, gameObjectHandle);
			if (selectedObject == null)
			{
				EditorDraw.LabelRow(ui, font, new UiRect(contentBounds.Left + 4.0f, contentBounds.Top, contentBounds.Width - 8.0f, RowHeight),
					"The selected object is gone.", EditorPalette.TextDim);
				return;
			}

			float rowTop = contentBounds.Top;
			int fieldCount = 0;

			// A row that fits; one that does not is not drawn, and the count says so.
			bool HasRoom() => rowTop + RowHeight <= contentBounds.Bottom;

			void Property(string name, string value)
			{
				if (!HasRoom())
				{
					return;
				}
				EditorDraw.PropertyRow(ui, font, new UiRect(contentBounds.Left + 4.0f, rowTop, contentBounds.Width - 8.0f, RowHeight), name, value);
				rowTop += RowHeight;
				++fieldCount;
			}

			DrawObjectHeader(ui, font, contentBounds, selectedObject);
			rowTop += RowHeight + 2.0f;
			++fieldCount;

			// THE OBJECT ITSELF: what it is and where it sits in the scene.
			if (BeginComponent(ui, font, contentBounds, ComponentHeadIdBase, "Game Object", EditorPalette.TextFaint, ref rowTop, ref fieldCount))
			{
				Property("Active", selectedObject.ActiveSelf ? "true" : "false");
				Property("Layer", selectedObject.Layer.ToString(CultureInfo.InvariantCulture));
				Property("Handle", selectedObject.GameObjectHandle.ToString(CultureInfo.InvariantCulture));
				Property("Parent", DescribeParent(scene, selectedObject));
				Property("Children", CountChildren(scene, selectedObject.GameObjectHandle).ToString(CultureInfo.InvariantCulture));
			}

			TransformRecord transform = selectedObject.Transform;
			if (BeginComponent(ui, font, contentBounds, ComponentHeadIdBase + 1, "Transform", EditorPalette.AssetMaterial, ref rowTop, ref fieldCount))
			{
				Vector("Position", transform.WorldPosition);
				Vector("Rotation", transform.WorldEulerAngles);
				Vector("Scale", transform.LocalScale);
			}

			if (TryFindComponent(selectedObject, SceneComponentRecord.CameraType, out SceneComponentRecord? cameraRecord) &&
				BeginComponent(ui, font, contentBounds, ComponentHeadIdBase + 2, "Camera", EditorPalette.AssetScene, ref rowTop, ref fieldCount))
			{
				Property("Field of View", FormatNumber(cameraRecord!.CameraFieldOfView));
				Property("Near Clip", FormatNumber(cameraRecord.CameraNearClipPlane));
				Property("Far Clip", FormatNumber(cameraRecord.CameraFarClipPlane));
			}

			if (TryFindComponent(selectedObject, SceneComponentRecord.MeshFilterType, out SceneComponentRecord? meshRecord) &&
				BeginComponent(ui, font, contentBounds, ComponentHeadIdBase + 3, "Mesh Filter", EditorPalette.AssetTexture, ref rowTop, ref fieldCount))
			{
				Property("Mesh", meshRecord!.MeshName.Length > 0 ? meshRecord.MeshName : "(none)");
				Property("Vertices", meshRecord.MeshVertices.Length.ToString(CultureInfo.InvariantCulture));
				Property("Normals", meshRecord.MeshNormals.Length.ToString(CultureInfo.InvariantCulture));
				Property("UV", meshRecord.MeshUv.Length.ToString(CultureInfo.InvariantCulture));
				Property("Triangles", (meshRecord.MeshTriangles.Length / 3).ToString(CultureInfo.InvariantCulture));
			}

			if (TryFindComponent(selectedObject, SceneComponentRecord.MeshRendererType, out SceneComponentRecord? _) &&
				BeginComponent(ui, font, contentBounds, ComponentHeadIdBase + 4, "Mesh Renderer", EditorPalette.AssetTexture, ref rowTop, ref fieldCount))
			{
				Property("Draws", "through the mesh filter beside it");
			}

			FieldCount = fieldCount;

			void Vector(string name, Vector3 value)
			{
				if (!HasRoom())
				{
					return;
				}
				EditorDraw.VectorField(ui, font, new UiRect(contentBounds.Left + 4.0f, rowTop, contentBounds.Width - 8.0f, RowHeight), name, value);
				rowTop += RowHeight;
				++fieldCount;
			}
		}

		/// <summary>
		/// The head of the selected object: a box that says whether it is active, its
		/// name, and the mark the design puts beside it. The box is drawn rather than
		/// typed, so it reads the same in any font.
		/// </summary>
		private static void DrawObjectHeader(ImmediateUi ui, Font? font, UiRect contentBounds, SceneObjectRecord selectedObject)
		{
			UiRect headerBounds = new UiRect(contentBounds.Left + 4.0f, contentBounds.Top, contentBounds.Width - 8.0f, RowHeight);
			ui.Rectangle(headerBounds, EditorPalette.ComponentBackground);

			UiRect checkBounds = new UiRect(headerBounds.Left + 6.0f, headerBounds.Top + 4.0f, 12.0f, 12.0f);
			ui.Rectangle(checkBounds, EditorPalette.InputBackground);
			ui.Border(checkBounds, EditorPalette.BorderSoft, ui.Theme.LineThickness);
			if (selectedObject.ActiveSelf)
			{
				ui.Rectangle(checkBounds.Deflate(3.0f), EditorPalette.TextBright);
			}

			EditorDraw.Text(
				ui,
				font,
				new UiRect(headerBounds.Left + 26.0f, headerBounds.Top, MathF.Max(0.0f, headerBounds.Width - 110.0f), headerBounds.Height),
				selectedObject.Name,
				EditorPalette.TextBright);

			float tailWidth = MathF.Min(84.0f, headerBounds.Width * 0.35f);
			EditorDraw.Text(
				ui,
				font,
				new UiRect(headerBounds.Right - tailWidth - 6.0f, headerBounds.Top, tailWidth, headerBounds.Height),
				"Static",
				EditorPalette.TextFaint);
		}

		/// <summary>
		/// Draws a component's head and reports whether its rows should be drawn: a
		/// collapsed component keeps its head and hides everything under it, which is the
		/// one piece of state this view owns.
		/// </summary>
		private bool BeginComponent(
			ImmediateUi ui,
			Font? font,
			UiRect contentBounds,
			int headId,
			string title,
			VspEngine.Rendering.Color iconColor,
			ref float rowTop,
			ref int fieldCount)
		{
			if (rowTop + RowHeight > contentBounds.Bottom)
			{
				return false;
			}

			bool isExpanded = !collapsedComponents.Contains(title);
			UiRect headBounds = new UiRect(contentBounds.Left + 4.0f, rowTop, contentBounds.Width - 8.0f, RowHeight);
			if (EditorDraw.ComponentHead(ui, font, headBounds, headId, title, isExpanded, iconColor))
			{
				if (!collapsedComponents.Remove(title))
				{
					collapsedComponents.Add(title);
				}
			}

			rowTop += RowHeight + 2.0f;
			++fieldCount;
			return isExpanded;
		}

		private static bool TryFindComponent(SceneObjectRecord objectRecord, string componentType, out SceneComponentRecord? componentRecord)
		{
			foreach (SceneComponentRecord component in objectRecord.Components)
			{
				if (string.Equals(component.ComponentType, componentType, StringComparison.Ordinal))
				{
					componentRecord = component;
					return true;
				}
			}

			componentRecord = null;
			return false;
		}

		private static SceneObjectRecord? FindObject(SceneRecord? scene, uint handle)
		{
			if (scene == null)
			{
				return null;
			}

			foreach (SceneObjectRecord objectRecord in scene.Objects)
			{
				if (objectRecord.GameObjectHandle == handle)
				{
					return objectRecord;
				}
			}
			return null;
		}

		private static string DescribeParent(SceneRecord? scene, SceneObjectRecord objectRecord)
		{
			if (objectRecord.ParentGameObjectHandle == 0u)
			{
				return "(scene root)";
			}

			SceneObjectRecord? parent = FindObject(scene, objectRecord.ParentGameObjectHandle);
			return parent != null ? parent.Name : "(missing)";
		}

		private static int CountChildren(SceneRecord? scene, uint parentHandle)
		{
			if (scene == null || parentHandle == 0u)
			{
				return 0;
			}

			int childCount = 0;
			foreach (SceneObjectRecord objectRecord in scene.Objects)
			{
				if (objectRecord.ParentGameObjectHandle == parentHandle && objectRecord.GameObjectHandle != parentHandle)
				{
					++childCount;
				}
			}
			return childCount;
		}

		/// <summary>
		/// A single number, INVARIANT: a log line an automated run compares must not
		/// change with the machine's decimal separator.
		/// </summary>
		private static string FormatNumber(float value) =>
			value.ToString("0.###", CultureInfo.InvariantCulture);
	}
}
