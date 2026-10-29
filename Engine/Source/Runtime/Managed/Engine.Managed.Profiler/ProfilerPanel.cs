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
	/// WHY IT IS A PLUGIN AND NOT ENGINE CODE. Profiling is a tool, not a feature
	/// every run needs: the editor discovers this assembly when it sits next to the
	/// executable and draws its panel when it does, and a run that carries no
	/// Profiler.dll is still a working editor. It is exactly the shape the
	/// IEditorPanel contract describes - the plugin uses the UI wrapper the editor
	/// uses, and neither the editor nor the engine references the plugin.
	///
	/// IT DECLARES NO NATIVE BINDING. Everything it reads (Time, the UI controls)
	/// is managed API; the engine's own P/Invoke stays in its single exit
	/// (Engine.Managed.dll), which is why a plugin can be dropped in beside the
	/// executable without adding a second window into engine internals.
	///
	/// Nothing here throws: a frame with no draw list draws no panel, and a control
	/// that cannot be drawn draws nothing.
	/// </summary>
	public sealed class ProfilerPanel : IEditorPanel
	{
		// The immediate-mode layer remembers a control by its id; this panel's reset
		// button owns one id of its own so it cannot collide with the editor's.
		private const int ResetButtonId = 9401;

		private const float RowHeight = 15.0f;
		private const float RowInset = 8.0f;
		private const float SmoothingFactor = 0.1f;

		// One sample of the frame clock, smoothed so a single hitch does not make the
		// readout unreadable, plus the peak since the last reset.
		private float smoothedFrameMilliseconds;
		private float peakFrameMilliseconds;
		private bool hasSample;
		private int sampledFrameCount;

		/// <summary>What the panel's title bar shows.</summary>
		public string Title => "Profiler";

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

			UiRect content = ui.PanelControl(bounds, Title, font);
			if (content.Width <= 0.0f || content.Height <= 0.0f)
			{
				return;
			}

			float rowLeft = content.Left + RowInset;
			float rowTop = content.Top + 4.0f;
			float rowWidth = MathF.Max(0.0f, content.Width - (RowInset * 2.0f));

			Color textColor = ui.Theme.TextColor;
			Color mutedColor = ui.Theme.TextMutedColor;

			DrawRow(ui, font, rowLeft, rowTop, rowWidth, "Frame", FormatMilliseconds(smoothedFrameMilliseconds), textColor, mutedColor);
			rowTop += RowHeight;
			DrawRow(ui, font, rowLeft, rowTop, rowWidth, "Peak", FormatMilliseconds(peakFrameMilliseconds), textColor, mutedColor);
			rowTop += RowHeight;
			DrawRow(ui, font, rowLeft, rowTop, rowWidth, "FPS", FormatFrameRate(), textColor, mutedColor);
			rowTop += RowHeight;
			DrawRow(ui, font, rowLeft, rowTop, rowWidth, "Frames", sampledFrameCount.ToString(CultureInfo.InvariantCulture), textColor, mutedColor);
			rowTop += RowHeight;
			DrawRow(ui, font, rowLeft, rowTop, rowWidth, "Fixed step", FormatFixedStep(), textColor, mutedColor);

			// NATIVE PROFILER DATA: the frame cost and its hottest zones are read
			// through Engine.Managed's single P/Invoke exit (ProfilerNative), so
			// this plugin still declares no native binding of its own.
			if (ProfilerNative.TryCaptureFrame(
				out double nativeFrameMilliseconds,
				out double nativeTotalProfiledMilliseconds,
				out ulong nativeFrameIndex,
				out int nativeZoneCount))
			{
				rowTop += RowHeight;
				DrawRow(ui, font, rowLeft, rowTop, rowWidth, "CPU frame",
					FormatMilliseconds((float)nativeFrameMilliseconds), textColor, mutedColor);

				int displayedZoneCount = Math.Min(nativeZoneCount, 3);
				for (int zoneIndex = 0; zoneIndex < displayedZoneCount; ++zoneIndex)
				{
					ProfilerNative.ZoneStat zone = ProfilerNative.GetZone(zoneIndex);
					if (string.IsNullOrEmpty(zone.Name))
					{
						continue;
					}
					rowTop += RowHeight;
					DrawRow(ui, font, rowLeft, rowTop, rowWidth, zone.Name,
						FormatMilliseconds((float)zone.AverageMilliseconds), textColor, mutedColor);
				}
			}
			else
			{
				rowTop += RowHeight;
				DrawRow(ui, font, rowLeft, rowTop, rowWidth, "CPU profiler", "off", textColor, mutedColor);
			}

			// THE BUDGET BAR: the share of one 60 Hz frame this frame's clock used, so
			// "16.7 ms of 16.67 ms" is read as a bar rather than as arithmetic.
			rowTop += RowHeight + 2.0f;
			float barWidth = MathF.Max(0.0f, rowWidth);
			float usedShare = Math.Clamp(smoothedFrameMilliseconds / 16.6667f, 0.0f, 1.0f);
			ui.Rectangle(new UiRect(rowLeft, rowTop, barWidth, 4.0f), ui.Theme.SurfaceColor);
			ui.Rectangle(new UiRect(rowLeft, rowTop, barWidth * usedShare, 4.0f), ui.Theme.AccentColor);

			// THE RESET: the peak is a property of a session, so the one thing a person
			// wants to do with it is start it again.
			UiRect resetBounds = new UiRect(rowLeft, content.Top + content.Height - 20.0f, 60.0f, 16.0f);
			if (resetBounds.Top > rowTop + 8.0f && ui.ButtonControl(ResetButtonId, resetBounds, "Reset", font))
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
			return milliseconds.ToString("F2", CultureInfo.InvariantCulture) + " ms";
		}

		private string FormatFrameRate()
		{
			if (!hasSample || smoothedFrameMilliseconds <= 0.0001f)
			{
				return "--";
			}

			return (1000.0f / smoothedFrameMilliseconds).ToString("F1", CultureInfo.InvariantCulture);
		}

		private static string FormatFixedStep()
		{
			if (!Time.IsFixedTimeStep)
			{
				return "off";
			}

			return (Time.FixedDeltaTime * 1000.0f).ToString("F2", CultureInfo.InvariantCulture) + " ms";
		}
	}
}