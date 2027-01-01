using System;
using System.Collections.Generic;
using System.Numerics;

using VspEngine;
using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor;

/// <summary>Bounded, thread-safe collection of managed diagnostics with searchable severity filters.</summary>
public sealed class ConsoleWindow : EditorDockWindow, IDisposable
{
	private const int k_iCapacity = 1000;
	private readonly object m_pLock = new object();
	private readonly Queue<ConsoleEntry> m_vEntries = new Queue<ConsoleEntry>();
	private readonly List<ConsoleEntry> m_vVisible = new List<ConsoleEntry>();
	private string m_sSearch = string.Empty;
	private float m_fScroll;
	private int m_iFilter;
	private int m_iWarningCount;
	private int m_iErrorCount;
	private bool m_bFollow = true;
	private bool m_bDisposed;

	public ConsoleWindow() : base("Console", default) => Debug.MessageLogged += Receive;

	public void Dispose()
	{
		if (m_bDisposed) return;
		m_bDisposed = true;
		Debug.MessageLogged -= Receive;
	}

	internal Color? GetTabBadgeColor()
	{
		lock (m_pLock)
		{
			if (m_iErrorCount > 0) return EditorColors.AccentStop;
			if (m_iWarningCount > 0) return EditorColors.AccentPause;
			return null;
		}
	}

	private void Receive(LogSeverity eSeverity, string sMessage)
	{
		lock (m_pLock)
		{
			if (m_vEntries.Count == k_iCapacity)
			{
				ConsoleEntry pRemoved = m_vEntries.Dequeue();
				if (pRemoved.Severity == LogSeverity.Warning) --m_iWarningCount;
				else if (pRemoved.Severity == LogSeverity.Error) --m_iErrorCount;
			}
			m_vEntries.Enqueue(new ConsoleEntry(DateTime.Now.ToString("HH:mm:ss"), eSeverity, sMessage.ReplaceLineEndings(" ")));
			if (eSeverity == LogSeverity.Warning) ++m_iWarningCount;
			else if (eSeverity == LogSeverity.Error) ++m_iErrorCount;
		}
	}

	protected override void OnGUI()
	{
		UiRect pArea = ContentBounds;
		if (pArea.Width <= 16.0f || pArea.Height <= 16.0f) return;

		if (EditorWidgets.IconButton(Ui, 16000, new UiRect(pArea.Left, pArea.Top, 64, 24), EditorIcon.Clear, "Clear", Font))
		{
			lock (m_pLock)
			{
				m_vEntries.Clear();
				m_iWarningCount = 0;
				m_iErrorCount = 0;
			}
		}

		if (EditorWidgets.IconButton(Ui, 16001, new UiRect(pArea.Left + 68, pArea.Top, 78, 24),
			EditorIcon.Play, m_bFollow ? "Follow" : "Paused", Font, true, m_bFollow, EditorColors.SelectionTint, EditorColors.Accent))
		{
			m_bFollow = !m_bFollow;
		}

		int iWarnCount;
		int iErrCount;
		lock (m_pLock)
		{
			iWarnCount = m_iWarningCount;
			iErrCount = m_iErrorCount;
		}
		EditorIcon eFilterIcon = m_iFilter == 0 ? EditorIcon.Info : (m_iFilter == 1 ? EditorIcon.Warning : EditorIcon.Error);
		string sFilterLabel = m_iFilter == 0 ? "All" : (m_iFilter == 1 ? $"Warn ({iWarnCount})" : $"Error ({iErrCount})");
		Color? pFilterTint = m_iFilter == 2 ? EditorColors.AccentStopSurface : (m_iFilter == 1 ? EditorColors.AccentPauseSurface : null);
		Color? pFilterBorder = m_iFilter == 2 ? EditorColors.AccentStop : (m_iFilter == 1 ? EditorColors.AccentPause : null);
		if (EditorWidgets.IconButton(Ui, 16002, new UiRect(pArea.Left + 150, pArea.Top, 94, 24),
			eFilterIcon, sFilterLabel, Font, true, m_iFilter != 0, pFilterTint, pFilterBorder))
		{
			m_iFilter = (m_iFilter + 1) % 3;
		}

		EditorWidgets.SearchField(Ui, 16003, 16004,
			new UiRect(pArea.Left + 250, pArea.Top, Math.Max(0, pArea.Width - 250), 24),
			ref m_sSearch, Font, "Filter managed logs");

		pArea = new UiRect(pArea.Left, pArea.Top + 30, pArea.Width, Math.Max(0, pArea.Height - 30));
		Ui.Rectangle(pArea, EditorColors.InputBackground);
		Ui.Border(pArea, EditorColors.Border, 1.0f);

		m_vVisible.Clear();
		lock (m_pLock)
			foreach (ConsoleEntry pEntry in m_vEntries)
				if ((m_iFilter == 0 || pEntry.Severity >= (m_iFilter == 1 ? LogSeverity.Warning : LogSeverity.Error)) && pEntry.Message.Contains(m_sSearch, StringComparison.OrdinalIgnoreCase)) m_vVisible.Add(pEntry);

		float fRowHeight = 24.0f;
		float fContentHeight = m_vVisible.Count * fRowHeight;
		float fMaximum = Math.Max(0, fContentHeight - pArea.Height);
		if (pArea.Contains(Ui.FrameInput.MousePosition) && Ui.FrameInput.ScrollDelta.Y != 0)
		{
			m_bFollow = false;
			m_fScroll -= Ui.FrameInput.ScrollDelta.Y * 72;
		}
		m_fScroll = m_bFollow ? fMaximum : Math.Clamp(m_fScroll, 0, fMaximum);

		bool bHasScrollbar = fContentHeight > pArea.Height + 0.5f;
		float fRowWidth = bHasScrollbar ? MathF.Max(20.0f, pArea.Width - 12.0f) : pArea.Width;

		Ui.DrawList?.PushClip(pArea);
		for (int iRow = Math.Max(0, (int)(m_fScroll / fRowHeight)); iRow < m_vVisible.Count && iRow * fRowHeight - m_fScroll < pArea.Height; ++iRow)
		{
			ConsoleEntry pEntry = m_vVisible[iRow];
			float fTop = pArea.Top + iRow * fRowHeight - m_fScroll;
			UiRect pRowRect = new UiRect(pArea.Left, fTop, fRowWidth, fRowHeight);
			if (iRow % 2 == 0) Ui.Rectangle(pRowRect, EditorColors.TitleBackground);
			EditorIcon eSeverityIcon = pEntry.Severity == LogSeverity.Error ? EditorIcon.Error : (pEntry.Severity == LogSeverity.Warning ? EditorIcon.Warning : EditorIcon.Info);
			Color pColor = pEntry.Severity == LogSeverity.Error ? EditorColors.AccentStop : pEntry.Severity == LogSeverity.Warning ? EditorColors.AccentPause : EditorColors.TextDim;

			EditorIcons.Draw(Ui, eSeverityIcon, new UiRect(pArea.Left + 8, fTop + 6, 12, 12), pColor);
			if (Font != null && Font.IsValid)
			{
				float fTextY = fTop + MathF.Max(0.0f, (fRowHeight - Font.LineHeight) * 0.5f);
				Ui.Label(Font, pEntry.Time, new Vector2(pArea.Left + 26, fTextY), EditorColors.TextFaint);
				Ui.Label(Font, pEntry.Severity.ToString(), new Vector2(pArea.Left + 94, fTextY), pColor);
				float fMsgX = pArea.Left + 168;
				string sMsg = IMGUIUtility.Ellipsize(Font, pEntry.Message, MathF.Max(0.0f, fRowWidth - 176));
				Ui.Label(Font, sMsg, new Vector2(fMsgX, fTextY), pEntry.Severity == LogSeverity.Error ? EditorColors.TextBright : EditorColors.Text);
			}
		}
		Ui.DrawList?.PopClip();

		if (m_vVisible.Count == 0)
		{
			Ui.Label(Font, "Managed logs appear here. Use filters to narrow the list.", pArea.Min + new Vector2(10, 10), EditorColors.TextDim);
		}
		else if (bHasScrollbar && fMaximum > 0.0f)
		{
			float fFraction = m_fScroll / fMaximum;
			if (Ui.ScrollbarControl(16005, new UiRect(pArea.Right - 10, pArea.Top, 10, pArea.Height), ref fFraction, pArea.Height / MathF.Max(1.0f, fContentHeight)))
			{
				m_bFollow = false;
				m_fScroll = fFraction * fMaximum;
			}
		}
	}

	private readonly record struct ConsoleEntry(string Time, LogSeverity Severity, string Message);
}
