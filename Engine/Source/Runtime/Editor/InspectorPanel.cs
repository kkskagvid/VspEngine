using System.Globalization;
using System.Numerics;
using VspEngine;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor
{
	/// <summary>
	/// THE INSPECTOR VIEW: what the selected object IS.
	///
	/// It is READ-ONLY on purpose. The editor reaches the scene through the
	/// engine's public capture (<see cref="SceneSerializer.CaptureScene"/>), which
	/// records what the object is and where it sits but has no setter, and an
	/// inspector that silently wrote would be a second way to change the scene that
	/// the game cannot see coming. What it does show is the truth about the object,
	/// read through the same managed API the game uses.
	///
	/// Every value comes from the SAME capture the hierarchy view drew this frame,
	/// so the inspector follows the game instead of freezing on what the object
	/// looked like when it was selected.
	/// </summary>
	internal sealed class InspectorPanel : EditorPanel
	{
		/// <summary>How many rows the last draw wrote (what the host reports).</summary>
		public int FieldCount { get; private set; }

		public void Draw(ImmediateUi ui, Font? font, UiRect bounds, SceneRecord scene, uint gameObjectHandle)
		{
			DrawFrame(ui, bounds, font, "Inspector");

			UiRect contentBounds = GetContentBounds(bounds);
			FieldCount = 0;

			if (gameObjectHandle == 0u)
			{
				ui.Label(font, "Nothing is selected.", new Vector2(contentBounds.Left + 6.0f, contentBounds.Top + 3.0f), ui.Theme.TextMutedColor);
				return;
			}

			SceneObjectRecord? selectedObject = FindObject(scene, gameObjectHandle);
			if (selectedObject == null)
			{
				ui.Label(font, "The selected object is gone.", new Vector2(contentBounds.Left + 6.0f, contentBounds.Top + 3.0f), ui.Theme.TextMutedColor);
				return;
			}

			float rowTop = contentBounds.Top;
			int fieldCount = 0;

			void Field(string fieldName, string fieldValue)
			{
				if (rowTop + RowHeight > contentBounds.Bottom)
				{
					return;
				}

				DrawFieldRow(ui, new UiRect(contentBounds.Left, rowTop, contentBounds.Width, RowHeight - 2.0f), font, fieldName, fieldValue);
				rowTop += RowHeight;
				++fieldCount;
			}

			TransformRecord transform = selectedObject.Transform;

			Field("Name", selectedObject.Name);
			Field("Active", selectedObject.ActiveSelf ? "true" : "false");
			Field("Layer", selectedObject.Layer.ToString(CultureInfo.InvariantCulture));
			Field("Handle", selectedObject.GameObjectHandle.ToString(CultureInfo.InvariantCulture));
			Field("Parent", DescribeParent(scene, selectedObject));
			Field("Children", CountChildren(scene, selectedObject.GameObjectHandle).ToString(CultureInfo.InvariantCulture));
			Field("Position", FormatVector(transform.WorldPosition));
			Field("Rotation", FormatVector(transform.WorldEulerAngles));
			Field("Local scale", FormatVector(transform.LocalScale));

			FieldCount = fieldCount;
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
		/// A vector as one line, INVARIANT: a log line an automated run compares
		/// must not change with the machine's decimal separator.
		/// </summary>
		private static string FormatVector(Vector3 value) =>
			value.X.ToString("0.###", CultureInfo.InvariantCulture) + ", "
			+ value.Y.ToString("0.###", CultureInfo.InvariantCulture) + ", "
			+ value.Z.ToString("0.###", CultureInfo.InvariantCulture);
	}
}
