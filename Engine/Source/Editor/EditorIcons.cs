using System;
using System.Numerics;

using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor
{
	/// <summary>
	/// Crisp procedural vector icons rendered directly through the engine's immediate-mode
	/// triangle and quad primitives so every icon stays sharp at any scale without missing font glyphs.
	/// </summary>
	internal static class EditorIcons
	{
		public static void Draw(IMGUIUtility pUi, EditorIcon eIcon, UiRect pBounds, Color? pOverrideColor = null)
		{
			if (!pUi.IsFrameOpen || eIcon == EditorIcon.None || pBounds.Width <= 2.0f || pBounds.Height <= 2.0f)
			{
				return;
			}

			float fSize = MathF.Min(pBounds.Width, pBounds.Height);
			float fLeft = pBounds.Left + ((pBounds.Width - fSize) * 0.5f);
			float fTop = pBounds.Top + ((pBounds.Height - fSize) * 0.5f);
			UiRect pSquare = new UiRect(fLeft, fTop, fSize, fSize);
			Color pColor = pOverrideColor ?? EditorColors.ForIcon(eIcon);

			switch (eIcon)
			{
				case EditorIcon.Play:
					DrawPlay(pUi, pSquare, pColor);
					break;
				case EditorIcon.Pause:
					DrawPause(pUi, pSquare, pColor);
					break;
				case EditorIcon.Stop:
					DrawStop(pUi, pSquare, pColor);
					break;
				case EditorIcon.Step:
					DrawStep(pUi, pSquare, pColor);
					break;
				case EditorIcon.Save:
					DrawSave(pUi, pSquare, pColor);
					break;
				case EditorIcon.Create:
					DrawCreate(pUi, pSquare, pColor);
					break;
				case EditorIcon.Hierarchy:
					DrawHierarchy(pUi, pSquare, pColor);
					break;
				case EditorIcon.Inspector:
					DrawInspector(pUi, pSquare, pColor);
					break;
				case EditorIcon.Project:
				case EditorIcon.Folder:
					DrawFolder(pUi, pSquare, pColor);
					break;
				case EditorIcon.Console:
					DrawConsole(pUi, pSquare, pColor);
					break;
				case EditorIcon.Profiler:
					DrawProfiler(pUi, pSquare, pColor);
					break;
				case EditorIcon.Scene:
				case EditorIcon.Mesh:
					DrawCube(pUi, pSquare, pColor);
					break;
				case EditorIcon.Game:
					DrawGame(pUi, pSquare, pColor);
					break;
				case EditorIcon.Camera:
					DrawCamera(pUi, pSquare, pColor);
					break;
				case EditorIcon.Light:
					DrawLight(pUi, pSquare, pColor);
					break;
				case EditorIcon.EmptyObject:
					DrawEmptyObject(pUi, pSquare, pColor);
					break;
				case EditorIcon.Script:
					DrawScript(pUi, pSquare, pColor);
					break;
				case EditorIcon.Physics:
					DrawPhysics(pUi, pSquare, pColor);
					break;
				case EditorIcon.Transform:
					DrawTransform(pUi, pSquare, pColor);
					break;
				case EditorIcon.Material:
					DrawMaterial(pUi, pSquare, pColor);
					break;
				case EditorIcon.FileText:
				case EditorIcon.FileConfig:
					DrawDocument(pUi, pSquare, pColor, eIcon == EditorIcon.FileConfig);
					break;
				case EditorIcon.FileShader:
					DrawShader(pUi, pSquare, pColor);
					break;
				case EditorIcon.FileScene:
					DrawCube(pUi, pSquare, pColor);
					break;
				case EditorIcon.Search:
					DrawSearch(pUi, pSquare, pColor);
					break;
				case EditorIcon.Refresh:
					DrawRefresh(pUi, pSquare, pColor);
					break;
				case EditorIcon.Trash:
					DrawTrash(pUi, pSquare, pColor);
					break;
				case EditorIcon.Clear:
					DrawClear(pUi, pSquare, pColor);
					break;
				case EditorIcon.Frame:
					DrawFrame(pUi, pSquare, pColor);
					break;
				case EditorIcon.Maximize:
					DrawMaximize(pUi, pSquare, pColor);
					break;
				case EditorIcon.Restore:
					DrawRestore(pUi, pSquare, pColor);
					break;
				case EditorIcon.Perspective:
					DrawPerspective(pUi, pSquare, pColor);
					break;
				case EditorIcon.Orthographic:
					DrawOrthographic(pUi, pSquare, pColor);
					break;
				case EditorIcon.Info:
					DrawInfo(pUi, pSquare, pColor);
					break;
				case EditorIcon.Warning:
					DrawWarning(pUi, pSquare, pColor);
					break;
				case EditorIcon.Error:
					DrawError(pUi, pSquare, pColor);
					break;
			}
		}

		private static Vector2 Pt(UiRect pBox, float fU, float fV) =>
			new Vector2(pBox.Left + pBox.Width * fU, pBox.Top + pBox.Height * fV);

		private static UiRect Sub(UiRect pBox, float fU, float fV, float fW, float fH) =>
			new UiRect(pBox.Left + pBox.Width * fU, pBox.Top + pBox.Height * fV, pBox.Width * fW, pBox.Height * fH);

		private static void DrawPlay(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			pUi.Triangle(Pt(pBox, 0.24f, 0.16f), Pt(pBox, 0.86f, 0.50f), Pt(pBox, 0.24f, 0.84f), pColor);
		}

		private static void DrawPause(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			pUi.Rectangle(Sub(pBox, 0.20f, 0.18f, 0.22f, 0.64f), pColor);
			pUi.Rectangle(Sub(pBox, 0.58f, 0.18f, 0.22f, 0.64f), pColor);
		}

		private static void DrawStop(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			pUi.Rectangle(Sub(pBox, 0.22f, 0.22f, 0.56f, 0.56f), pColor);
		}

		private static void DrawStep(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			pUi.Triangle(Pt(pBox, 0.15f, 0.20f), Pt(pBox, 0.62f, 0.50f), Pt(pBox, 0.15f, 0.80f), pColor);
			pUi.Rectangle(Sub(pBox, 0.68f, 0.20f, 0.16f, 0.60f), pColor);
		}

		private static void DrawSave(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			ReadOnlySpan<Vector2> vBody = stackalloc Vector2[]
			{
				Pt(pBox, 0.14f, 0.14f),
				Pt(pBox, 0.72f, 0.14f),
				Pt(pBox, 0.86f, 0.28f),
				Pt(pBox, 0.86f, 0.86f),
				Pt(pBox, 0.14f, 0.86f),
			};
			pUi.Polygon(vBody, pColor);
			pUi.Rectangle(Sub(pBox, 0.27f, 0.18f, 0.36f, 0.24f), EditorColors.InputBackground);
			pUi.Rectangle(Sub(pBox, 0.25f, 0.54f, 0.50f, 0.28f), EditorColors.Mix(pColor, EditorColors.TextBright, 0.55f));
		}

		private static void DrawCreate(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			float fStroke = MathF.Max(1.6f, pBox.Width * 0.14f);
			Vector2 vCenter = pBox.Center;
			pUi.Line(new Vector2(pBox.Left + pBox.Width * 0.18f, vCenter.Y), new Vector2(pBox.Right - pBox.Width * 0.18f, vCenter.Y), fStroke, pColor);
			pUi.Line(new Vector2(vCenter.X, pBox.Top + pBox.Height * 0.18f), new Vector2(vCenter.X, pBox.Bottom - pBox.Height * 0.18f), fStroke, pColor);
		}

		private static void DrawHierarchy(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			Color pBranch = EditorColors.Mix(pColor, EditorColors.TextDim, 0.35f);
			pUi.Rectangle(Sub(pBox, 0.14f, 0.14f, 0.28f, 0.24f), pColor);
			pUi.Rectangle(Sub(pBox, 0.24f, 0.38f, 0.08f, 0.42f), pBranch);
			pUi.Rectangle(Sub(pBox, 0.24f, 0.52f, 0.26f, 0.08f), pBranch);
			pUi.Rectangle(Sub(pBox, 0.24f, 0.74f, 0.26f, 0.08f), pBranch);
			pUi.Rectangle(Sub(pBox, 0.50f, 0.45f, 0.36f, 0.18f), pColor);
			pUi.Rectangle(Sub(pBox, 0.50f, 0.69f, 0.36f, 0.18f), pColor);
		}

		private static void DrawInspector(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			Color pTrack = EditorColors.Mix(pColor, EditorColors.TextDim, 0.45f);
			pUi.Rectangle(Sub(pBox, 0.14f, 0.24f, 0.72f, 0.10f), pTrack);
			pUi.Rectangle(Sub(pBox, 0.14f, 0.46f, 0.72f, 0.10f), pTrack);
			pUi.Rectangle(Sub(pBox, 0.14f, 0.68f, 0.72f, 0.10f), pTrack);
			pUi.Rectangle(Sub(pBox, 0.26f, 0.17f, 0.18f, 0.24f), pColor);
			pUi.Rectangle(Sub(pBox, 0.56f, 0.39f, 0.18f, 0.24f), pColor);
			pUi.Rectangle(Sub(pBox, 0.34f, 0.61f, 0.18f, 0.24f), pColor);
		}

		private static void DrawFolder(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			Color pBack = EditorColors.Mix(pColor, EditorColors.WindowBackground, 0.28f);
			pUi.Rectangle(Sub(pBox, 0.10f, 0.20f, 0.36f, 0.18f), pBack);
			pUi.Rectangle(Sub(pBox, 0.10f, 0.32f, 0.80f, 0.50f), pBack);
			pUi.Rectangle(Sub(pBox, 0.10f, 0.40f, 0.80f, 0.42f), pColor);
		}

		private static void DrawConsole(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			UiRect pFrame = Sub(pBox, 0.10f, 0.16f, 0.80f, 0.68f);
			pUi.Rectangle(pFrame, EditorColors.InputBackground);
			pUi.Border(pFrame, pColor, MathF.Max(1.0f, pBox.Width * 0.08f));
			float fStroke = MathF.Max(1.3f, pBox.Width * 0.10f);
			pUi.Line(Pt(pBox, 0.24f, 0.35f), Pt(pBox, 0.44f, 0.50f), fStroke, pColor);
			pUi.Line(Pt(pBox, 0.44f, 0.50f), Pt(pBox, 0.24f, 0.65f), fStroke, pColor);
			pUi.Rectangle(Sub(pBox, 0.50f, 0.60f, 0.24f, 0.09f), pColor);
		}

		private static void DrawProfiler(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			float fStroke = MathF.Max(1.4f, pBox.Width * 0.10f);
			pUi.Line(Pt(pBox, 0.08f, 0.56f), Pt(pBox, 0.26f, 0.56f), fStroke, pColor);
			pUi.Line(Pt(pBox, 0.26f, 0.56f), Pt(pBox, 0.40f, 0.20f), fStroke, pColor);
			pUi.Line(Pt(pBox, 0.40f, 0.20f), Pt(pBox, 0.56f, 0.80f), fStroke, pColor);
			pUi.Line(Pt(pBox, 0.56f, 0.80f), Pt(pBox, 0.70f, 0.42f), fStroke, pColor);
			pUi.Line(Pt(pBox, 0.70f, 0.42f), Pt(pBox, 0.80f, 0.56f), fStroke, pColor);
			pUi.Line(Pt(pBox, 0.80f, 0.56f), Pt(pBox, 0.92f, 0.56f), fStroke, pColor);
		}

		private static void DrawCube(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			Color pTop = EditorColors.Mix(pColor, EditorColors.TextBright, 0.30f);
			Color pLeft = pColor;
			Color pRight = EditorColors.Mix(pColor, EditorColors.WindowBackground, 0.32f);
			Vector2 vTop = Pt(pBox, 0.50f, 0.12f);
			Vector2 vMid = Pt(pBox, 0.50f, 0.50f);
			Vector2 vBot = Pt(pBox, 0.50f, 0.88f);
			Vector2 vTL = Pt(pBox, 0.16f, 0.31f);
			Vector2 vTR = Pt(pBox, 0.84f, 0.31f);
			Vector2 vBL = Pt(pBox, 0.16f, 0.69f);
			Vector2 vBR = Pt(pBox, 0.84f, 0.69f);
			ReadOnlySpan<Vector2> vTopFace = stackalloc Vector2[] { vTop, vTR, vMid, vTL };
			ReadOnlySpan<Vector2> vLeftFace = stackalloc Vector2[] { vTL, vMid, vBot, vBL };
			ReadOnlySpan<Vector2> vRightFace = stackalloc Vector2[] { vMid, vTR, vBR, vBot };
			pUi.Polygon(vTopFace, pTop);
			pUi.Polygon(vLeftFace, pLeft);
			pUi.Polygon(vRightFace, pRight);
		}

		private static void DrawGame(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			UiRect pFrame = Sub(pBox, 0.10f, 0.18f, 0.80f, 0.64f);
			pUi.Rectangle(pFrame, EditorColors.InputBackground);
			pUi.Border(pFrame, pColor, MathF.Max(1.0f, pBox.Width * 0.08f));
			pUi.Triangle(Pt(pBox, 0.40f, 0.33f), Pt(pBox, 0.68f, 0.50f), Pt(pBox, 0.40f, 0.67f), pColor);
		}

		private static void DrawCamera(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			pUi.Rectangle(Sub(pBox, 0.12f, 0.30f, 0.50f, 0.42f), pColor);
			pUi.Circle(Pt(pBox, 0.25f, 0.24f), pBox.Width * 0.11f, pColor, 8);
			pUi.Circle(Pt(pBox, 0.47f, 0.24f), pBox.Width * 0.11f, pColor, 8);
			ReadOnlySpan<Vector2> vLens = stackalloc Vector2[]
			{
				Pt(pBox, 0.62f, 0.42f),
				Pt(pBox, 0.88f, 0.30f),
				Pt(pBox, 0.88f, 0.72f),
				Pt(pBox, 0.62f, 0.60f),
			};
			pUi.Polygon(vLens, EditorColors.Mix(pColor, EditorColors.TextBright, 0.20f));
		}

		private static void DrawLight(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			Vector2 vCenter = pBox.Center;
			pUi.Circle(vCenter, pBox.Width * 0.21f, pColor, 10);
			float fStroke = MathF.Max(1.2f, pBox.Width * 0.09f);
			float fInner = pBox.Width * 0.29f;
			float fOuter = pBox.Width * 0.44f;
			for (int iRay = 0; iRay < 8; ++iRay)
			{
				float fAngle = iRay * (MathF.PI * 0.25f);
				Vector2 vDir = new Vector2(MathF.Cos(fAngle), MathF.Sin(fAngle));
				pUi.Line(vCenter + (vDir * fInner), vCenter + (vDir * fOuter), fStroke, pColor);
			}
		}

		private static void DrawEmptyObject(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			UiRect pFrame = Sub(pBox, 0.20f, 0.20f, 0.60f, 0.60f);
			pUi.Border(pFrame, pColor, MathF.Max(1.0f, pBox.Width * 0.08f));
			pUi.Rectangle(Sub(pBox, 0.42f, 0.42f, 0.16f, 0.16f), pColor);
		}

		private static void DrawScript(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			DrawDocument(pUi, pBox, pColor, false);
			float fStroke = MathF.Max(1.2f, pBox.Width * 0.09f);
			pUi.Line(Pt(pBox, 0.36f, 0.50f), Pt(pBox, 0.27f, 0.60f), fStroke, EditorColors.InputBackground);
			pUi.Line(Pt(pBox, 0.27f, 0.60f), Pt(pBox, 0.36f, 0.70f), fStroke, EditorColors.InputBackground);
			pUi.Line(Pt(pBox, 0.64f, 0.50f), Pt(pBox, 0.73f, 0.60f), fStroke, EditorColors.InputBackground);
			pUi.Line(Pt(pBox, 0.73f, 0.60f), Pt(pBox, 0.64f, 0.70f), fStroke, EditorColors.InputBackground);
		}

		private static void DrawPhysics(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			UiRect pBoxFrame = Sub(pBox, 0.16f, 0.16f, 0.68f, 0.68f);
			pUi.Border(pBoxFrame, pColor, MathF.Max(1.2f, pBox.Width * 0.09f));
			pUi.Circle(pBox.Center, pBox.Width * 0.16f, pColor, 10);
		}

		private static void DrawTransform(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			Vector2 vOrigin = Pt(pBox, 0.30f, 0.70f);
			float fStroke = MathF.Max(1.4f, pBox.Width * 0.10f);
			pUi.Line(vOrigin, Pt(pBox, 0.30f, 0.16f), fStroke, EditorColors.AxisY);
			pUi.Line(vOrigin, Pt(pBox, 0.84f, 0.70f), fStroke, EditorColors.AxisX);
			pUi.Line(vOrigin, Pt(pBox, 0.68f, 0.34f), fStroke, EditorColors.AxisZ);
			pUi.Circle(vOrigin, pBox.Width * 0.10f, EditorColors.TextBright, 8);
		}

		private static void DrawMaterial(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			Vector2 vCenter = pBox.Center;
			pUi.Circle(vCenter, pBox.Width * 0.38f, pColor, 14);
			pUi.Circle(vCenter + new Vector2(-pBox.Width * 0.12f, -pBox.Height * 0.12f), pBox.Width * 0.14f,
				EditorColors.Mix(pColor, EditorColors.TextBright, 0.55f), 10);
		}

		private static void DrawDocument(IMGUIUtility pUi, UiRect pBox, Color pColor, bool bShowLines)
		{
			ReadOnlySpan<Vector2> vPage = stackalloc Vector2[]
			{
				Pt(pBox, 0.20f, 0.12f),
				Pt(pBox, 0.62f, 0.12f),
				Pt(pBox, 0.82f, 0.32f),
				Pt(pBox, 0.82f, 0.88f),
				Pt(pBox, 0.20f, 0.88f),
			};
			pUi.Polygon(vPage, pColor);
			pUi.Triangle(Pt(pBox, 0.62f, 0.12f), Pt(pBox, 0.82f, 0.32f), Pt(pBox, 0.62f, 0.32f),
				EditorColors.Mix(pColor, EditorColors.WindowBackground, 0.45f));
			if (bShowLines)
			{
				pUi.Rectangle(Sub(pBox, 0.30f, 0.46f, 0.42f, 0.08f), EditorColors.InputBackground);
				pUi.Rectangle(Sub(pBox, 0.30f, 0.62f, 0.32f, 0.08f), EditorColors.InputBackground);
			}
		}

		private static void DrawShader(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			ReadOnlySpan<Vector2> vDiamond = stackalloc Vector2[]
			{
				Pt(pBox, 0.50f, 0.12f),
				Pt(pBox, 0.86f, 0.50f),
				Pt(pBox, 0.50f, 0.88f),
				Pt(pBox, 0.14f, 0.50f),
			};
			pUi.Polygon(vDiamond, pColor);
			pUi.Triangle(Pt(pBox, 0.50f, 0.12f), Pt(pBox, 0.86f, 0.50f), Pt(pBox, 0.50f, 0.50f),
				EditorColors.Mix(pColor, EditorColors.TextBright, 0.35f));
		}

		private static void DrawSearch(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			Vector2 vCenter = Pt(pBox, 0.42f, 0.42f);
			pUi.Ring(vCenter, pBox.Width * 0.28f, pBox.Width * 0.17f, pColor, 12);
			pUi.Line(Pt(pBox, 0.60f, 0.60f), Pt(pBox, 0.86f, 0.86f), MathF.Max(1.4f, pBox.Width * 0.12f), pColor);
		}

		private static void DrawRefresh(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			Vector2 vCenter = pBox.Center;
			float fRadius = pBox.Width * 0.32f;
			float fStroke = MathF.Max(1.3f, pBox.Width * 0.10f);
			for (int iStep = 0; iStep < 5; ++iStep)
			{
				float fA0 = -2.5f + (iStep * 0.42f);
				float fA1 = fA0 + 0.42f;
				pUi.Line(
					vCenter + new Vector2(MathF.Cos(fA0), MathF.Sin(fA0)) * fRadius,
					vCenter + new Vector2(MathF.Cos(fA1), MathF.Sin(fA1)) * fRadius,
					fStroke, pColor);
			}
			for (int iStep = 0; iStep < 5; ++iStep)
			{
				float fA0 = 0.65f + (iStep * 0.42f);
				float fA1 = fA0 + 0.42f;
				pUi.Line(
					vCenter + new Vector2(MathF.Cos(fA0), MathF.Sin(fA0)) * fRadius,
					vCenter + new Vector2(MathF.Cos(fA1), MathF.Sin(fA1)) * fRadius,
					fStroke, pColor);
			}
			pUi.Triangle(Pt(pBox, 0.72f, 0.18f), Pt(pBox, 0.88f, 0.42f), Pt(pBox, 0.60f, 0.40f), pColor);
		}

		private static void DrawTrash(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			pUi.Rectangle(Sub(pBox, 0.36f, 0.14f, 0.28f, 0.10f), pColor);
			pUi.Rectangle(Sub(pBox, 0.18f, 0.24f, 0.64f, 0.09f), pColor);
			ReadOnlySpan<Vector2> vBin = stackalloc Vector2[]
			{
				Pt(pBox, 0.24f, 0.36f),
				Pt(pBox, 0.76f, 0.36f),
				Pt(pBox, 0.70f, 0.86f),
				Pt(pBox, 0.30f, 0.86f),
			};
			pUi.Polygon(vBin, pColor);
			pUi.Rectangle(Sub(pBox, 0.38f, 0.44f, 0.08f, 0.32f), EditorColors.InputBackground);
			pUi.Rectangle(Sub(pBox, 0.54f, 0.44f, 0.08f, 0.32f), EditorColors.InputBackground);
		}

		private static void DrawClear(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			float fStroke = MathF.Max(1.3f, pBox.Width * 0.10f);
			pUi.Ring(pBox.Center, pBox.Width * 0.38f, pBox.Width * 0.27f, pColor, 12);
			pUi.Line(Pt(pBox, 0.26f, 0.74f), Pt(pBox, 0.74f, 0.26f), fStroke, pColor);
		}

		private static void DrawFrame(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			float fStroke = MathF.Max(1.3f, pBox.Width * 0.10f);
			float fArm = 0.26f;
			// Four focus brackets
			pUi.Line(Pt(pBox, 0.14f, 0.14f), Pt(pBox, 0.14f + fArm, 0.14f), fStroke, pColor);
			pUi.Line(Pt(pBox, 0.14f, 0.14f), Pt(pBox, 0.14f, 0.14f + fArm), fStroke, pColor);
			pUi.Line(Pt(pBox, 0.86f, 0.14f), Pt(pBox, 0.86f - fArm, 0.14f), fStroke, pColor);
			pUi.Line(Pt(pBox, 0.86f, 0.14f), Pt(pBox, 0.86f, 0.14f + fArm), fStroke, pColor);
			pUi.Line(Pt(pBox, 0.14f, 0.86f), Pt(pBox, 0.14f + fArm, 0.86f), fStroke, pColor);
			pUi.Line(Pt(pBox, 0.14f, 0.86f), Pt(pBox, 0.14f, 0.86f - fArm), fStroke, pColor);
			pUi.Line(Pt(pBox, 0.86f, 0.86f), Pt(pBox, 0.86f - fArm, 0.86f), fStroke, pColor);
			pUi.Line(Pt(pBox, 0.86f, 0.86f), Pt(pBox, 0.86f, 0.86f - fArm), fStroke, pColor);
			pUi.Circle(pBox.Center, pBox.Width * 0.12f, pColor, 8);
		}

		private static void DrawMaximize(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			pUi.Border(Sub(pBox, 0.16f, 0.16f, 0.68f, 0.68f), pColor, MathF.Max(1.2f, pBox.Width * 0.09f));
			pUi.Rectangle(Sub(pBox, 0.16f, 0.16f, 0.68f, 0.16f), pColor);
		}

		private static void DrawRestore(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			float fThickness = MathF.Max(1.1f, pBox.Width * 0.08f);
			pUi.Border(Sub(pBox, 0.28f, 0.14f, 0.56f, 0.56f), EditorColors.Mix(pColor, EditorColors.WindowBackground, 0.35f), fThickness);
			UiRect pFront = Sub(pBox, 0.14f, 0.30f, 0.56f, 0.56f);
			pUi.Rectangle(pFront, EditorColors.ButtonBackground);
			pUi.Border(pFront, pColor, fThickness);
		}

		private static void DrawPerspective(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			float fStroke = MathF.Max(1.2f, pBox.Width * 0.09f);
			Vector2 vTL = Pt(pBox, 0.28f, 0.22f);
			Vector2 vTR = Pt(pBox, 0.72f, 0.22f);
			Vector2 vBR = Pt(pBox, 0.88f, 0.78f);
			Vector2 vBL = Pt(pBox, 0.12f, 0.78f);
			pUi.Line(vTL, vTR, fStroke, pColor);
			pUi.Line(vTR, vBR, fStroke, pColor);
			pUi.Line(vBR, vBL, fStroke, pColor);
			pUi.Line(vBL, vTL, fStroke, pColor);
		}

		private static void DrawOrthographic(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			float fStroke = MathF.Max(1.2f, pBox.Width * 0.09f);
			pUi.Border(Sub(pBox, 0.18f, 0.18f, 0.64f, 0.64f), pColor, fStroke);
			pUi.Line(Pt(pBox, 0.50f, 0.18f), Pt(pBox, 0.50f, 0.82f), fStroke * 0.75f, pColor);
			pUi.Line(Pt(pBox, 0.18f, 0.50f), Pt(pBox, 0.82f, 0.50f), fStroke * 0.75f, pColor);
		}

		private static void DrawInfo(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			pUi.Circle(pBox.Center, pBox.Width * 0.40f, pColor, 12);
			pUi.Rectangle(Sub(pBox, 0.44f, 0.26f, 0.12f, 0.12f), EditorColors.InputBackground);
			pUi.Rectangle(Sub(pBox, 0.44f, 0.44f, 0.12f, 0.30f), EditorColors.InputBackground);
		}

		private static void DrawWarning(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			pUi.Triangle(Pt(pBox, 0.50f, 0.12f), Pt(pBox, 0.90f, 0.84f), Pt(pBox, 0.10f, 0.84f), pColor);
			pUi.Rectangle(Sub(pBox, 0.45f, 0.34f, 0.10f, 0.26f), EditorColors.InputBackground);
			pUi.Rectangle(Sub(pBox, 0.45f, 0.66f, 0.10f, 0.10f), EditorColors.InputBackground);
		}

		private static void DrawError(IMGUIUtility pUi, UiRect pBox, Color pColor)
		{
			pUi.Circle(pBox.Center, pBox.Width * 0.40f, pColor, 10);
			pUi.Cross(Sub(pBox, 0.32f, 0.32f, 0.36f, 0.36f), MathF.Max(1.4f, pBox.Width * 0.11f), EditorColors.TextBright);
		}
	}
}
