using System;
using System.Numerics;

using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor
{
	/// <summary>
	/// THE MARKS THE EDITOR DRAWS: one shape per idea, chosen by name.
	///
	/// WHY MARKS ARE DRAWN RATHER THAN TYPED. A glyph the interface font does not
	/// carry draws nothing at all - a hierarchy whose camera rows lost their camera
	/// mark, or a toolbar whose play button became an empty square - so every mark the
	/// editor depends on is built out of the same quads everything else is. The design
	/// (EditorUI.html) draws its marks as SVG; these are their pixel-space equivalents.
	/// </summary>
	public enum EditorIcon
	{
		/// <summary>No mark at all: a caller that has nothing to say draws nothing.</summary>
		None,

		// Hierarchy / inspector / asset kinds
		Camera,
		Light,
		Mesh,
		Script,
		Canvas,
		Ui,
		Empty,
		Folder,
		Prefab,
		Material,
		Texture,
		Audio,
		Shader,
		Unknown,

		// Toolbar
		Hand,
		Move,
		Rotate,
		Scale,
		Rect,
		Transform,
		Pivot,
		Space,
		Grid,
		Layers,
		Layout,
		Refresh,
		Window,

		// Panel tabs
		List,
		Properties,

		// The menu bar's right end: what the run is connected to.
		Services,
		Cloud,
		Account,

		// View chrome and play controls
		Play,
		Pause,
		Step,
		Stop,
		Search,
		More,
		Close,
	}

	/// <summary>
	/// THE EDITOR'S DRAWING VOCABULARY: the shapes every part of the editor is built
	/// out of - a tab bar, a list row, an icon, a value field, a component head.
	///
	/// WHY IT IS SHARED AND STATIC. The chrome (the menu bar, the toolbar, the status
	/// bar) and the views (the panels) are different classes with different jobs, but
	/// they are ONE interface: a row of the hierarchy and a row of the asset grid have
	/// to be the same row. Keeping the shapes here is what makes that true, and it is
	/// why a panel does not carry its own copy of "twenty pixels, one indent".
	///
	/// INTERACTION COMES FROM THE IMMEDIATE LAYER, the look from here. Every helper
	/// that reacts submits an id through <see cref="ImmediateUi.ButtonControl"/> and
	/// then draws the editor's own surface over the one the control drew, so the
	/// click rules - press inside, release inside - stay the layer's and only the
	/// pixels are the editor's.
	/// </summary>
	internal static class EditorDraw
	{
		// =================================================================
		// Text
		// =================================================================

		/// <summary>One line of text, vertically centred in its rectangle.</summary>
		public static void Text(ImmediateUi ui, Font? font, UiRect bounds, string text, Color color)
		{
			if (bounds.Width <= 0.0f || string.IsNullOrEmpty(text))
			{
				return;
			}

			float lineHeight = font != null && font.IsValid ? font.LineHeight : bounds.Height;
			float top = bounds.Top + MathF.Max(0.0f, (bounds.Height - lineHeight) * 0.5f);
			ui.Label(font, text, new Vector2(bounds.Left, top), color);
		}

		/// <summary>
		/// A run of text cut to fit a width, ending in an ellipsis. A tile is seventy pixels
		/// wide and a file name can be anything, so the name is what gives way - never the
		/// tile, which would spill its neighbour.
		/// </summary>
		public static string FitText(Font? font, string text, float maximumWidth)
		{
			if (string.IsNullOrEmpty(text) || maximumWidth <= 0.0f)
			{
				return string.Empty;
			}

			if (MeasureText(font, text) <= maximumWidth)
			{
				return text;
			}

			int length = text.Length;
			while (length > 1 && MeasureText(font, text.Substring(0, length)) > maximumWidth)
			{
				--length;
			}
			return text.Substring(0, Math.Max(1, length - 3)) + "...";
		}

		/// <summary>The width a run of text takes, or a fixed guess while there is no font.</summary>
		public static float MeasureText(Font? font, string text) => ImmediateUi.MeasureTextWidth(font, text);

		// =================================================================
		// Marks
		// =================================================================

		/// <summary>
		/// ONE MARK, centred in the rectangle it is given: the kind of an object, the
		/// kind of an asset, or a tool. The mark is drawn at the largest square that
		/// fits, so a caller passes the room it has and not a size.
		/// </summary>
		public static void Icon(ImmediateUi ui, EditorIcon icon, UiRect bounds, Color color)
		{
			if (icon == EditorIcon.None || bounds.Width <= 1.0f || bounds.Height <= 1.0f)
			{
				return;
			}

			float size = MathF.Min(bounds.Width, bounds.Height);
			float left = bounds.Left + ((bounds.Width - size) * 0.5f);
			float top = bounds.Top + ((bounds.Height - size) * 0.5f);
			DrawIcon(ui, icon, left, top, size, color);
		}

		/// <summary>The design's plain filled square: the mark a row that has no kind draws.</summary>
		public static void SquareIcon(ImmediateUi ui, float left, float top, float size, Color color) =>
			Fill(ui, left, top, size, size, color);

		/// <summary>A filled rectangle in ABSOLUTE pixels, with no state behind it.</summary>
		private static void Fill(ImmediateUi ui, float left, float top, float width, float height, Color color)
		{
			if (width > 0.0f && height > 0.0f)
			{
				ui.Rectangle(new UiRect(left, top, width, height), color);
			}
		}

		/// <summary>
		/// The marks themselves, in a square whose top-left corner is (left, top) and
		/// whose side is <paramref name="s" />. Every mark is expressed as a fraction of
		/// that square, so one routine draws a 13-pixel hierarchy icon and a 34-pixel
		/// tile thumbnail with no second implementation.
		/// </summary>
		private static void DrawIcon(ImmediateUi ui, EditorIcon icon, float left, float top, float s, Color color)
		{
			float X(float fraction) => left + (s * fraction);
			float Y(float fraction) => top + (s * fraction);
			float S(float fraction) => s * fraction;
			void Box(float x, float y, float w, float h) => Fill(ui, X(x), Y(y), S(w), S(h), color);
			void Outline(float x, float y, float w, float h, float thickness)
			{
				float t = MathF.Max(1.0f, S(thickness));
				Fill(ui, X(x), Y(y), S(w), t, color);
				Fill(ui, X(x), Y(y + h) - t, S(w), t, color);
				Fill(ui, X(x), Y(y), t, S(h), color);
				Fill(ui, X(x + w) - t, Y(y), t, S(h), color);
			}

			switch (icon)
			{
				case EditorIcon.Camera:
					// A body with a lens on its right and a small viewfinder on top.
					Box(0.06f, 0.32f, 0.56f, 0.42f);
					Box(0.66f, 0.40f, 0.28f, 0.26f);
					Box(0.22f, 0.20f, 0.20f, 0.12f);
					break;

				case EditorIcon.Light:
					// A core with four rays - the mark every editor uses for a light.
					Box(0.34f, 0.34f, 0.32f, 0.32f);
					Box(0.44f, 0.04f, 0.12f, 0.16f);
					Box(0.44f, 0.80f, 0.12f, 0.16f);
					Box(0.04f, 0.44f, 0.16f, 0.12f);
					Box(0.80f, 0.44f, 0.16f, 0.12f);
					break;

				case EditorIcon.Mesh:
					// A cube seen from a corner: the outline plus the near vertical edge.
					Outline(0.12f, 0.18f, 0.76f, 0.64f, 0.09f);
					Box(0.47f, 0.18f, 0.08f, 0.64f);
					break;

				case EditorIcon.Script:
					// A page with a folded corner and two lines of text.
					Outline(0.18f, 0.06f, 0.64f, 0.88f, 0.09f);
					Box(0.58f, 0.06f, 0.24f, 0.24f);
					Box(0.30f, 0.46f, 0.40f, 0.09f);
					Box(0.30f, 0.64f, 0.40f, 0.09f);
					break;

				case EditorIcon.Canvas:
					// A framed surface with a title strip across its top.
					Outline(0.10f, 0.16f, 0.80f, 0.68f, 0.09f);
					Box(0.10f, 0.16f, 0.80f, 0.16f);
					break;

				case EditorIcon.Ui:
					// The framed surface again, with a control inside it.
					Outline(0.10f, 0.22f, 0.80f, 0.56f, 0.09f);
					Box(0.32f, 0.40f, 0.36f, 0.18f);
					break;

				case EditorIcon.Empty:
					Box(0.30f, 0.30f, 0.40f, 0.40f);
					break;

				case EditorIcon.Folder:
					// A tab and the body under it.
					Box(0.08f, 0.26f, 0.36f, 0.16f);
					Box(0.08f, 0.38f, 0.84f, 0.44f);
					break;

				case EditorIcon.Prefab:
					// The mesh mark again, hollow: a prefab is a saved object.
					Outline(0.14f, 0.20f, 0.72f, 0.60f, 0.09f);
					Box(0.42f, 0.42f, 0.16f, 0.16f);
					break;

				case EditorIcon.Material:
					// A shaded ball: three stacked bands read as a sphere.
					Box(0.40f, 0.14f, 0.20f, 0.08f);
					Box(0.26f, 0.22f, 0.48f, 0.10f);
					Box(0.18f, 0.32f, 0.64f, 0.36f);
					Box(0.26f, 0.68f, 0.48f, 0.10f);
					Box(0.40f, 0.78f, 0.20f, 0.08f);
					break;

				case EditorIcon.Texture:
					// A framed picture with a highlight and a horizon in it.
					Outline(0.10f, 0.16f, 0.80f, 0.68f, 0.09f);
					Box(0.24f, 0.30f, 0.16f, 0.16f);
					Box(0.10f, 0.60f, 0.80f, 0.10f);
					break;

				case EditorIcon.Audio:
					// A note: a head and a stem.
					Box(0.22f, 0.56f, 0.30f, 0.26f);
					Box(0.48f, 0.16f, 0.10f, 0.44f);
					Box(0.48f, 0.16f, 0.28f, 0.10f);
					break;

				case EditorIcon.Shader:
					// A page with a spark: the compiled artefact beside its source.
					Outline(0.12f, 0.14f, 0.62f, 0.72f, 0.09f);
					Box(0.62f, 0.56f, 0.30f, 0.30f);
					break;

				case EditorIcon.Unknown:
					Box(0.24f, 0.24f, 0.52f, 0.52f);
					break;

				case EditorIcon.Hand:
					// A palm and three fingers.
					Box(0.18f, 0.44f, 0.64f, 0.34f);
					Box(0.24f, 0.22f, 0.12f, 0.26f);
					Box(0.42f, 0.14f, 0.12f, 0.34f);
					Box(0.60f, 0.24f, 0.12f, 0.24f);
					break;

				case EditorIcon.Move:
					// A cross with four points: the move tool of every editor.
					Box(0.44f, 0.08f, 0.12f, 0.84f);
					Box(0.08f, 0.44f, 0.84f, 0.12f);
					Box(0.36f, 0.02f, 0.28f, 0.10f);
					Box(0.36f, 0.88f, 0.28f, 0.10f);
					Box(0.02f, 0.36f, 0.10f, 0.28f);
					Box(0.88f, 0.36f, 0.10f, 0.28f);
					break;

				case EditorIcon.Rotate:
					// An arc with an arrowhead.
					Box(0.34f, 0.12f, 0.32f, 0.10f);
					Box(0.14f, 0.24f, 0.12f, 0.40f);
					Box(0.74f, 0.24f, 0.12f, 0.40f);
					Box(0.34f, 0.66f, 0.32f, 0.10f);
					Box(0.66f, 0.20f, 0.20f, 0.14f);
					break;

				case EditorIcon.Scale:
					// A diagonal staircase with a block at each end.
					Box(0.06f, 0.06f, 0.26f, 0.26f);
					Fill(ui, X(0.24f), Y(0.24f), S(0.20f), S(0.12f), color);
					Fill(ui, X(0.36f), Y(0.36f), S(0.20f), S(0.12f), color);
					Fill(ui, X(0.48f), Y(0.48f), S(0.20f), S(0.12f), color);
					Box(0.68f, 0.68f, 0.26f, 0.26f);
					break;

				case EditorIcon.Rect:
					Outline(0.12f, 0.22f, 0.76f, 0.56f, 0.10f);
					break;

				case EditorIcon.Transform:
					// The move cross with a centre square: the universal tool.
					Box(0.44f, 0.06f, 0.12f, 0.88f);
					Box(0.06f, 0.44f, 0.88f, 0.12f);
					Box(0.34f, 0.34f, 0.32f, 0.32f);
					break;

				case EditorIcon.Pivot:
					// A pivot: a centre point with four ticks around it.
					Box(0.36f, 0.36f, 0.28f, 0.28f);
					Box(0.46f, 0.06f, 0.08f, 0.22f);
					Box(0.46f, 0.72f, 0.08f, 0.22f);
					Box(0.06f, 0.46f, 0.22f, 0.08f);
					Box(0.72f, 0.46f, 0.22f, 0.08f);
					break;

				case EditorIcon.Space:
					// Local against global: one arrow inside a frame's line.
					Box(0.08f, 0.44f, 0.56f, 0.12f);
					Box(0.56f, 0.28f, 0.14f, 0.44f);
					Box(0.14f, 0.16f, 0.08f, 0.68f);
					break;

				case EditorIcon.Grid:
					Outline(0.10f, 0.10f, 0.80f, 0.80f, 0.08f);
					Box(0.46f, 0.10f, 0.08f, 0.80f);
					Box(0.10f, 0.46f, 0.80f, 0.08f);
					break;

				case EditorIcon.Layers:
					// Three stacked plates, each one shifted right.
					Box(0.06f, 0.20f, 0.64f, 0.16f);
					Box(0.18f, 0.42f, 0.64f, 0.16f);
					Box(0.30f, 0.64f, 0.64f, 0.16f);
					break;

				case EditorIcon.Layout:
					// A window with one column split off it.
					Outline(0.10f, 0.14f, 0.80f, 0.72f, 0.08f);
					Box(0.44f, 0.14f, 0.08f, 0.72f);
					break;

				case EditorIcon.Refresh:
					// An arc and its arrowhead.
					Box(0.32f, 0.12f, 0.36f, 0.10f);
					Box(0.12f, 0.26f, 0.12f, 0.34f);
					Box(0.76f, 0.26f, 0.12f, 0.34f);
					Box(0.32f, 0.62f, 0.36f, 0.10f);
					Box(0.14f, 0.18f, 0.18f, 0.12f);
					break;

				case EditorIcon.Window:
					Outline(0.10f, 0.18f, 0.80f, 0.64f, 0.08f);
					Box(0.10f, 0.18f, 0.80f, 0.14f);
					break;

				case EditorIcon.List:
					// Three rows of different lengths: the hierarchy's own tab.
					Box(0.14f, 0.20f, 0.72f, 0.14f);
					Box(0.14f, 0.43f, 0.52f, 0.14f);
					Box(0.14f, 0.66f, 0.62f, 0.14f);
					break;

				case EditorIcon.Properties:
					// A name and a value, three times: the inspector's own tab.
					Box(0.14f, 0.22f, 0.30f, 0.12f);
					Box(0.54f, 0.22f, 0.32f, 0.12f);
					Box(0.14f, 0.45f, 0.30f, 0.12f);
					Box(0.54f, 0.45f, 0.32f, 0.12f);
					Box(0.14f, 0.68f, 0.30f, 0.12f);
					Box(0.54f, 0.68f, 0.32f, 0.12f);
					break;

				case EditorIcon.Services:
					// The services mark: a diamond, the shape the design uses for a hosted
					// service rather than a document.
					Box(0.50f, 0.06f, 0.34f, 0.12f);
					Box(0.68f, 0.18f, 0.26f, 0.20f);
					Box(0.68f, 0.62f, 0.26f, 0.20f);
					Box(0.50f, 0.82f, 0.34f, 0.12f);
					Box(0.06f, 0.62f, 0.34f, 0.12f);
					Box(0.20f, 0.44f, 0.30f, 0.12f);
					break;

				case EditorIcon.Cloud:
					// A cloud: a wide base with two humps above it.
					Box(0.10f, 0.54f, 0.80f, 0.22f);
					Box(0.22f, 0.36f, 0.28f, 0.20f);
					Box(0.48f, 0.28f, 0.26f, 0.28f);
					break;

				case EditorIcon.Account:
					// A head over a pair of shoulders.
					Box(0.36f, 0.14f, 0.28f, 0.28f);
					Box(0.18f, 0.56f, 0.64f, 0.30f);
					Box(0.34f, 0.86f, 0.32f, 0.08f);
					break;

				case EditorIcon.Play:
					Triangle(ui, left, top, s, color);
					break;

				case EditorIcon.Pause:
					Box(0.26f, 0.18f, 0.16f, 0.64f);
					Box(0.58f, 0.18f, 0.16f, 0.64f);
					break;

				case EditorIcon.Step:
					Fill(ui, X(0.16f), Y(0.16f), S(0.40f), S(0.12f), color);
					Fill(ui, X(0.16f), Y(0.36f), S(0.30f), S(0.12f), color);
					Fill(ui, X(0.16f), Y(0.56f), S(0.20f), S(0.12f), color);
					Fill(ui, X(0.16f), Y(0.76f), S(0.10f), S(0.12f), color);
					Box(0.68f, 0.16f, 0.14f, 0.68f);
					break;

				case EditorIcon.Stop:
					Box(0.22f, 0.22f, 0.56f, 0.56f);
					break;

				case EditorIcon.Search:
					// A magnifier: an open ring (four rules and four corners, hollow in the
					// middle, because a filled disc at this size is a blob) and a handle.
					Box(0.28f, 0.08f, 0.40f, 0.08f);
					Box(0.28f, 0.54f, 0.40f, 0.08f);
					Box(0.08f, 0.28f, 0.08f, 0.34f);
					Box(0.76f, 0.28f, 0.08f, 0.34f);
					Box(0.16f, 0.16f, 0.12f, 0.10f);
					Box(0.68f, 0.16f, 0.12f, 0.10f);
					Box(0.16f, 0.52f, 0.12f, 0.10f);
					Box(0.54f, 0.52f, 0.12f, 0.10f);
					Box(0.60f, 0.62f, 0.16f, 0.12f);
					Box(0.70f, 0.72f, 0.20f, 0.12f);
					break;

				case EditorIcon.More:
					Box(0.46f, 0.16f, 0.12f, 0.12f);
					Box(0.46f, 0.44f, 0.12f, 0.12f);
					Box(0.46f, 0.72f, 0.12f, 0.12f);
					break;

				case EditorIcon.Close:
					for (int step = 0; step < 4; ++step)
					{
						Fill(ui, X(0.20f) + step, Y(0.20f) + step, MathF.Max(1.0f, S(0.10f)), MathF.Max(1.0f, S(0.10f)), color);
						Fill(ui, X(0.70f) - step, Y(0.20f) + step, MathF.Max(1.0f, S(0.10f)), MathF.Max(1.0f, S(0.10f)), color);
					}
					break;
			}
		}

		/// <summary>A play triangle: rows that grow towards the middle and shrink again.</summary>
		private static void Triangle(ImmediateUi ui, float left, float top, float s, Color color)
		{
			const int rowCount = 7;
			for (int rowIndex = 0; rowIndex < rowCount; ++rowIndex)
			{
				float distance = MathF.Abs((rowIndex + 0.5f) - (rowCount * 0.5f)) / (rowCount * 0.5f);
				float width = s * (1.0f - distance) * 0.8f;
				ui.Rectangle(
					new UiRect(left + (s * 0.16f), top + (s * 0.10f) + (rowIndex * (s * 0.80f / rowCount)), width, s * 0.80f / rowCount),
					color);
			}
		}

		// =================================================================
		// Chrome
		// =================================================================

		/// <summary>
		/// The strip a panel's title sits in: a tab bar with ONE active tab, which is
		/// what tells a person what they are looking at without a window frame. The tab
		/// carries the mark of what the panel shows, the way the design's does.
		/// </summary>
		public static void TabBar(ImmediateUi ui, Font? font, UiRect bounds, string title, EditorIcon icon)
		{
			ui.Rectangle(bounds, EditorPalette.TabBarBackground);
			ui.Rectangle(
				new UiRect(bounds.Left, bounds.Bottom - ui.Theme.LineThickness, bounds.Width, ui.Theme.LineThickness),
				EditorPalette.Border);

			float tabWidth = MeasureText(font, title) + 40.0f;
			UiRect tabBounds = new UiRect(bounds.Left + 2.0f, bounds.Top, MathF.Min(tabWidth, bounds.Width), bounds.Height);
			ui.Rectangle(tabBounds, EditorPalette.PanelBackground);

			Icon(
				ui,
				icon,
				new UiRect(tabBounds.Left + 9.0f, tabBounds.Top + ((tabBounds.Height - EditorPalette.IconSize) * 0.5f), EditorPalette.IconSize, EditorPalette.IconSize),
				EditorPalette.TextDim);
			Text(ui, font, new UiRect(tabBounds.Left + 26.0f, tabBounds.Top, MathF.Max(0.0f, tabBounds.Width - 30.0f), tabBounds.Height), title, EditorPalette.TextBright);
		}

		/// <summary>
		/// A tab bar of SEVERAL tabs: one strip, one active tab, and the index of the
		/// tab that was clicked this frame (-1 while none was). It is what the design's
		/// centre column is - Scene over Game - and what a window with more than one
		/// view in it owns: WHICH tab is active is the caller's state, so the bar only
		/// reports the click.
		/// </summary>
		public static int TabBar(
			ImmediateUi ui,
			Font? font,
			UiRect bounds,
			System.Collections.Generic.IReadOnlyList<string> titles,
			System.Collections.Generic.IReadOnlyList<EditorIcon> icons,
			int activeIndex,
			int idBase)
		{
			ui.Rectangle(bounds, EditorPalette.TabBarBackground);
			ui.Rectangle(
				new UiRect(bounds.Left, bounds.Bottom - ui.Theme.LineThickness, bounds.Width, ui.Theme.LineThickness),
				EditorPalette.Border);

			if (titles == null || titles.Count == 0)
			{
				return -1;
			}

			int clickedIndex = -1;
			float tabLeft = bounds.Left + 2.0f;
			for (int tabIndex = 0; tabIndex < titles.Count; ++tabIndex)
			{
				EditorIcon icon = icons != null && tabIndex < icons.Count ? icons[tabIndex] : EditorIcon.None;
				float tabWidth = MeasureText(font, titles[tabIndex]) + 40.0f;
				if (tabLeft + tabWidth > bounds.Right)
				{
					break;
				}

				UiRect tabBounds = new UiRect(tabLeft, bounds.Top, tabWidth, bounds.Height);
				int id = idBase + tabIndex;
				bool wasClicked = ui.ButtonControl(id, tabBounds);
				bool isActive = tabIndex == activeIndex;

				// The tab's own surface over the control's: the active tab is the panel's
				// own colour, which is what makes it read as the one in front, and the
				// hover is the design's one grey.
				if (isActive)
				{
					ui.Rectangle(tabBounds, EditorPalette.PanelBackground);
				}
				else if (ui.HotId == id)
				{
					ui.Rectangle(tabBounds, EditorPalette.Hover);
				}

				Icon(
					ui,
					icon,
					new UiRect(tabBounds.Left + 9.0f, tabBounds.Top + ((tabBounds.Height - EditorPalette.IconSize) * 0.5f), EditorPalette.IconSize, EditorPalette.IconSize),
					isActive ? EditorPalette.Text : EditorPalette.TextDim);
				Text(
					ui,
					font,
					new UiRect(tabBounds.Left + 26.0f, tabBounds.Top, MathF.Max(0.0f, tabBounds.Width - 30.0f), tabBounds.Height),
					titles[tabIndex],
					isActive ? EditorPalette.TextBright : EditorPalette.TextDim);
				ui.Rectangle(
					new UiRect(tabBounds.Right, tabBounds.Top, ui.Theme.LineThickness, tabBounds.Height),
					EditorPalette.Border);

				if (wasClicked)
				{
					clickedIndex = tabIndex;
				}
				tabLeft += tabWidth;
			}

			return clickedIndex;
		}

		/// <summary>
		/// A button that says something: a word, an optional caret and the design's
		/// surface. It is what a toolbar's text controls and a panel's action buttons are.
		/// </summary>
		public static bool TextButton(ImmediateUi ui, Font? font, UiRect bounds, int id, string label, bool isSelected = false, bool showCaret = false)
		{
			bool wasClicked = ui.ButtonControl(id, bounds);
			if (isSelected)
			{
				ui.Rectangle(bounds, EditorPalette.Selection);
			}
			else if (ui.HotId == id)
			{
				ui.Rectangle(bounds, EditorPalette.Hover);
			}

			float caretWidth = showCaret ? 10.0f : 0.0f;
			Text(
				ui,
				font,
				new UiRect(bounds.Left + 6.0f, bounds.Top, MathF.Max(0.0f, bounds.Width - 12.0f - caretWidth), bounds.Height),
				label,
				isSelected ? EditorPalette.TextBright : EditorPalette.Text);
			if (showCaret)
			{
				Caret(ui, bounds.Right - 12.0f, bounds.Top + ((bounds.Height - EditorPalette.IconSize) * 0.5f), true);
			}
			return wasClicked;
		}

		/// <summary>A raised button: a panel's own action, wider than a tool mark.</summary>
		public static bool Button(ImmediateUi ui, Font? font, UiRect bounds, int id, string label)
		{
			bool wasClicked = ui.ButtonControl(id, bounds);
			ui.Rectangle(bounds, ui.HotId == id ? EditorPalette.Hover : EditorPalette.ComponentHeader);
			ui.Border(bounds, EditorPalette.Border, ui.Theme.LineThickness);
			Text(ui, font, bounds, label, EditorPalette.Text);
			return wasClicked;
		}

		/// <summary>
		/// The little triangle that says whether a parent is open. It is DRAWN rather
		/// than typed, because a font that lacks the glyph would turn a collapsed parent
		/// into an invisible child.
		/// </summary>
		public static void Caret(ImmediateUi ui, float left, float top, bool isExpanded)
		{
			float size = EditorPalette.IconSize;
			Color color = EditorPalette.TextDim;
			if (isExpanded)
			{
				// A downward triangle: three rows, each one narrower.
				for (int rowIndex = 0; rowIndex < 3; ++rowIndex)
				{
					ui.Rectangle(
						new UiRect(left + rowIndex, top + 2.0f + rowIndex, size - (rowIndex * 2.0f), 2.0f),
						color);
				}
				return;
			}

			// A rightward triangle: three columns, each one shorter.
			for (int columnIndex = 0; columnIndex < 3; ++columnIndex)
			{
				ui.Rectangle(
					new UiRect(left + 2.0f + columnIndex, top + columnIndex, 2.0f, size - (columnIndex * 2.0f)),
					color);
			}
		}

		/// <summary>The dot of the status bar: filled while the editor is ready, amber while it is held.</summary>
		public static void StatusDot(ImmediateUi ui, float left, float top, float size, Color color)
		{
			// A disc at this size is three stacked rows; a single square would read as a
			// tick box rather than as a lamp.
			Fill(ui, left + (size * 0.25f), top, size * 0.5f, size, color);
			Fill(ui, left, top + (size * 0.25f), size, size * 0.5f, color);
		}

		// =================================================================
		// Rows
		// =================================================================

		/// <summary>
		/// ONE NUMBER A PERSON TYPES, and the state that makes typing it possible.
		///
		/// IMMEDIATE MODE HAS NO "EDITING" STATE of its own: an input field's value is
		/// the caller's string, and a field that showed the OBJECT's value every frame
		/// would erase what was being typed. <see cref="FieldTextState" /> is therefore
		/// the one piece of state a numeric field needs - the text while it is focused -
		/// and it is the CALLER's, because it must outlive the frame.
		///
		/// WHEN A VALUE IS COMMITTED: on Enter, or when the field loses the focus. A
		/// field that wrote on every keystroke would move an object to 1 on the way to
		/// typing 11, which is not what typing is for.
		/// </summary>
		public sealed class FieldTextState
		{
			private readonly System.Collections.Generic.Dictionary<int, string> texts = new System.Collections.Generic.Dictionary<int, string>();
			private readonly System.Collections.Generic.HashSet<int> focusedLastFrame = new System.Collections.Generic.HashSet<int>();

			/// <summary>Forgets the text of a field, so it shows its object's value again.</summary>
			public void Forget(int id) => texts.Remove(id);

			/// <summary>Forgets every field: what a view does when its selection changes.</summary>
			public void ForgetAll()
			{
				texts.Clear();
				focusedLastFrame.Clear();
			}

			internal bool WasFocused(int id) => focusedLastFrame.Contains(id);

			internal string TextFor(int id, float value) =>
				texts.TryGetValue(id, out string? text) ? text : FormatNumber(value);

			internal void SetText(int id, string text) => texts[id] = text;

			internal void SetFocused(int id, bool isFocused)
			{
				if (isFocused)
				{
					focusedLastFrame.Add(id);
				}
				else
				{
					focusedLastFrame.Remove(id);
				}
			}
		}

		/// <summary>
		/// One editable number. Returns true on the frame the typed value was COMMITTED,
		/// with the parsed value in <paramref name="committed" /> - on Enter or when the
		/// field loses the focus, never on every keystroke.
		/// </summary>
		public static bool NumberField(
			ImmediateUi ui,
			Font? font,
			UiRect bounds,
			int id,
			FieldTextState state,
			float value,
			out float committed)
		{
			committed = value;
			bool wasFocused = state.WasFocused(id);
			string text = state.TextFor(id, value);

			bool wasSubmitted = ui.InputFieldControl(id, bounds, ref text, font, string.Empty);
			bool isFocused = ui.FocusedId == id;
			if (isFocused)
			{
				state.SetText(id, text);
			}

			bool didCommit = false;
			if (wasSubmitted || (wasFocused && !isFocused))
			{
				if (float.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float parsed) &&
					!float.IsNaN(parsed) && !float.IsInfinity(parsed))
				{
					committed = parsed;
					didCommit = true;
				}

				// Whether it parsed or not, the field goes back to showing the object's
				// own value: a field left holding text the object does not have would be
				// a field lying about it.
				state.Forget(id);
			}

			state.SetFocused(id, isFocused);
			return didCommit;
		}

		/// <summary>
		/// A name and THREE editable numbers, which is how a transform is edited: X, Y
		/// and Z in one row, each box carrying its own axis letter. Returns the axis that
		/// was committed this frame (-1 while none was) with its value through
		/// <paramref name="committedValue" />.
		/// </summary>
		public static int VectorEditor(
			ImmediateUi ui,
			Font? font,
			UiRect bounds,
			int idBase,
			FieldTextState state,
			string name,
			Vector3 value,
			out float committedValue)
		{
			committedValue = 0.0f;
			float labelWidth = MathF.Min(FieldLabelWidth, bounds.Width * 0.34f);
			Text(ui, font, new UiRect(bounds.Left, bounds.Top, labelWidth, bounds.Height), name, EditorPalette.TextDim);

			string[] axisNames = { "X", "Y", "Z" };
			float[] axisValues = { value.X, value.Y, value.Z };
			float fieldsLeft = bounds.Left + labelWidth;
			float fieldGap = 4.0f;
			float fieldWidth = MathF.Max(30.0f, (bounds.Width - labelWidth - (fieldGap * 2.0f)) / 3.0f);
			int committedAxis = -1;

			for (int axisIndex = 0; axisIndex < 3; ++axisIndex)
			{
				UiRect boxBounds = new UiRect(
					fieldsLeft + (axisIndex * (fieldWidth + fieldGap)),
					bounds.Top + 1.0f,
					fieldWidth,
					MathF.Max(8.0f, bounds.Height - 2.0f));

				// The axis letter is drawn UNDER the field, so the field itself is the
				// whole box and the letter reads as part of it.
				ui.Rectangle(boxBounds, EditorPalette.InputBackground);
				ui.Border(boxBounds, EditorPalette.Border, ui.Theme.LineThickness);
				Text(ui, font, new UiRect(boxBounds.Left + 5.0f, boxBounds.Top, 12.0f, boxBounds.Height), axisNames[axisIndex], EditorPalette.ForAxis(axisIndex));

				UiRect fieldBounds = new UiRect(boxBounds.Left + 16.0f, boxBounds.Top, MathF.Max(0.0f, boxBounds.Width - 18.0f), boxBounds.Height);
				if (NumberField(ui, font, fieldBounds, idBase + axisIndex, state, axisValues[axisIndex], out float axisCommitted))
				{
					committedAxis = axisIndex;
					committedValue = axisCommitted;
				}
			}

			return committedAxis;
		}

		/// <summary>
		/// A name and one editable number on one row: a field's label on the left, its
		/// value on the right, and the value is what a person edits.
		/// </summary>
		public static bool NumberRow(
			ImmediateUi ui,
			Font? font,
			UiRect bounds,
			int id,
			FieldTextState state,
			string name,
			float value,
			out float committed)
		{
			float labelWidth = MathF.Min(FieldLabelWidth, bounds.Width * 0.45f);
			Text(ui, font, new UiRect(bounds.Left, bounds.Top, labelWidth, bounds.Height), name, EditorPalette.TextDim);

			UiRect boxBounds = new UiRect(bounds.Left + labelWidth, bounds.Top + 1.0f, MathF.Max(0.0f, bounds.Width - labelWidth - 4.0f), MathF.Max(8.0f, bounds.Height - 2.0f));
			ui.Rectangle(boxBounds, EditorPalette.InputBackground);
			ui.Border(boxBounds, EditorPalette.Border, ui.Theme.LineThickness);
			return NumberField(ui, font, new UiRect(boxBounds.Left + 6.0f, boxBounds.Top, MathF.Max(0.0f, boxBounds.Width - 10.0f), boxBounds.Height), id, state, value, out committed);
		}

		/// <summary>
		/// A TICK BOX AND ITS LABEL that a person can actually flip. The engine's toggle
		/// control supplies the click rule; the editor draws its own box over it, so the
		/// editor's tick looks like every other tick of the editor.
		/// </summary>
		public static bool ToggleRow(ImmediateUi ui, Font? font, UiRect bounds, int id, string label, ref bool value)
		{
			bool wasChanged = ui.ToggleControl(id, bounds, ref value);
			ui.Rectangle(bounds, EditorPalette.PanelBackground);

			float boxSize = 13.0f;
			UiRect boxBounds = new UiRect(bounds.Left + 12.0f, bounds.Top + ((bounds.Height - boxSize) * 0.5f), boxSize, boxSize);
			ui.Rectangle(boxBounds, EditorPalette.InputBackground);
			ui.Border(boxBounds, ui.HotId == id ? EditorPalette.SelectionHighlight : EditorPalette.Border, ui.Theme.LineThickness);
			if (value)
			{
				ui.Rectangle(boxBounds.Deflate(4.0f), EditorPalette.StatusOk);
			}

			Text(ui, font, new UiRect(boxBounds.Right + 8.0f, bounds.Top, MathF.Max(0.0f, bounds.Right - boxBounds.Right - 10.0f), bounds.Height), label, EditorPalette.Text);
			return wasChanged;
		}

		/// <summary>
		/// A name, a TRACK and the value the track holds: an editable number with a
		/// range. The engine's slider supplies the drag; the editor draws the track, the
		/// thumb and the value over it.
		/// </summary>
		public static bool SliderRow(
			ImmediateUi ui,
			Font? font,
			UiRect bounds,
			int id,
			string name,
			ref float value,
			float minimum,
			float maximum,
			float step = 0.0f)
		{
			float labelWidth = MathF.Min(FieldLabelWidth, bounds.Width * 0.38f);
			Text(ui, font, new UiRect(bounds.Left, bounds.Top, labelWidth, bounds.Height), name, EditorPalette.TextDim);

			UiRect trackBounds = new UiRect(bounds.Left + labelWidth, bounds.Top + 2.0f, MathF.Max(20.0f, bounds.Width - labelWidth - 46.0f), MathF.Max(8.0f, bounds.Height - 4.0f));
			UiRect valueBounds = new UiRect(trackBounds.Right + 4.0f, bounds.Top, MathF.Max(30.0f, bounds.Right - trackBounds.Right - 4.0f), bounds.Height);

			bool wasChanged = ui.SliderControl(id, trackBounds, ref value, minimum, maximum, step);

			// The track, over the control's own: a recessed line, the filled part up to
			// the value, and the thumb where it is.
			float fraction = maximum > minimum ? Math.Clamp((value - minimum) / (maximum - minimum), 0.0f, 1.0f) : 0.0f;
			ui.Rectangle(new UiRect(trackBounds.Left, trackBounds.Top + ((trackBounds.Height - 4.0f) * 0.5f), trackBounds.Width, 4.0f), EditorPalette.InputBackground);
			ui.Rectangle(new UiRect(trackBounds.Left, trackBounds.Top + ((trackBounds.Height - 4.0f) * 0.5f), trackBounds.Width * fraction, 4.0f), EditorPalette.Selection);
			ui.Rectangle(new UiRect(trackBounds.Left + (trackBounds.Width * fraction) - 3.0f, trackBounds.Top + ((trackBounds.Height - 12.0f) * 0.5f), 6.0f, 12.0f), ui.HotId == id ? EditorPalette.TextBright : EditorPalette.Text);

			Text(ui, font, valueBounds, FormatNumber(value), EditorPalette.Text);
			return wasChanged;
		}

		/// <summary>A single number as a field writes it: invariant, and never a wall of digits.</summary>
		internal static string FormatNumber(float value) =>
			value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

		/// <summary>
		/// One row of a list or a tree: the whole row is the control, and it draws the
		/// selection fill, the hover fill or nothing at all. Returns true when it was
		/// clicked this frame.
		/// </summary>
		public static bool Row(
			ImmediateUi ui,
			Font? font,
			UiRect bounds,
			int id,
			string text,
			bool isSelected,
			float indent = 0.0f,
			Color? textColor = null,
			bool hasCaret = false,
			bool isExpanded = false,
			EditorIcon icon = EditorIcon.None,
			Color? iconColor = null)
		{
			bool wasClicked = ui.ButtonControl(id, bounds);
			Rectangle(ui, bounds, isSelected, ui.HotId == id);

			float left = bounds.Left + indent;
			if (hasCaret)
			{
				Caret(ui, left + 2.0f, bounds.Top + ((bounds.Height - EditorPalette.IconSize) * 0.5f), isExpanded);
			}
			left += 14.0f;

			if (icon != EditorIcon.None)
			{
				Icon(
					ui,
					icon,
					new UiRect(left, bounds.Top + ((bounds.Height - EditorPalette.NodeIconSize) * 0.5f), EditorPalette.NodeIconSize, EditorPalette.NodeIconSize),
					iconColor ?? EditorPalette.TextDim);
				left += EditorPalette.NodeIconSize + 5.0f;
			}

			Text(
				ui,
				font,
				new UiRect(left + 2.0f, bounds.Top, MathF.Max(0.0f, bounds.Right - left - 4.0f), bounds.Height),
				text,
				isSelected ? EditorPalette.TextBright : (textColor ?? EditorPalette.Text));
			return wasClicked;
		}

		/// <summary>A row that is not a control: a heading, a note, a hint.</summary>
		public static void LabelRow(ImmediateUi ui, Font? font, UiRect bounds, string text, Color color, float indent = 0.0f)
		{
			Text(ui, font, new UiRect(bounds.Left + indent, bounds.Top, MathF.Max(0.0f, bounds.Width - indent), bounds.Height), text, color);
		}

		/// <summary>A name and a single value on one row: what a read-only field is.</summary>
		public static void PropertyRow(ImmediateUi ui, Font? font, UiRect bounds, string name, string value)
		{
			float labelWidth = MathF.Min(FieldLabelWidth, bounds.Width * 0.45f);
			Text(ui, font, new UiRect(bounds.Left, bounds.Top, labelWidth, bounds.Height), name, EditorPalette.TextDim);
			Text(ui, font, new UiRect(bounds.Left + labelWidth, bounds.Top, MathF.Max(0.0f, bounds.Width - labelWidth), bounds.Height), value, EditorPalette.Text);
		}

		/// <summary>
		/// A name and a DROPDOWN: the box, the value it holds and the caret that says it
		/// opens. The design uses it for every enumerated property, and the value is
		/// READ-ONLY here because the inspector's records carry no setter.
		/// </summary>
		public static void DropdownRow(ImmediateUi ui, Font? font, UiRect bounds, string name, string value)
		{
			float labelWidth = MathF.Min(FieldLabelWidth, bounds.Width * 0.45f);
			Text(ui, font, new UiRect(bounds.Left, bounds.Top, labelWidth, bounds.Height), name, EditorPalette.TextDim);

			UiRect boxBounds = new UiRect(bounds.Left + labelWidth, bounds.Top + 1.0f, MathF.Max(0.0f, bounds.Width - labelWidth - 4.0f), MathF.Max(8.0f, bounds.Height - 2.0f));
			ui.Rectangle(boxBounds, EditorPalette.InputBackground);
			ui.Border(boxBounds, EditorPalette.Border, ui.Theme.LineThickness);
			Text(ui, font, new UiRect(boxBounds.Left + 7.0f, boxBounds.Top, MathF.Max(0.0f, boxBounds.Width - 22.0f), boxBounds.Height), value, EditorPalette.Text);
			Caret(ui, boxBounds.Right - 13.0f, boxBounds.Top + ((boxBounds.Height - EditorPalette.IconSize) * 0.5f), true);
		}

		/// <summary>
		/// A tick box and its label. It is READ-ONLY here: the inspector shows what the
		/// record says and has no setter, so the box reports a state rather than offering
		/// one. A box a person could click and nothing happened would be worse than a box
		/// that plainly shows the truth.
		/// </summary>
		public static void CheckRow(ImmediateUi ui, Font? font, UiRect bounds, string label, bool isOn)
		{
			float boxSize = 13.0f;
			UiRect boxBounds = new UiRect(bounds.Left + 12.0f, bounds.Top + ((bounds.Height - boxSize) * 0.5f), boxSize, boxSize);
			ui.Rectangle(boxBounds, EditorPalette.InputBackground);
			ui.Border(boxBounds, EditorPalette.Border, ui.Theme.LineThickness);
			if (isOn)
			{
				// The tick is drawn as a staircase, so it reads in a font that has no tick.
				for (int step = 0; step < 4; ++step)
				{
					ui.Rectangle(new UiRect(boxBounds.Left + 2.0f + step, boxBounds.Top + 6.0f - (step * 1.4f), 1.6f, 1.6f), EditorPalette.StatusOk);
					if (step >= 2)
					{
						ui.Rectangle(new UiRect(boxBounds.Left + 5.6f + ((step - 2) * 1.8f), boxBounds.Top + 3.2f + ((step - 2) * 1.8f), 1.6f, 1.6f), EditorPalette.StatusOk);
					}
				}
			}

			Text(ui, font, new UiRect(boxBounds.Right + 8.0f, bounds.Top, MathF.Max(0.0f, bounds.Right - boxBounds.Right - 10.0f), bounds.Height), label, EditorPalette.Text);
		}

		/// <summary>
		/// A name and a VECTOR of three read-only boxes, which is how a transform is
		/// written: the axis letter is part of each box, so a value says which axis it
		/// belongs to without a second row of headings.
		/// </summary>
		public static void VectorField(ImmediateUi ui, Font? font, UiRect bounds, string name, Vector3 value)
		{
			float labelWidth = MathF.Min(FieldLabelWidth, bounds.Width * 0.34f);
			Text(ui, font, new UiRect(bounds.Left, bounds.Top, labelWidth, bounds.Height), name, EditorPalette.TextDim);

			string[] axisNames = { "X", "Y", "Z" };
			float[] axisValues = { value.X, value.Y, value.Z };
			float fieldsLeft = bounds.Left + labelWidth;
			float fieldGap = 4.0f;
			float fieldWidth = MathF.Max(30.0f, (bounds.Width - labelWidth - (fieldGap * 2.0f)) / 3.0f);

			for (int axisIndex = 0; axisIndex < 3; ++axisIndex)
			{
				UiRect fieldBounds = new UiRect(
					fieldsLeft + (axisIndex * (fieldWidth + fieldGap)),
					bounds.Top + 1.0f,
					fieldWidth,
					MathF.Max(8.0f, bounds.Height - 2.0f));

				ui.Rectangle(fieldBounds, EditorPalette.InputBackground);
				ui.Border(fieldBounds, EditorPalette.Border, ui.Theme.LineThickness);
				Text(ui, font, new UiRect(fieldBounds.Left + 5.0f, fieldBounds.Top, 12.0f, fieldBounds.Height), axisNames[axisIndex], EditorPalette.ForAxis(axisIndex));
				Text(
					ui,
					font,
					new UiRect(fieldBounds.Left + 17.0f, fieldBounds.Top, MathF.Max(0.0f, fieldBounds.Width - 21.0f), fieldBounds.Height),
					axisValues[axisIndex].ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
					EditorPalette.Text);
			}
		}

		/// <summary>
		/// The head of a component block: the card's title strip with its caret, the mark
		/// of what the component is, and its menu dots. It is a control, because a
		/// component can be collapsed.
		/// </summary>
		public static bool ComponentHead(ImmediateUi ui, Font? font, UiRect bounds, int id, string title, EditorIcon icon, bool isExpanded, Color iconColor)
		{
			bool wasClicked = ui.ButtonControl(id, bounds);
			ui.Rectangle(bounds, ui.HotId == id ? EditorPalette.Hover : EditorPalette.ComponentHeader);
			ui.Rectangle(
				new UiRect(bounds.Left, bounds.Bottom - ui.Theme.LineThickness, bounds.Width, ui.Theme.LineThickness),
				EditorPalette.BorderSoft);

			Caret(ui, bounds.Left + 6.0f, bounds.Top + ((bounds.Height - EditorPalette.IconSize) * 0.5f), isExpanded);
			Icon(
				ui,
				icon,
				new UiRect(bounds.Left + 20.0f, bounds.Top + ((bounds.Height - EditorPalette.NodeIconSize) * 0.5f), EditorPalette.NodeIconSize, EditorPalette.NodeIconSize),
				iconColor);
			Text(ui, font, new UiRect(bounds.Left + 38.0f, bounds.Top, MathF.Max(0.0f, bounds.Width - 62.0f), bounds.Height), title, EditorPalette.TextBright);

			Icon(
				ui,
				EditorIcon.More,
				new UiRect(bounds.Right - 18.0f, bounds.Top + ((bounds.Height - EditorPalette.IconSize) * 0.5f), EditorPalette.IconSize, EditorPalette.IconSize),
				EditorPalette.TextDim);
			return wasClicked;
		}

		/// <summary>
		/// The search box of a panel: the field, the magnifier over its left end, and the
		/// placeholder while it is empty. Returns true when what it holds CHANGED.
		/// </summary>
		public static bool SearchField(ImmediateUi ui, Font? font, UiRect bounds, int id, ref string text, string placeholder)
		{
			UiRect iconBounds = new UiRect(bounds.Left + 6.0f, bounds.Top + ((bounds.Height - EditorPalette.IconSize) * 0.5f), EditorPalette.IconSize, EditorPalette.IconSize);
			UiRect fieldBounds = new UiRect(bounds.Left + 22.0f, bounds.Top, MathF.Max(0.0f, bounds.Width - 22.0f), bounds.Height);

			// The field edits a LOCAL copy, so a caller that handed in null for an empty
			// search still gets a non-null string back.
			string previousText = text ?? string.Empty;
			string editedText = previousText;
			ui.InputFieldControl(id, fieldBounds, ref editedText, font, placeholder);
			text = editedText;
			Icon(ui, EditorIcon.Search, iconBounds, EditorPalette.TextFaint);
			return !string.Equals(previousText, editedText, StringComparison.Ordinal);
		}

		/// <summary>
		/// THE GRID the scene view shows: faint lines every
		/// <paramref name="spacing"/> pixels, so a view with nothing in it is
		/// recognisably a view rather than a black rectangle.
		/// </summary>
		public static void Grid(ImmediateUi ui, UiRect bounds, float spacing, Color color)
		{
			if (spacing < 4.0f || bounds.Width <= 0.0f || bounds.Height <= 0.0f)
			{
				return;
			}

			float thickness = ui.Theme.LineThickness;
			for (float x = bounds.Left + spacing; x < bounds.Right; x += spacing)
			{
				ui.Rectangle(new UiRect(x, bounds.Top, thickness, bounds.Height), color);
			}
			for (float y = bounds.Top + spacing; y < bounds.Bottom; y += spacing)
			{
				ui.Rectangle(new UiRect(bounds.Left, y, bounds.Width, thickness), color);
			}
		}

		/// <summary>Where a field's value starts: the design's own label width.</summary>
		private const float FieldLabelWidth = 100.0f;

		/// <summary>The one place a row's own fill is decided.</summary>
		private static void Rectangle(ImmediateUi ui, UiRect bounds, bool isSelected, bool isHovered)
		{
			if (isSelected)
			{
				ui.Rectangle(bounds, EditorPalette.Selection);
				return;
			}

			if (isHovered)
			{
				ui.Rectangle(bounds, EditorPalette.Hover);
			}
		}
	}
}
