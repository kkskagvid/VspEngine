using System.Globalization;
using System.Numerics;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEngine.Editor
{
	/// <summary>
	/// THE INSPECTOR VIEW: what the selected object IS.
	///
	/// It is READ-ONLY on purpose. The engine exposes no setter for a name, a layer
	/// or a transform that an editor can call without knowing what the game is
	/// doing with them, and an inspector that silently wrote would be a second way
	/// to change the scene that the game cannot see coming. What it does show is
	/// the truth about the object, read through the same managed API the game uses.
	///
	/// Every value is read THIS frame, so the view follows the game instead of
	/// freezing on what the object looked like when it was selected.
	/// </summary>
	internal sealed class InspectorPanel : EditorPanel
	{
		/// <summary>How many rows the last draw wrote (what the host reports).</summary>
		public int FieldCount { get; private set; }

		public void Draw(ImmediateUi ui, Font? font, UiRect bounds, uint gameObjectHandle)
		{
			DrawFrame(ui, bounds, font, "Inspector");

			UiRect contentBounds = GetContentBounds(bounds);
			FieldCount = 0;

			if (gameObjectHandle == 0u)
			{
				ui.Label(font, "Nothing is selected.", new Vector2(contentBounds.Left + 6.0f, contentBounds.Top + 3.0f), ui.Theme.TextMutedColor);
				return;
			}

			GameObject gameObject = new GameObject(gameObjectHandle);
			if (!gameObject.IsValid)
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

			Field("Name", gameObject.Name);
			Field("Active", gameObject.ActiveSelf ? "true" : "false");
			Field("Layer", gameObject.Layer.ToString(CultureInfo.InvariantCulture));

			if (gameObject.HasValidTransform)
			{
				Transform transform = gameObject.Transform;
				Field("Position", FormatVector(transform.Position));
				Field("Rotation", FormatVector(transform.EulerAngles));
				Field("Scale", FormatVector(transform.LocalScale));
				Field("Children", transform.ChildCount.ToString(CultureInfo.InvariantCulture));
			}

			FieldCount = fieldCount;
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
