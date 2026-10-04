using System;
using System.Numerics;

using VspEngine;
using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor.Viewports
{
	/// <summary>
	/// A VIEW ONTO SOMETHING THE FRAME RENDERS - the shared chrome, its own camera
	/// and the picture.
	///
	/// WHAT A VIEW NEEDS IS A TARGET AND A CAMERA. <see cref="Target"/> is the
	/// offscreen <see cref="RenderTarget"/> the view shows - the host owns it and
	/// renders into it, the panel only draws what is in it - and
	/// <see cref="ViewCamera"/> is the camera that view looks through, so the Scene
	/// view and the Game view are two views of the scene rather than two names for
	/// one. The panel DRAWS the target's colour slot as an image; it does not
	/// create, render into, or release the target, because that is the host's job
	/// and a panel that owned it would be a renderer.
	///
	/// A view with no target, or whose camera is missing, says so in its own line
	/// and keeps its placeholder - an editor that reports what it lacks is more
	/// useful than one that draws nothing and explains nothing.
	/// </summary>
	internal abstract class ViewportPanel : EditorPanel
	{
		// SizedBox of the label rows under the picture.
		private const float InfoRowHeight = RowHeight;

		// The panel says its placeholder line once, not once per frame.
		private bool hasLoggedMissingTarget;

		// Frames a view waits for its host's target before it reports the absence. A
		// host renders from the frame's prepass, which runs before the UI frame that
		// lays the panel out, so the first frames of a healthy run have no target yet.
		private const int MissingTargetGraceFrames = 3;

		protected ViewportPanel(string title)
		{
			Title = string.IsNullOrEmpty(title) ? "View" : title;
		}

		/// <summary>What the view is called in its title bar and its log line.</summary>
		public string Title { get; }

		/// <summary>
		/// The offscreen target this view shows. The HOST owns it: it creates the
		/// target, renders the view's camera into it, and releases it - the panel
		/// reads it and draws its colour. Null means "no picture to show yet".
		/// </summary>
		public RenderTarget? Target { get; set; }

		/// <summary>
		/// The camera this view looks through. Each view has its own, which is what
		/// makes the Scene view (an editor camera) and the Game view (the frame's
		/// camera) different views rather than two labels on one picture.
		/// </summary>
		public Camera? ViewCamera { get; set; }

		/// <summary>True while there is a live target whose colour can be drawn.</summary>
		public bool HasTarget => Target != null && Target.IsValid && Target.ColorBindlessSlot >= 0;

		/// <summary>How many times the view drew a frame (for a host that reports).</summary>
		public int DrawnFrameCount { get; private set; }

		/// <summary>
		/// The pixel rectangle the picture area occupied the last time this view drew,
		/// or an empty rectangle before the first draw. It is the ONE value a panel and
		/// its host have to agree on: the panel owns the layout, the host owns the
		/// picture, and the picture has to be the size of the hole it fills.
		/// </summary>
		public UiRect LastViewportBounds { get; private set; }

		/// <summary>True once the view has been laid out and has a size to render into.</summary>
		public bool HasViewportBounds => LastViewportBounds.Width > 0.0f && LastViewportBounds.Height > 0.0f;

		/// <summary>
		/// The picture area a view laid out in these content bounds draws into: the
		/// content less the rows the view reports in. A view with chrome of its own above
		/// the picture overrides it, so LAYOUT and DRAWING agree about where the picture
		/// is - which is what lets a view be laid out without being drawn (see
		/// <see cref="LayoutPicture" />).
		/// </summary>
		protected virtual UiRect ComputePictureBounds(UiRect contentBounds) =>
			new UiRect(
				contentBounds.Left,
				contentBounds.Top,
				contentBounds.Width,
				MathF.Max(0.0f, contentBounds.Height - (InfoRowHeight * 2.0f)));

		/// <summary>
		/// PUBLISHES THE PICTURE AREA WITHOUT DRAWING THE VIEW. It is what the centre
		/// column needs when its Scene and Game tabs show ONE view at a time: the tab in
		/// front draws, and the tab behind is still LAID OUT - its picture rectangle is
		/// this frame's, so the host keeps rendering a target for it and switching tabs
		/// shows a picture rather than an empty rectangle.
		/// </summary>
		public void LayoutPicture(UiRect bounds)
		{
			if (bounds.Width <= 0.0f || bounds.Height <= 0.0f)
			{
				return;
			}

			LastViewportBounds = ComputePictureBounds(GetContentBounds(bounds));
		}

		/// <summary>Draws the chrome, the picture area and the view's own report.</summary>
		public void Draw(ImmediateUi ui, Font? font, UiRect bounds)
		{
			if (ui == null || !ui.IsFrameOpen || bounds.Width <= 0.0f || bounds.Height <= 0.0f)
			{
				return;
			}

			DrawFrame(ui, bounds, font, Title);
			++DrawnFrameCount;

			UiRect contentBounds = GetContentBounds(bounds);

			// Remembered before it is drawn: a host reads it to size the offscreen
			// target it renders for this view.
			UiRect viewportBounds = ComputePictureBounds(contentBounds);
			LastViewportBounds = viewportBounds;

			DrawViewportArea(ui, font, viewportBounds);

			float infoTop = viewportBounds.Bottom + 4.0f;
			DrawInfoRow(ui, font, new UiRect(contentBounds.Left, infoTop, contentBounds.Width, InfoRowHeight), Title);
			DrawInfoRow(ui, font, new UiRect(contentBounds.Left, infoTop + InfoRowHeight, contentBounds.Width, InfoRowHeight), DescribeContent(viewportBounds));
		}

		/// <summary>What this view would render, as one line.</summary>
		protected abstract string DescribeContent(UiRect viewportBounds);

		/// <summary>What this view is missing, as the one line under its placeholder.</summary>
		protected virtual string DescribeMissing() =>
			(Target == null)
				? "No target is set: the host has not rendered this view yet."
				: "The target is set but has no colour to draw.";

		/// <summary>
		/// The camera as a host reads it, or a line saying there is none. It is what
		/// a view reports so a person can tell WHICH camera a view is looking
		/// through - the whole difference between the Scene and Game views.
		/// </summary>
		protected string DescribeCamera()
		{
			Camera? viewCamera = ViewCamera;
			if (viewCamera == null || !viewCamera.IsValid)
			{
				return "no camera";
			}

			// The camera's OWN name is empty in the engine (a camera is a component,
			// and the name belongs to the object that carries it), so the object is
			// what gets named.
			GameObject? owner = viewCamera.OwnerGameObject;
			string cameraName = (owner != null && !string.IsNullOrEmpty(owner.Name))
				? owner.Name
				: viewCamera.Name;
			if (string.IsNullOrEmpty(cameraName))
			{
				cameraName = "unnamed";
			}

			Vector3 position = viewCamera.Position;
			return "camera '" + cameraName + "' at (" + FormatCoordinate(position.X) + ", "
				+ FormatCoordinate(position.Y) + ", " + FormatCoordinate(position.Z) + ")";
		}

		private static string FormatCoordinate(float value) =>
			value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

		/// <summary>
		/// The picture itself: the recessed area, the target's colour when the host has
		/// rendered one, and the placeholder when it has not. A view whose picture is
		/// FRAMED - the Game view's 16:9 screen - overrides it and calls this for the
		/// screen it framed.
		/// </summary>
		protected virtual void DrawViewportArea(ImmediateUi ui, Font? font, UiRect viewportBounds)
		{
			if (viewportBounds.Width <= 0.0f || viewportBounds.Height <= 0.0f)
			{
				return;
			}

			// The recessed area is what tells a person "a picture goes here", and it is
			// drawn with the EDITOR's palette rather than the engine's theme: the theme is
			// what a game's interface is drawn with, and a viewport that took its colour
			// from it would change with the game.
			ui.Rectangle(viewportBounds, EditorPalette.ViewportBackground);
			ui.Border(viewportBounds, EditorPalette.Border, ui.Theme.LineThickness);

			if (HasTarget)
			{
				// The picture, from the slot the host rendered it into. An image is
				// all a viewport is once the frame has drawn it somewhere.
				ui.Image(viewportBounds, Target!.ColorBindlessSlot, Color.White);
				ui.Border(viewportBounds, EditorPalette.Border, ui.Theme.LineThickness);
				return;
			}

			ui.Label(font, Title + ": no offscreen picture yet", new Vector2(viewportBounds.Left + 8.0f, viewportBounds.Top + 6.0f), EditorPalette.Text);
			ui.Label(font, DescribeMissing(), new Vector2(viewportBounds.Left + 8.0f, viewportBounds.Top + 26.0f), EditorPalette.TextDim);

			// The line is written once the host has had a few frames to give the view a
			// target: a host renders from the frame's prepass, so the FIRST frame cannot
			// have one, and reporting that frame would make every healthy run look
			// broken. A view that is still without a picture after those frames says so.
			if (!hasLoggedMissingTarget && DrawnFrameCount > MissingTargetGraceFrames)
			{
				hasLoggedMissingTarget = true;
				Debug.Log("ViewportPanel: the '" + Title + "' view has no offscreen target yet, so it draws "
					+ "its placeholder. A host gives it one with Target = <a RenderTarget it renders into>.");
			}
		}

		private void DrawInfoRow(ImmediateUi ui, Font? font, UiRect rowBounds, string text)
		{
			DrawFieldRow(ui, rowBounds, font, Title, text);
		}
	}
}
