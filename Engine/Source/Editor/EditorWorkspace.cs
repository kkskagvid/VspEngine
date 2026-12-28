using System;
using System.IO;
using System.Text.Json;

using VspEngine.UI;

namespace VspEditor;

/// <summary>Workspace proportions and bounded layout calculations, independent of rendering.</summary>
internal sealed class EditorWorkspace
{
	public float LeftWidth { get; set; } = 240f;
	public float RightWidth { get; set; } = 340f;
	public float BottomHeight { get; set; } = 240f;

	public WorkspaceLayout Calculate(int iWidth, int iHeight, bool bHierarchy, bool bInspector, bool bBottom)
	{
		float fWidth = Math.Max(0, iWidth);
		float fTop = Math.Clamp(iHeight, 0, EditorColors.MenuBarHeight + EditorColors.ToolbarHeight);
		float fHeight = Math.Max(0, iHeight - fTop - EditorColors.StatusBarHeight);
		float fGap = EditorColors.PanelGap;
		// On small windows the side panels share a row above the viewport.
		if (fWidth < 860f)
		{
			float fSideHeight = bHierarchy || bInspector ? Math.Min(220f, fHeight * 0.38f) : 0;
			float fLeft = bHierarchy ? (bInspector ? fWidth * 0.42f : fWidth) : 0;
			float fRight = bInspector ? Math.Max(0, fWidth - fLeft) : 0;
			float fBottom = bBottom ? Math.Clamp(BottomHeight, 0, fHeight * 0.28f) : 0;
			return new WorkspaceLayout(
				new UiRect(0, fTop, fLeft, fSideHeight),
				new UiRect(fLeft, fTop, fRight, fSideHeight),
				new UiRect(0, fTop + fHeight - fBottom, fWidth, fBottom),
				new UiRect(0, fTop + fSideHeight + fGap, fWidth, Math.Max(0, fHeight - fSideHeight - fBottom - 2 * fGap)),
				default, default, default);
		}

		float fLeftWidth = bHierarchy ? Math.Clamp(LeftWidth, 180f, fWidth * 0.28f) : 0;
		float fRightWidth = bInspector ? Math.Clamp(RightWidth, 270f, fWidth * 0.36f) : 0;
		float fLeftGap = bHierarchy ? fGap : 0;
		float fRightGap = bInspector ? fGap : 0;
		float fMainWidth = Math.Max(0, fWidth - fRightWidth - fRightGap);
		float fBottomHeight = bBottom ? Math.Clamp(BottomHeight, Math.Min(140f, fHeight * 0.35f), Math.Max(0, fHeight * 0.55f)) : 0;
		float fUpperHeight = Math.Max(0, fHeight - fBottomHeight - (bBottom ? fGap : 0));
		return new WorkspaceLayout(
			new UiRect(0, fTop, fLeftWidth, fUpperHeight),
			new UiRect(fWidth - fRightWidth, fTop, fRightWidth, fHeight),
			new UiRect(0, fTop + fUpperHeight + (bBottom ? fGap : 0), fMainWidth, fBottomHeight),
			new UiRect(fLeftWidth + fLeftGap, fTop, Math.Max(0, fMainWidth - fLeftWidth - fLeftGap), fUpperHeight),
			new UiRect(fLeftWidth, fTop, fLeftGap, fUpperHeight),
			new UiRect(fMainWidth, fTop, fRightGap, fHeight),
			new UiRect(0, fTop + fUpperHeight, fMainWidth, bBottom ? fGap : 0));
	}

	public static EditorWorkspace Load(string sPath)
	{
		try
		{
			EditorWorkspace? pWorkspace = File.Exists(sPath) ? JsonSerializer.Deserialize<EditorWorkspace>(File.ReadAllText(sPath)) : null;
			if (pWorkspace != null && float.IsFinite(pWorkspace.LeftWidth) && float.IsFinite(pWorkspace.RightWidth) && float.IsFinite(pWorkspace.BottomHeight))
				return pWorkspace;
		}
		catch (Exception pError) when (pError is IOException or UnauthorizedAccessException or JsonException)
		{
			VspEngine.Debug.LogWarning("Workspace preferences could not be loaded. " + pError.Message);
		}
		return new EditorWorkspace();
	}

	public void Save(string sPath)
	{
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(sPath)!);
			File.WriteAllText(sPath, JsonSerializer.Serialize(this));
		}
		catch (Exception pError) when (pError is IOException or UnauthorizedAccessException)
		{
			VspEngine.Debug.LogWarning("Workspace preferences could not be saved. " + pError.Message);
		}
	}
}

internal readonly record struct WorkspaceLayout(UiRect Hierarchy, UiRect Inspector, UiRect Bottom, UiRect Viewport,
	UiRect LeftSplitter, UiRect RightSplitter, UiRect BottomSplitter);
