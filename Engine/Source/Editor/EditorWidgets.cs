using System;
using System.Numerics;

using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor
{
	/// <summary>
	/// Styled editor controls layered over <see cref="IMGUIUtility"/> primitives and state machine.
	/// </summary>
	internal static class EditorWidgets
	{
		public static bool IconButton(
			IMGUIUtility pUi,
			int iId,
			UiRect pBounds,
			EditorIcon eIcon,
			string sLabel,
			Font? pFont,
			bool bEnabled = true,
			bool bActive = false,
			Color? pActiveTint = null,
			Color? pActiveBorder = null,
			Color? pIconColor = null)
		{
			bool bClicked = pUi.InteractiveRegion(iId, pBounds, bEnabled, out bool bHovered, out bool bPressed);

			Color pAccent = pActiveBorder ?? EditorColors.Accent;
			Color pFill = !bEnabled
				? EditorColors.TitleBackground
				: bPressed
					? EditorColors.ButtonPressed
					: bActive
						? (pActiveTint ?? EditorColors.SelectionTint)
						: (bHovered ? EditorColors.Hover : EditorColors.ButtonBackground);
			Color pBorder = !bEnabled
				? EditorColors.Border
				: (bActive ? pAccent : (bHovered ? EditorColors.ButtonHighlight : EditorColors.ControlBorder));

			pUi.Rectangle(pBounds, pFill);
			pUi.Border(pBounds, pBorder, 1.0f);

			if (bEnabled && !bPressed && pBounds.Width > 4.0f)
			{
				Color pTopEdge = bActive ? EditorColors.WithAlpha(pAccent, 0.65f) : EditorColors.WithAlpha(EditorColors.TextBright, 0.06f);
				pUi.Rectangle(new UiRect(pBounds.Left + 1.0f, pBounds.Top + 1.0f, pBounds.Width - 2.0f, 1.0f), pTopEdge);
			}

			Color pResolvedLabel = !bEnabled
				? EditorColors.TextFaint
				: (bActive || bHovered ? EditorColors.TextBright : EditorColors.Text);
			Color pResolvedIcon = !bEnabled
				? EditorColors.TextFaint
				: (pIconColor ?? (bActive ? pAccent : EditorColors.ForIcon(eIcon)));

			bool bHasLabel = !string.IsNullOrEmpty(sLabel) && pFont != null && pFont.IsValid;
			bool bHasIcon = eIcon != EditorIcon.None;
			float fIconSize = pBounds.Width < 72.0f
				? MathF.Min(11.0f, MathF.Max(8.0f, pBounds.Height - 11.0f))
				: MathF.Min(13.0f, MathF.Max(8.0f, pBounds.Height - 10.0f));

			if (bHasIcon && bHasLabel)
			{
				float fTextWidth = IMGUIUtility.MeasureTextWidth(pFont, sLabel);
				float fGap = pBounds.Width < 72.0f ? 4.0f : 5.0f;
				float fEdgePad = pBounds.Width < 72.0f ? 3.0f : 4.0f;
				float fTotalWidth = fIconSize + fGap + fTextWidth;
				float fStartX = pBounds.Left + MathF.Max(fEdgePad, (pBounds.Width - fTotalWidth) * 0.5f);
				UiRect pIconRect = new UiRect(fStartX, pBounds.Top + ((pBounds.Height - fIconSize) * 0.5f), fIconSize, fIconSize);
				EditorIcons.Draw(pUi, eIcon, pIconRect, pResolvedIcon);

				float fTextTop = pBounds.Top + MathF.Max(0.0f, (pBounds.Height - pFont!.LineHeight) * 0.5f);
				float fLabelLeft = fStartX + fIconSize + fGap;
				float fMaxLabel = MathF.Max(0.0f, pBounds.Right - fLabelLeft - fEdgePad);
				if (fMaxLabel > 4.0f)
				{
					string sFitted = IMGUIUtility.Ellipsize(pFont, sLabel, fMaxLabel);
					pUi.Label(pFont, sFitted, new Vector2(fLabelLeft, fTextTop), pResolvedLabel);
				}
			}
			else if (bHasIcon)
			{
				UiRect pIconRect = new UiRect(
					pBounds.Left + ((pBounds.Width - fIconSize) * 0.5f),
					pBounds.Top + ((pBounds.Height - fIconSize) * 0.5f),
					fIconSize, fIconSize);
				EditorIcons.Draw(pUi, eIcon, pIconRect, pResolvedIcon);
			}
			else if (bHasLabel)
			{
				pUi.LabelCentered(pFont, sLabel, pBounds, pResolvedLabel);
			}

			return bClicked;
		}

		public static bool SearchField(
			IMGUIUtility pUi,
			int iFieldId,
			int iClearButtonId,
			UiRect pBounds,
			ref string sText,
			Font? pFont,
			string sPlaceholder)
		{
			bool bHasText = !string.IsNullOrEmpty(sText);
			float fClearSize = MathF.Min(18.0f, MathF.Max(14.0f, pBounds.Height - 4.0f));
			float fRightReserve = bHasText ? fClearSize + 4.0f : 0.0f;

			bool bSubmitted = pUi.InputFieldControl(iFieldId, pBounds, ref sText, pFont, sPlaceholder, true, 16.0f, fRightReserve);

			float fIconSize = MathF.Min(12.0f, MathF.Max(8.0f, pBounds.Height - 10.0f));
			UiRect pSearchIcon = new UiRect(
				pBounds.Left + 7.0f,
				pBounds.Top + ((pBounds.Height - fIconSize) * 0.5f),
				fIconSize, fIconSize);
			EditorIcons.Draw(pUi, EditorIcon.Search, pSearchIcon,
				pUi.FocusedId == iFieldId ? EditorColors.Accent : EditorColors.TextFaint);

			if (bHasText)
			{
				UiRect pClearRect = new UiRect(
					pBounds.Right - fClearSize - 3.0f,
					pBounds.Top + ((pBounds.Height - fClearSize) * 0.5f),
					fClearSize, fClearSize);
				if (pUi.InteractiveRegion(iClearButtonId, pClearRect, true, out bool bClearHover, out bool _))
				{
					sText = string.Empty;
				}
				if (bClearHover)
				{
					pUi.Rectangle(pClearRect, EditorColors.Hover);
				}
				pUi.Cross(pClearRect.Deflate(5.0f), 1.4f, bClearHover ? EditorColors.TextBright : EditorColors.TextDim);
			}

			return bSubmitted;
		}

		public static void DrawSplitter(IMGUIUtility pUi, UiRect pBounds, bool bVertical, bool bHighlighted)
		{
			if (pBounds.Width <= 0.0f || pBounds.Height <= 0.0f)
			{
				return;
			}

			if (bHighlighted)
			{
				UiRect pHighlight = bVertical
					? new UiRect(pBounds.Center.X - 1.0f, pBounds.Top, 2.0f, pBounds.Height)
					: new UiRect(pBounds.Left, pBounds.Center.Y - 1.0f, pBounds.Width, 2.0f);
				pUi.Rectangle(pHighlight, EditorColors.Accent);
			}

			Color pDotColor = bHighlighted ? EditorColors.TextBright : EditorColors.WithAlpha(EditorColors.ControlBorder, 0.55f);
			Vector2 vCenter = pBounds.Center;
			for (int iDot = -1; iDot <= 1; ++iDot)
			{
				Vector2 vOffset = bVertical ? new Vector2(0.0f, iDot * 6.0f) : new Vector2(iDot * 6.0f, 0.0f);
				pUi.Rectangle(new UiRect(vCenter.X + vOffset.X - 1.0f, vCenter.Y + vOffset.Y - 1.0f, 2.0f, 2.0f), pDotColor);
			}
		}

		public static void DrawBadge(IMGUIUtility pUi, Font? pFont, Vector2 vTopLeft, string sText, Color pFill, Color pBorder, Color pTextColor)
		{
			if (pFont == null || !pFont.IsValid || string.IsNullOrEmpty(sText))
			{
				return;
			}

			float fWidth = IMGUIUtility.MeasureTextWidth(pFont, sText) + 12.0f;
			float fHeight = MathF.Max(18.0f, pFont.LineHeight + 4.0f);
			UiRect pRect = new UiRect(vTopLeft.X, vTopLeft.Y, fWidth, fHeight);
			pUi.Rectangle(pRect, pFill);
			pUi.Border(pRect, pBorder, 1.0f);
			pUi.LabelCentered(pFont, sText, pRect, pTextColor);
		}
	}
}
