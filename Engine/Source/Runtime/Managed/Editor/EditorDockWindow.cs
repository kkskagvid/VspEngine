using System;

using VspEngine;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor
{
	/// <summary>
	/// A DOCKABLE WINDOW: a window (<see cref="EditorWindow"/>) that can be DOCKED to
	/// an edge of the workspace or left FLOATING over it.
	///
	/// WHAT DOCKING MEANS HERE. A docked window's rectangle is the workspace's to
	/// decide - the dock lays its windows out along the edge they are docked to - and
	/// a floating one keeps the rectangle a person dragged it to. Which of the two a
	/// window is, is one piece of state (<see cref="DockSide"/>), which is what makes
	/// the difference checkable and the transition explicit:
	///
	///   * <see cref="DockTo"/> docks it, and the workspace's next layout gives it the
	///     rectangle of that dock;
	///   * <see cref="Undock"/> floats it where it already stands;
	///   * DRAGGING A DOCKED WINDOW'S TITLE BAR AWAY FROM ITS DOCK floats it, which is
	///     the gesture every editor has: pull a panel out and it comes with you.
	///
	/// WHAT IT SHOWS is <see cref="ContentDraw"/>: the window is the chrome and the
	/// lifetime, its CONTENT is whatever the caller draws inside <see cref="EditorWindow.OnGUI"/>.
	/// That split is what lets the same window type host the hierarchy, the project
	/// browser, the inspector and the viewports - each of which owns its own drawing -
	/// without this class knowing anything about any of them.
	///
	/// Nothing throws: a window with no content draws its chrome and nothing else.
	/// </summary>
	public class EditorDockWindow : EditorWindow
	{
		/// <summary>
		/// How far a docked window must be dragged from where its dock put it before it
		/// is considered pulled OUT of the dock, in pixels. A small distance, because a
		/// hand that moved a window deliberately has already decided.
		/// </summary>
		public static readonly float UndockDistance =
			EngineConfiguration.GetFloat(EngineConfiguration.EditorFileName, "metrics.undockDistance");

		/// <summary>Opens a dockable window at a rectangle, with a title a person reads.</summary>
		public EditorDockWindow(string title, UiRect initialBounds)
			: base(title, initialBounds)
		{
			DockedBounds = initialBounds;
		}

		/// <summary>Which edge the window is docked to; Floating means it is over the workspace.</summary>
		public EditorDockSide DockSide { get; private set; } = EditorDockSide.Floating;

		/// <summary>True while the window is docked to an edge.</summary>
		public bool IsDocked => DockSide != EditorDockSide.Floating;

		/// <summary>
		/// The rectangle the DOCK put the window in, which is what "was it pulled out?"
		/// is measured against. The workspace writes it every layout, so it always says
		/// where the window would be if it were still docked.
		/// </summary>
		public UiRect DockedBounds { get; set; }

		/// <summary>
		/// WHAT THE WINDOW SHOWS: called once per frame with the frame's immediate-mode
		/// layer, the editor's font and the rectangle the content goes in. It is the
		/// window's <see cref="EditorWindow.OnGUI"/> body, supplied by whoever created
		/// the window.
		/// </summary>
		public Action<IMGUIUtility, Font?, UiRect>? ContentDraw { get; set; }

		/// <summary>True on the frame the window's content rectangle has room to draw in.</summary>
		public bool HasContent => ContentBounds.Width > 0.0f && ContentBounds.Height > 0.0f;

		/// <summary>Docks the window to an edge; the next layout gives it that dock's rectangle.</summary>
		public void DockTo(EditorDockSide dockSide)
		{
			DockSide = dockSide;
		}

		/// <summary>Floats the window where it stands, so a person can put it anywhere.</summary>
		public void Undock()
		{
			DockSide = EditorDockSide.Floating;
		}

		/// <summary>The window's body, drawn by the base class once the chrome is done.</summary>
		protected override void OnGUI()
		{
			ContentDraw?.Invoke(Ui, Font, ContentBounds);
		}

		/// <summary>
		/// A title-bar move that ended: a window that is DOCKED and was left somewhere
		/// else has been pulled out of its dock, and becomes a floating window where the
		/// hand left it. A floating window just stays where it was dragged.
		/// </summary>
		protected override void OnMoveFinished()
		{
			if (!IsDocked)
			{
				return;
			}

			float travelledX = MathF.Abs(Bounds.Left - DockedBounds.Left);
			float travelledY = MathF.Abs(Bounds.Top - DockedBounds.Top);
			if (travelledX <= UndockDistance && travelledY <= UndockDistance)
			{
				return;
			}

			Undock();
			Debug.Log("Editor: the '" + Title + "' window was pulled out of its dock and is now floating at ("
				+ FormatNumber(Bounds.Left) + ", " + FormatNumber(Bounds.Top) + ").");
		}

		/// <summary>A number for a log line, with a point as the decimal separator whatever the machine's locale is.</summary>
		private static string FormatNumber(float value) =>
			value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
	}
}
