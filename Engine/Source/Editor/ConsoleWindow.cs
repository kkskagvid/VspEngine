using System;
using System.Collections.Generic;
using System.Numerics;

using VspEngine;
using VspEngine.Rendering;
using VspEngine.UI;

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
	private bool m_bFollow = true;
	private bool m_bDisposed;

	public ConsoleWindow() : base("Console", default) => Debug.MessageLogged += Receive;

	public void Dispose()
	{
		if (m_bDisposed) return;
		m_bDisposed = true;
		Debug.MessageLogged -= Receive;
	}

	private void Receive(LogSeverity eSeverity, string sMessage)
	{
		lock (m_pLock)
		{
			if (m_vEntries.Count == k_iCapacity) m_vEntries.Dequeue();
			m_vEntries.Enqueue(new ConsoleEntry(DateTime.Now.ToString("HH:mm:ss"), eSeverity, sMessage.ReplaceLineEndings(" ")));
		}
	}

	protected override void OnGUI()
	{
		UiRect pArea = ContentBounds;
		if (Ui.ButtonControl(16000, new UiRect(pArea.Left, pArea.Top, 54, 24), "Clear", Font))
			lock (m_pLock) m_vEntries.Clear();
		if (Ui.ButtonControl(16001, new UiRect(pArea.Left + 58, pArea.Top, 80, 24), m_bFollow ? "Follow on" : "Follow off", Font)) m_bFollow = !m_bFollow;
		if (Ui.ButtonControl(16002, new UiRect(pArea.Left + 142, pArea.Top, 84, 24), m_iFilter == 0 ? "All levels" : m_iFilter == 1 ? "Warnings" : "Errors", Font)) m_iFilter = (m_iFilter + 1) % 3;
		Ui.InputFieldControl(16003, new UiRect(pArea.Left + 232, pArea.Top, Math.Max(0, pArea.Width - 232), 24), ref m_sSearch, Font, "Filter managed logs");
		pArea = new UiRect(pArea.Left, pArea.Top + 30, pArea.Width, Math.Max(0, pArea.Height - 30));
		m_vVisible.Clear();
		lock (m_pLock)
			foreach (ConsoleEntry pEntry in m_vEntries)
				if ((m_iFilter == 0 || pEntry.Severity >= (m_iFilter == 1 ? LogSeverity.Warning : LogSeverity.Error)) && pEntry.Message.Contains(m_sSearch, StringComparison.OrdinalIgnoreCase)) m_vVisible.Add(pEntry);
		float fMaximum = Math.Max(0, m_vVisible.Count * 24 - pArea.Height);
		if (pArea.Contains(Ui.FrameInput.MousePosition) && Ui.FrameInput.ScrollDelta.Y != 0)
		{
			m_bFollow = false;
			m_fScroll -= Ui.FrameInput.ScrollDelta.Y * 72;
		}
		m_fScroll = m_bFollow ? fMaximum : Math.Clamp(m_fScroll, 0, fMaximum);
		Ui.DrawList?.PushClip(pArea);
		for (int iRow = Math.Max(0, (int)(m_fScroll / 24)); iRow < m_vVisible.Count && iRow * 24 - m_fScroll < pArea.Height; ++iRow)
		{
			ConsoleEntry pEntry = m_vVisible[iRow];
			float fTop = pArea.Top + iRow * 24 - m_fScroll;
			if (iRow % 2 == 0) Ui.Rectangle(new UiRect(pArea.Left, fTop, pArea.Width, 24), EditorColors.TitleBackground);
			Color pColor = pEntry.Severity == LogSeverity.Error ? EditorColors.FromRgb(0xEF8181) : pEntry.Severity == LogSeverity.Warning ? EditorColors.FromRgb(0xE7BE70) : EditorColors.TextDim;
			Ui.Label(Font, pEntry.Time, new Vector2(pArea.Left + 6, fTop + 4), EditorColors.TextFaint);
			Ui.Label(Font, pEntry.Severity.ToString(), new Vector2(pArea.Left + 76, fTop + 4), pColor);
			Ui.Label(Font, pEntry.Message, new Vector2(pArea.Left + 170, fTop + 4), EditorColors.Text);
		}
		Ui.DrawList?.PopClip();
		if (m_vVisible.Count == 0) Ui.Label(Font, "Managed logs appear here. Use filters to narrow the list.", pArea.Min + new Vector2(8, 12), EditorColors.TextDim);
	}

	private readonly record struct ConsoleEntry(string Time, LogSeverity Severity, string Message);
}
