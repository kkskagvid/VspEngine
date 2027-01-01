using System;
using System.Collections.Generic;
using System.Numerics;

using VspEngine;
using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor
{
	/// <summary>
	/// THE HIERARCHY, AS A WINDOW: every object the scene holds, drawn as a tree -
	/// a parent above its children, indented by its depth, expandable and
	/// collapsible, and SELECTABLE, which is what the inspector then shows.
	///
	/// WHAT IT DRAWS IS THE SCENE, REBUILT EVERY FRAME from the record the
	/// application hands it (<see cref="Scene"/>): there is no retained tree that
	/// could go stale while a game runs under it, and nothing is allocated between
	/// frames beyond the row list this window reuses.
	///
	/// THE DRAWING IS <see cref="OnGUI"/>: the base class draws the window's chrome
	/// and then calls it, so the code in it is the whole of this window's drawing.
	/// The rows are drawn with the engine's immediate-mode primitives, and the
	/// counters the editor reports (<see cref="ObjectCount"/>, <see cref="RowCount"/>,
	/// <see cref="DeepestDepth"/>) are recomputed as the rows are built and drawn -
	/// so a report can never claim a row this window did not draw.
	///
	/// Nothing throws: a window with no scene, no room or no selection draws what it
	/// can and reports zeros.
	/// </summary>
	public sealed class HierarchyWindow : EditorDockWindow
	{
		private const int SearchFieldId = 5900;
		private const int SearchClearButtonId = 5901;
		private const int ScrollbarId = 5950;

		private static readonly float ExpandMarkerSize = 11f;
		private static readonly float ScrollbarWidth = 10f;
		private static readonly float IndentPerDepth = 14f;
		private static readonly float ScrollRowsPerWheelStep = 3f;

		private readonly List<uint> sceneOrder = new List<uint>(32);
		private readonly Dictionary<uint, SceneObjectRecord> recordsByHandle = new Dictionary<uint, SceneObjectRecord>();
		private readonly Dictionary<uint, List<uint>> childrenByHandle = new Dictionary<uint, List<uint>>();
		private readonly List<uint> roots = new List<uint>(16);
		private readonly List<HierarchyRow> rows = new List<HierarchyRow>(32);
		private readonly HashSet<uint> collapsedHandles = new HashSet<uint>();
		private readonly HashSet<uint> matchedHandles = new HashSet<uint>();

		private string searchText = string.Empty;
		private float scroll;
		private UiRect treeBounds;

		internal uint HitTest(Vector2 pointer)
		{
			if (!treeBounds.Contains(pointer)) return 0;
			int index = (int)((pointer.Y - treeBounds.Top + scroll) / EditorColors.RowHeight);
			return (uint)index < rows.Count ? rows[index].Handle : 0;
		}
		private uint revealHandle;
		private readonly Stack<List<uint>> m_vChildListPool = new Stack<List<uint>>();
		private readonly HashSet<uint> m_vVisited = new HashSet<uint>();
		private readonly Stack<(uint Handle, int Depth, bool Visible)> m_vPending = new Stack<(uint, int, bool)>();

		/// <summary>Opens the window at a rectangle. The application places it.</summary>
		public HierarchyWindow(string title, UiRect initialBounds)
			: base(title, initialBounds)
		{
			Icon = EditorIcon.Hierarchy;
		}

		/// <summary>The scene as it was captured this frame; null before the first capture.</summary>
		public SceneRecord? Scene { get; set; }

		/// <summary>The object the tree has selected (0 = none). The inspector reads it.</summary>
		public uint SelectedGameObjectHandle { get; set; }

		/// <summary>Objects the scene held when the tree was last built.</summary>
		public int ObjectCount { get; private set; }

		/// <summary>Rows the tree actually drew (a collapsed parent hides its children).</summary>
		public int RowCount { get; private set; }

		/// <summary>How many levels deep the drawn rows go (0 = no parenting).</summary>
		public int DeepestDepth { get; private set; }

		/// <summary>The text the search field holds; empty means "no filtering".</summary>
		public string SearchText
		{
			get => searchText;
			set => searchText = value ?? string.Empty;
		}

		internal void ResetView()
		{
			searchText = string.Empty;
			scroll = 0;
			collapsedHandles.Clear();
			revealHandle = 0;
		}

		internal void Reveal(uint handle)
		{
			searchText = string.Empty;
			revealHandle = handle;
		}

		/// <summary>Collapses or expands every parent at once.</summary>
		public void SetAllExpanded(bool isExpanded)
		{
			collapsedHandles.Clear();
			if (isExpanded)
			{
				return;
			}

			foreach (uint handle in sceneOrder)
			{
				if (childrenByHandle.TryGetValue(handle, out List<uint>? children) && children.Count > 0)
				{
					collapsedHandles.Add(handle);
				}
			}
		}

		/// <summary>
		/// WHAT THE WINDOW SHOWS, drawn by the base class once the chrome is done.
		/// </summary>
		protected override void OnGUI()
		{
			ObjectCount = 0;
			RowCount = 0;
			DeepestDepth = 0;


			UiRect content = ContentBounds;
			if (content.Width <= 8.0f || content.Height <= 8.0f)
			{
				return;
			}

			// The search field sits above the tree, in the window's own content
			// rectangle: it is how a person finds an object in a scene of hundreds.
			UiRect searchBounds = new UiRect(content.Left, content.Top, content.Width, EditorColors.RowHeight);
			string sPreviousSearch = searchText;
			EditorWidgets.SearchField(Ui, SearchFieldId, SearchClearButtonId, searchBounds, ref searchText, Font, "Search objects");
			if (searchText != sPreviousSearch) scroll = 0;
			BuildRows();

			float rowsTop = searchBounds.Bottom + 2.0f;
			UiRect rowsArea = new UiRect(content.Left, rowsTop, content.Width, MathF.Max(0.0f, content.Bottom - rowsTop));
			treeBounds = rowsArea;
			Ui.Rectangle(rowsArea, EditorColors.PanelBackground);
			if (rowsArea.Height <= 1.0f)
			{
				return;
			}

			float contentHeight = rows.Count * EditorColors.RowHeight;
			float maximumScroll = MathF.Max(0.0f, contentHeight - rowsArea.Height);
			if (revealHandle != 0)
			{
				int index = rows.FindIndex(row => row.Handle == revealHandle);
				if (index >= 0)
				{
					float top = index * EditorColors.RowHeight;
					scroll = Math.Min(top, Math.Max(scroll, top + EditorColors.RowHeight - rowsArea.Height));
				}
				revealHandle = 0;
			}

			// THE WHEEL SCROLLS THE LIST THE POINTER IS OVER, and only that list:
			// two windows side by side must not both react to one gesture.
			if (rowsArea.Contains(Ui.FrameInput.MousePosition))
			{
				scroll -= Ui.FrameInput.ScrollDelta.Y * EditorColors.RowHeight * ScrollRowsPerWheelStep;
			}
			scroll = Math.Clamp(scroll, 0.0f, maximumScroll);

			bool hasScrollbar = contentHeight > rowsArea.Height + 0.5f;
			float rowWidth = hasScrollbar ? MathF.Max(20.0f, rowsArea.Width - ScrollbarWidth - 2.0f) : rowsArea.Width;

			Ui.DrawList?.PushClip(rowsArea);
			int iFirstRow = Math.Max(0, (int)(scroll / EditorColors.RowHeight));
			int iLastRow = Math.Min(rows.Count, (int)((scroll + rowsArea.Height) / EditorColors.RowHeight) + 1);
			for (int rowIndex = iFirstRow; rowIndex < iLastRow; ++rowIndex) DrawRow(rowsArea, rowWidth, rowIndex);
			if (rows.Count == 0) Ui.Label(Font, searchText.Length > 0 ? "No matching objects" : "The scene is empty", rowsArea.Min + new Vector2(8, 12), EditorColors.TextDim);
			Ui.DrawList?.PopClip();

			RowCount = rows.Count;

			if (hasScrollbar)
			{
				UiRect barBounds = new UiRect(rowsArea.Right - ScrollbarWidth, rowsArea.Top, ScrollbarWidth, rowsArea.Height);
				float scrollFraction = maximumScroll > 0.0f ? scroll / maximumScroll : 0.0f;
				if (Ui.ScrollbarControl(ScrollbarId, barBounds, ref scrollFraction, rowsArea.Height / MathF.Max(1.0f, contentHeight)))
				{
					scroll = scrollFraction * maximumScroll;
				}
			}
		}

		/// <summary>One row: its fill, its expand mark, its name and its click.</summary>
		private void DrawRow(UiRect rowsArea, float rowWidth, int rowIndex)
		{
			HierarchyRow row = rows[rowIndex];
			float rowTop = rowsArea.Top - scroll + (rowIndex * EditorColors.RowHeight);
			if (rowTop + EditorColors.RowHeight <= rowsArea.Top || rowTop >= rowsArea.Bottom)
			{
				return;
			}

			// A row that is half outside the list is drawn only as far as the list
			// reaches: the rectangle is the INTERSECTION, so a scrolled row cannot
			// paint over the search field above it.
			float visibleTop = MathF.Max(rowTop, rowsArea.Top);
			float visibleBottom = MathF.Min(rowTop + EditorColors.RowHeight, rowsArea.Bottom);
			UiRect rowBounds = new UiRect(rowsArea.Left, visibleTop, rowWidth, MathF.Max(0.0f, visibleBottom - visibleTop));

			bool isSelected = row.Handle == SelectedGameObjectHandle;
			bool isHovered = rowBounds.Contains(Ui.FrameInput.MousePosition);
			if (isSelected)
			{
				Ui.Rectangle(rowBounds, EditorColors.Selection);
				Ui.Rectangle(new UiRect(rowBounds.Left, rowBounds.Top, 2.0f, rowBounds.Height), EditorColors.Accent);
			}
			else if (isHovered)
			{
				Ui.Rectangle(rowBounds, EditorColors.Hover);
			}

			if (row.Depth > 0)
			{
				int iMaxGuides = Math.Min(row.Depth, 4);
				int iStartDepth = row.Depth - iMaxGuides;
				for (int iDepth = iStartDepth; iDepth < row.Depth; ++iDepth)
				{
					float fGuideX = rowsArea.Left + 6.0f + (iDepth * IndentPerDepth) + (ExpandMarkerSize * 0.5f);
					if (fGuideX >= rowBounds.Right - 6.0f) break;
					Ui.Rectangle(new UiRect(fGuideX, rowBounds.Top, 1.0f, rowBounds.Height), EditorColors.SubtleDivider);
				}
			}

			float indent = 6.0f + (row.Depth * IndentPerDepth);
			float labelLeft = rowsArea.Left + indent;

			if (row.HasChildren)
			{
				UiRect markerBounds = new UiRect(
					labelLeft,
					rowTop + ((EditorColors.RowHeight - ExpandMarkerSize) * 0.5f),
					ExpandMarkerSize,
					ExpandMarkerSize);

				// THE EXPAND MARK IS ITS OWN TARGET: pressing it changes the tree
				// rather than the selection, which is what every tree does and what a
				// person's hand expects.
				if (Ui.FrameInput.WasMouseButtonPressed && markerBounds.Contains(Ui.FrameInput.MousePosition))
				{
					if (row.IsExpanded)
					{
						collapsedHandles.Add(row.Handle);
					}
					else
					{
						collapsedHandles.Remove(row.Handle);
					}
					return;
				}

				DrawExpandMark(markerBounds, row.IsExpanded);
			}

			labelLeft += ExpandMarkerSize + 4.0f;

			EditorIcon eObjectIcon = ResolveObjectIcon(row.Handle);
			UiRect pIconBounds = new UiRect(labelLeft, rowTop + ((EditorColors.RowHeight - 12.0f) * 0.5f), 12.0f, 12.0f);
			Color pIconColor = row.IsActive ? EditorColors.ForIcon(eObjectIcon) : EditorColors.TextFaint;
			EditorIcons.Draw(Ui, eObjectIcon, pIconBounds, pIconColor);
			labelLeft += 17.0f;

			string label = NameOf(row.Handle);
			Color labelColor = row.IsActive ? (isSelected ? EditorColors.TextBright : EditorColors.Text) : EditorColors.TextFaint;
			if (Font != null && Font.IsValid)
			{
				float fMaxLabelWidth = MathF.Max(0.0f, rowBounds.Right - labelLeft - 6.0f);
				float fTextTop = rowTop + MathF.Max(0.0f, (EditorColors.RowHeight - Font.LineHeight) * 0.5f);
				Ui.Label(Font, IMGUIUtility.Ellipsize(Font, label, fMaxLabelWidth), new Vector2(labelLeft, fTextTop), labelColor);
			}

			if (Ui.FrameInput.WasMouseButtonPressed && rowBounds.Contains(Ui.FrameInput.MousePosition))
			{
				SelectedGameObjectHandle = row.Handle;
			}
		}

		/// <summary>A vector triangle pointing down when expanded and right when collapsed.</summary>
		private void DrawExpandMark(UiRect bounds, bool isExpanded)
		{
			Ui.Chevron(bounds, isExpanded, EditorColors.TextDim);
		}

		private EditorIcon ResolveObjectIcon(uint uHandle)
		{
			if (!recordsByHandle.TryGetValue(uHandle, out SceneObjectRecord? pRecord))
			{
				return EditorIcon.EmptyObject;
			}

			bool bHasMesh = false;
			bool bHasScript = false;
			bool bHasPhysics = false;
			for (int iIndex = 0; iIndex < pRecord.Components.Count; ++iIndex)
			{
				string sType = pRecord.Components[iIndex].ComponentType;
				if (sType == SceneComponentRecord.CameraType) return EditorIcon.Camera;
				if (sType == SceneComponentRecord.DirectionalLightType) return EditorIcon.Light;
				if (sType == SceneComponentRecord.MeshFilterType || sType == SceneComponentRecord.MeshRendererType) bHasMesh = true;
				else if (sType == SceneComponentRecord.ScriptType) bHasScript = true;
				else if (sType == SceneComponentRecord.BoxColliderType || sType == SceneComponentRecord.SphereColliderType || sType == SceneComponentRecord.RigidbodyType) bHasPhysics = true;
			}
			if (bHasMesh) return EditorIcon.Mesh;
			if (bHasPhysics) return EditorIcon.Physics;
			if (bHasScript) return EditorIcon.Script;
			return EditorIcon.EmptyObject;
		}

		/// <summary>The name a handle is shown by, or a marker for a record without one.</summary>
		private string NameOf(uint handle) =>
			recordsByHandle.TryGetValue(handle, out SceneObjectRecord? record) && record.Name.Length > 0
				? record.Name
				: "(unnamed)";

		// -----------------------------------------------------------------
		// Building the tree
		// -----------------------------------------------------------------

		/// <summary>
		/// REBUILDS THE TREE from the frame's scene: the objects, the parent links and
		/// the rows a person sees once the collapsed parents and the search are
		/// applied. It runs BEFORE anything is drawn, so the rows that are counted are
		/// the rows that are drawn.
		/// </summary>
		private void BuildRows()
		{
			rows.Clear();
			roots.Clear();
			sceneOrder.Clear();
			recordsByHandle.Clear();
			foreach (List<uint> vChildren in childrenByHandle.Values) { vChildren.Clear(); m_vChildListPool.Push(vChildren); }
			childrenByHandle.Clear();
			m_vVisited.Clear();

			SceneRecord? scene = Scene;
			if (scene == null)
			{
				return;
			}

			// The scene's OWN ORDER is kept: a dictionary's iteration order is not a
			// promise, and a tree that reshuffled itself every frame would be unusable.
			for (int objectIndex = 0; objectIndex < scene.Objects.Count; ++objectIndex)
			{
				SceneObjectRecord record = scene.Objects[objectIndex];
				if (record.GameObjectHandle == 0u || recordsByHandle.ContainsKey(record.GameObjectHandle))
				{
					continue;
				}

				recordsByHandle.Add(record.GameObjectHandle, record);
				sceneOrder.Add(record.GameObjectHandle);
			}

			ObjectCount = sceneOrder.Count;

			for (int objectIndex = 0; objectIndex < sceneOrder.Count; ++objectIndex)
			{
				uint handle = sceneOrder[objectIndex];
				SceneObjectRecord record = recordsByHandle[handle];
				uint parentHandle = record.ParentGameObjectHandle;

				if (parentHandle != 0u && recordsByHandle.ContainsKey(parentHandle))
				{
					if (!childrenByHandle.TryGetValue(parentHandle, out List<uint>? children))
					{
						children = m_vChildListPool.Count > 0 ? m_vChildListPool.Pop() : new List<uint>(4);
						childrenByHandle.Add(parentHandle, children);
					}
					children.Add(handle);
				}
				else
				{
					roots.Add(handle);
				}
			}

			UpdateMatchedHandles();

			for (int rootIndex = 0; rootIndex < roots.Count; ++rootIndex)
			{
				AddRowsIterative(roots[rootIndex]);
			}
			// Malformed parenting must remain inspectable, including disconnected cycles.
			foreach (uint uHandle in sceneOrder)
				if (!m_vVisited.Contains(uHandle)) AddRowsIterative(uHandle);
		}

		/// <summary>
		/// The handles a search keeps: every object whose name matches, PLUS every
		/// ancestor of one - a match that hides the path to it would be a result
		/// nobody could find again.
		/// </summary>
		private void UpdateMatchedHandles()
		{
			matchedHandles.Clear();
			if (searchText.Length == 0)
			{
				return;
			}

			for (int objectIndex = 0; objectIndex < sceneOrder.Count; ++objectIndex)
			{
				uint handle = sceneOrder[objectIndex];
				if (!Contains(NameOf(handle), searchText))
				{
					continue;
				}

				uint currentHandle = handle;
				while (currentHandle != 0u && matchedHandles.Add(currentHandle))
				{
					currentHandle = recordsByHandle.TryGetValue(currentHandle, out SceneObjectRecord? record)
						? record.ParentGameObjectHandle
						: 0u;
				}
			}
		}

		/// <summary>
		/// Adds one object and, unless it is collapsed, its children. A search keeps
		/// an object when it matched - and because a match brings its whole ancestor
		/// chain with it, the rows above it are kept by the same test.
		/// </summary>
		private void AddRowsIterative(uint uRoot)
		{
			m_vPending.Clear();
			m_vPending.Push((uRoot, 0, true));
			while (m_vPending.TryPop(out var pNode))
			{
				if (!m_vVisited.Add(pNode.Handle)) continue;
				bool bHasChildren = childrenByHandle.TryGetValue(pNode.Handle, out List<uint>? vChildren) && vChildren.Count > 0;
				bool bExpanded = bHasChildren && (searchText.Length > 0 || !collapsedHandles.Contains(pNode.Handle));
				bool bVisible = pNode.Visible && (searchText.Length == 0 || matchedHandles.Contains(pNode.Handle));
				if (bVisible)
				{
					rows.Add(new HierarchyRow(pNode.Handle, pNode.Depth, bHasChildren, bExpanded, IsActive(pNode.Handle)));
					DeepestDepth = Math.Max(DeepestDepth, pNode.Depth);
				}
				if (vChildren == null) continue;
				for (int iChild = vChildren.Count - 1; iChild >= 0; --iChild)
					m_vPending.Push((vChildren[iChild], pNode.Depth + 1, bVisible && bExpanded));
			}
		}

		private bool IsActive(uint handle) =>
			!recordsByHandle.TryGetValue(handle, out SceneObjectRecord? record) || record.ActiveSelf;

		private static bool Contains(string text, string fragment) =>
			text.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0;

		/// <summary>One drawn row of the tree.</summary>
		private readonly struct HierarchyRow
		{
			public HierarchyRow(uint handle, int depth, bool hasChildren, bool isExpanded, bool isActive)
			{
				Handle = handle;
				Depth = depth;
				HasChildren = hasChildren;
				IsExpanded = isExpanded;
				IsActive = isActive;
			}

			public readonly uint Handle;
			public readonly int Depth;
			public readonly bool HasChildren;
			public readonly bool IsExpanded;
			public readonly bool IsActive;
		}
	}
}
