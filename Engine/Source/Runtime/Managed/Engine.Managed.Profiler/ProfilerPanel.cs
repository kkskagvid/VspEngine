using System;
using System.Globalization;
using System.Numerics;

using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;
using VspEngine.UI.Plugins;

namespace VspEngine.Profiler
{
	/// <summary>
	/// THE PROFILER PANEL: an OPTIONAL editor plugin that draws the run's frame
	/// statistics - frame time, its peak, the frame rate, the frame count and the
	/// clock's fixed step - into the editor's frame.
	///
	/// EVERY VALUE AND EVERY LABEL IS CONFIGURATION. The panel's rectangle and
	/// its strings live in <c>Resource/profiler.yaml</c> and are read through the
	/// engine's configuration facade (Engine.Managed), exactly like the editor's and
	/// the UI wrapper's documents: a deployment tunes the plug-in by editing the
	/// document, and the plug-in carries no compiled-in labels, sizes or smoothing
	/// constants. The editor also reads "panel.width"/"panel.height" from the same
	/// file, so where the panel sits and how big it is are one source of truth.
	///
	/// WHY IT IS A PLUGIN AND NOT ENGINE CODE. Profiling is a tool, not a feature
	/// every run needs: the editor discovers this assembly when it sits next to the
	/// executable and draws its panel when it does, and a run that carries no
	/// Profiler.dll is still a working editor. It is exactly the shape the
	/// IEditorPanel contract describes - the plugin uses the UI wrapper the editor
	/// uses, and neither the editor nor the engine references the plugin.
	///
	/// IT DECLARES NO NATIVE BINDING. Everything it reads is managed API; the
	/// engine's own P/Invoke stays in its single exit (Engine.Managed.dll).
	///
	/// Nothing here throws: a frame with no draw list draws no panel, and a control
	/// that cannot be drawn draws nothing.
	/// </summary>
	public sealed class ProfilerPanel : IEditorPanel
	{
		// The immediate-mode layer remembers a control by its id; this panel's reset
		// button owns one id of its own so it cannot collide with the editor's. An id
		// is widget identity, not a business value, so it stays code.
		private const int ResetButtonId = 9401;

		// -------- The document: Resource/profiler.yaml --------
		private static readonly string PanelTitle =
			ReadString("panel.title");

		private static readonly float RowHeight = ReadFloat("metrics.rowHeight");
		private static readonly float RowInset = ReadFloat("metrics.rowInset");
		private static readonly float SmoothingFactor = ReadFloat("metrics.smoothingFactor");
		private static readonly float BudgetMilliseconds = ReadFloat("metrics.budgetMilliseconds");
		private static readonly float BarHeight = ReadFloat("metrics.barHeight");
		private static readonly float BarRowGap = ReadFloat("metrics.barRowGap");
		private static readonly float ResetButtonWidth = ReadFloat("metrics.resetButtonWidth");
		private static readonly float ResetButtonHeight = ReadFloat("metrics.resetButtonHeight");
		private static readonly float ResetButtonBottomInset = ReadFloat("metrics.resetButtonBottomInset");

		private static readonly string FrameLabel = ReadString("labels.frame");
		private static readonly string PeakLabel = ReadString("labels.peak");
		private static readonly string FrameRateLabel = ReadString("labels.fps");
		private static readonly string FrameCountLabel = ReadString("labels.frames");
		private static readonly string FixedStepLabel = ReadString("labels.fixedStep");
		private static readonly string ResetLabel = ReadString("labels.reset");
		private static readonly string Placeholder = ReadString("labels.placeholder");
		private static readonly string FixedStepOff = ReadString("labels.fixedStepOff");
		private static readonly string MillisecondsSuffix = ReadString("labels.millisecondsSuffix");

		// One sample of the frame clock, smoothed so a single hitch does not make the
		// readout unreadable, plus the peak since the last reset.
		private float smoothedFrameMilliseconds;
		private float peakFrameMilliseconds;
		private bool hasSample;
		private int sampledFrameCount;

		/// <summary>What the panel's title bar shows (Resource/profiler.yaml, "panel.title").</summary>
		public string Title => PanelTitle;

		/// <summary>
		/// Draws the panel into the rectangle the editor handed over, already inside
		/// the frame's open immediate-mode frame.
		/// </summary>
		public void Draw(IMGUIUtility ui, UiRect bounds, Font? font)
		{
			if (ui == null || !ui.IsFrameOpen || bounds.Width <= 0.0f || bounds.Height <= 0.0f)
			{
				return;
			}

			SampleFrame();

			UiRect content = ui.PanelControl(bounds, string.Empty, font, showBorder: true, padding: 8.0f);
			if (content.Width <= 0.0f || content.Height <= 0.0f)
			{
				return;
			}

			float rowLeft = content.Left + RowInset;
			float rowTop = content.Top + 2.0f;
			float rowWidth = MathF.Max(0.0f, content.Width - (RowInset * 2.0f));

			Color textColor = ui.Theme.TextColor;
			Color mutedColor = ui.Theme.TextMutedColor;

			DrawRow(ui, font, rowLeft, rowTop, rowWidth, FrameLabel, FormatMilliseconds(smoothedFrameMilliseconds), textColor, mutedColor);
			rowTop += RowHeight;
			DrawRow(ui, font, rowLeft, rowTop, rowWidth, PeakLabel, FormatMilliseconds(peakFrameMilliseconds), textColor, mutedColor);
			rowTop += RowHeight;
			DrawRow(ui, font, rowLeft, rowTop, rowWidth, FrameRateLabel, FormatFrameRate(), textColor, mutedColor);
			rowTop += RowHeight;
			DrawRow(ui, font, rowLeft, rowTop, rowWidth, FrameCountLabel, sampledFrameCount.ToString(CultureInfo.InvariantCulture), textColor, mutedColor);
			rowTop += RowHeight;
			DrawRow(ui, font, rowLeft, rowTop, rowWidth, FixedStepLabel, FormatFixedStep(), textColor, mutedColor);

			// THE BUDGET BAR: the share of one configured frame budget this frame's
			// clock used, so "16.7 ms of 16.67 ms" is read as a bar rather than as
			// arithmetic. The budget itself is profiler.yaml ("metrics.budgetMilliseconds").
			rowTop += RowHeight + BarRowGap;
			float barWidth = MathF.Max(0.0f, rowWidth);
			float usedShare = Math.Clamp(smoothedFrameMilliseconds / BudgetMilliseconds, 0.0f, 1.0f);
			Color barColor = usedShare > 0.90f
				? new Color(0.88f, 0.36f, 0.36f, 1.0f)
				: (usedShare > 0.65f ? new Color(0.92f, 0.70f, 0.33f, 1.0f) : new Color(0.30f, 0.76f, 0.48f, 1.0f));
			UiRect barRect = new UiRect(rowLeft, rowTop, barWidth, MathF.Max(BarHeight, 6.0f));
			ui.Rectangle(barRect, ui.Theme.InputColor);
			ui.Rectangle(new UiRect(rowLeft, rowTop, barWidth * usedShare, barRect.Height), barColor);
			ui.Border(barRect, ui.Theme.DividerColor, 1.0f);

			// THE RESET: the peak is a property of a session, so the one thing a person
			// wants to do with it is start it again.
			UiRect resetBounds = new UiRect(
				rowLeft,
				content.Top + content.Height - ResetButtonBottomInset,
				MathF.Max(ResetButtonWidth, 72.0f),
				MathF.Max(ResetButtonHeight, 22.0f));
			if (resetBounds.Top > barRect.Bottom + 6.0f && ui.ButtonControl(ResetButtonId, resetBounds, ResetLabel, font))
			{
				peakFrameMilliseconds = smoothedFrameMilliseconds;
			}
		}

		/// <summary>Samples the engine clock once per drawn frame.</summary>
		private void SampleFrame()
		{
			++sampledFrameCount;

			float frameMilliseconds = Time.UnscaledDeltaTime * 1000.0f;
			if (frameMilliseconds <= 0.0f || frameMilliseconds >= 1000.0f)
			{
				// The first frame (the clock has not ticked yet) and a stalled frame
				// are not samples of a frame's cost; keeping them would make the panel
				// report a number that describes nothing.
				return;
			}

			if (!hasSample)
			{
				hasSample = true;
				smoothedFrameMilliseconds = frameMilliseconds;
				peakFrameMilliseconds = frameMilliseconds;
				return;
			}

			smoothedFrameMilliseconds += (frameMilliseconds - smoothedFrameMilliseconds) * SmoothingFactor;
			if (frameMilliseconds > peakFrameMilliseconds)
			{
				peakFrameMilliseconds = frameMilliseconds;
			}
		}

		/// <summary>One "caption ... value" row; the caption on the left, the value on the right.</summary>
		private static void DrawRow(
			IMGUIUtility ui,
			Font? font,
			float left,
			float top,
			float width,
			string caption,
			string value,
			Color captionColor,
			Color valueColor)
		{
			ui.Label(font, caption, new Vector2(left, top), captionColor);

			float valueWidth = EstimateTextWidth(value);
			ui.Label(font, value, new Vector2(left + MathF.Max(0.0f, width - valueWidth), top), valueColor);
		}

		/// <summary>
		/// A conservative width estimate for right-aligning a short value, so this
		/// panel does not need the font's glyph metrics (which would make it depend on
		/// a font being loaded: a panel must draw without one).
		/// </summary>
		private static float EstimateTextWidth(string text)
		{
			return string.IsNullOrEmpty(text) ? 0.0f : text.Length * 7.0f;
		}

		private static string FormatMilliseconds(float milliseconds)
		{
			return milliseconds.ToString("F2", CultureInfo.InvariantCulture) + MillisecondsSuffix;
		}

		private string FormatFrameRate()
		{
			if (!hasSample || smoothedFrameMilliseconds <= 0.0001f)
			{
				return Placeholder;
			}

			return (1000.0f / smoothedFrameMilliseconds).ToString("F1", CultureInfo.InvariantCulture);
		}

		private static string FormatFixedStep()
		{
			if (!Time.IsFixedTimeStep)
			{
				return FixedStepOff;
			}

			return (Time.FixedDeltaTime * 1000.0f).ToString("F2", CultureInfo.InvariantCulture) + MillisecondsSuffix;
		}

		private static string ReadString(string key) =>
			EngineConfiguration.GetString(EngineConfiguration.ProfilerFileName, key);

		private static float ReadFloat(string key) =>
			EngineConfiguration.GetFloat(EngineConfiguration.ProfilerFileName, key);
	}
}