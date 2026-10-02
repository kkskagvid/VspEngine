using System.Globalization;
using System.Numerics;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEngine.Editor
{
	/// <summary>
	/// THE PROJECT VIEW: what this project IS and where its files live.
	///
	/// The engine knows its layout by configuration, not by guessing
	/// (<c>Common/VspPaths</c>, read before anything starts), and every path here
	/// comes from that single source - so the view answers "where would a saved
	/// scene go?" and "where do the layouts come from?" with the same paths the
	/// engine itself uses. The counts below the paths are what the running project
	/// has actually loaded.
	///
	/// A path the configuration does not name comes back EMPTY and is drawn as a
	/// dash, which is an answer: this project does not have that directory.
	/// </summary>
	internal sealed class ProjectPanel : EditorPanel
	{
		/// <summary>How many rows the last draw wrote (what the host reports).</summary>
		public int ItemCount { get; private set; }

		public void Draw(ImmediateUi ui, Font? font, UiRect bounds)
		{
			DrawFrame(ui, bounds, font, "Project");

			UiRect contentBounds = GetContentBounds(bounds);
			float rowTop = contentBounds.Top;
			int itemCount = 0;

			void Item(string itemName, string itemValue)
			{
				if (rowTop + RowHeight > contentBounds.Bottom)
				{
					return;
				}

				DrawFieldRow(ui, new UiRect(contentBounds.Left, rowTop, contentBounds.Width, RowHeight - 2.0f), font, itemName, itemValue);
				rowTop += RowHeight;
				++itemCount;
			}

			Item("Executable", OrDash(Application.ExecutableDirectory));
			Item("UI layouts", OrDash(Application.UiLayoutDirectory));
			Item("Fonts", OrDash(Application.FontDirectory));
			Item("Locales", OrDash(Application.LocaleDirectory));
			Item("Game objects", Application.GameObjectCount.ToString(CultureInfo.InvariantCulture));
			Item("Cameras", Application.CameraCount.ToString(CultureInfo.InvariantCulture));

			ItemCount = itemCount;
		}

		private static string OrDash(string value) => string.IsNullOrEmpty(value) ? "-" : value;
	}
}
