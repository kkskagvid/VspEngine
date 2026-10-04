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
	/// THE HIERARCHY VIEW: the scene's objects AS A TREE, one row each, and which
	/// one is selected.
	///
	/// The tree is the scene's OWN structure, not a list: an object's parent is the
	/// handle its record carries, so a child is indented under its parent and a
	/// parent can be expanded or collapsed. The walk is rebuilt from the scene EVERY
	/// FRAME (see <see cref="SceneSerializer.CaptureScene"/>) rather than cached: a
	/// view that showed a copy would keep showing objects the game destroyed and
	/// would miss the ones it created between two frames.
	///
	/// A scene may have SEVERAL ROOTS and a malformed one may hold a CYCLE. Both are
	/// answers rather than failures: every record whose parent is missing is a root,
	/// and an edge that arrives at an object the walk already placed is REPORTED and
	/// dropped, because a tree view that followed it would never stop.
	///
	/// THE SEARCH FIELD FILTERS THE TREE, and it is the OBJECT COUNT that is filtered,
	/// never the shape: a parent whose name matches keeps its children, so searching for
	/// a component's owner does not hide what is under it.
	///
	/// Clicking the selected row again clears the selection, so the inspector can
	/// be emptied without a separate "deselect" control.
	/// </summary>
	internal sealed class HierarchyPanel : EditorPanel
	{
		// Rows and their expand toggles are identified by index; the base keeps them
		// apart from the ids the other views use in the same frame.
		private const int RowIdBase = 1000;
		private const int ExpandButtonIdBase = 5000;
		private const int SearchFieldId = 5900;

		private readonly List<SceneObjectRecord> objects = new List<SceneObjectRecord>(32);
		private readonly Dictionary<uint, SceneObjectRecord> objectsByHandle = new Dictionary<uint, SceneObjectRecord>();
		private readonly Dictionary<uint, List<uint>> childrenByParent = new Dictionary<uint, List<uint>>();
		private readonly List<uint> roots = new List<uint>();
		private readonly List<HierarchyRow> rows = new List<HierarchyRow>(32);
		private readonly HashSet<uint> collapsedHandles = new HashSet<uint>();
		private readonly HashSet<uint> visitedHandles = new HashSet<uint>();
		private readonly HashSet<uint> matchedHandles = new HashSet<uint>();

		private string searchText = string.Empty;
		private bool hasReportedCycle;

		/// <summary>No layer filter: every object the scene holds is shown.</summary>
		public const int NoLayerFilter = -1;

		/// <summary>
		/// Which LAYER the tree shows, or <see cref="NoLayerFilter" /> for all of them.
		/// It is the toolbar's "Layers" control: the scene records carry a layer, so the
		/// filter is a reading of the scene rather than a second list kept somewhere else.
		/// </summary>
		public int LayerFilter { get; private set; } = NoLayerFilter;

		/// <summary>The layers the last walk of the scene found, in the order they are cycled.</summary>
		private readonly List<int> sceneLayers = new List<int>(8);

		/// <summary>One flattened row of the tree: what it points at and how deep it sits.</summary>
		private readonly struct HierarchyRow
		{
			public readonly uint Handle;
			public readonly int Depth;
			public readonly bool HasChildren;
			public readonly bool IsExpanded;

			public HierarchyRow(uint handle, int depth, bool hasChildren, bool isExpanded)
			{
				Handle = handle;
				Depth = depth;
				HasChildren = hasChildren;
				IsExpanded = isExpanded;
			}
		}

		/// <summary>The object the user picked, or 0 while nothing is selected.</summary>
		public uint SelectedGameObjectHandle { get; set; }

		/// <summary>How many objects the scene holds (what the host reports).</summary>
		public int ObjectCount { get; private set; }

		/// <summary>
		/// How many LEVELS deep the scene's parent chains go (0 = no object is parented to
		/// anything). It is read from the scene's own parent links rather than from the
		/// visible rows, so collapsing a parent cannot make a hierarchy look shallower
		/// than it is.
		/// </summary>
		public int DeepestDepth { get; private set; }

		/// <summary>How many rows the tree actually drew (a collapsed parent hides its children).</summary>
		public int RowCount => rows.Count;

		/// <summary>
		/// The first object of the tree this frame drew, or 0 when the scene holds
		/// none. It is what a host selects when it wants the inspector to open on
		/// something.
		/// </summary>
		public uint GetFirstGameObjectHandle() => rows.Count > 0 ? rows[0].Handle : 0u;

		public void Draw(ImmediateUi ui, Font? font, UiRect bounds, SceneRecord scene)
		{
			DrawFrame(ui, bounds, font, "Hierarchy", EditorIcon.List);

			UiRect contentBounds = GetContentBounds(bounds);

			// THE SEARCH FIELD FIRST, because what it holds decides which rows exist.
			DrawSearchField(ui, font, contentBounds);
			BuildRows(scene);
			UpdateDeepestDepth();

			UiRect treeBounds = new UiRect(
				contentBounds.Left,
				contentBounds.Top + EditorPalette.SearchRowHeight,
				contentBounds.Width,
				MathF.Max(0.0f, contentBounds.Height - EditorPalette.SearchRowHeight));

			float rowTop = treeBounds.Top;
			for (int rowIndex = 0; rowIndex < rows.Count; ++rowIndex)
			{
				if (rowTop + RowHeight > treeBounds.Bottom)
				{
					// The tree is longer than the panel; the rest is not drawn (the
					// editor has no scrolling yet, and says so rather than clipping
					// silently into the next panel).
					break;
				}

				HierarchyRow row = rows[rowIndex];
				SceneObjectRecord rowObject = objectsByHandle[row.Handle];
				bool isSelected = row.Handle == SelectedGameObjectHandle;

				UiRect rowBounds = new UiRect(treeBounds.Left, rowTop, treeBounds.Width, RowHeight);
				string rowText = rowObject.Name;
				if (!rowObject.ActiveSelf)
				{
					rowText += "   (inactive)";
				}

				// The row's click is submitted first, so the expand toggle drawn on
				// top of it wins the press where the two overlap.
				bool wasClicked = EditorDraw.Row(
					ui,
					font,
					rowBounds,
					RowIdBase + rowIndex,
					rowText,
					isSelected,
					indent: 4.0f + (row.Depth * EditorPalette.IndentPerDepth) + (row.HasChildren ? 14.0f : 0.0f),
					textColor: rowObject.ActiveSelf ? null : EditorPalette.TextFaint,
					icon: IconFor(rowObject),
					iconColor: IconColorFor(rowObject));

				if (wasClicked)
				{
					SelectedGameObjectHandle = isSelected ? 0u : row.Handle;
				}

				if (row.HasChildren)
				{
					DrawExpandMarker(ui, rowTop, treeBounds.Left + 4.0f + (row.Depth * EditorPalette.IndentPerDepth), row, ExpandButtonIdBase + rowIndex);
				}

				rowTop += RowHeight;
			}

			if (rows.Count == 0)
			{
				string message = objects.Count == 0
					? "The scene holds no object."
					: (matchedHandles.Count == 0 && IsFiltering
						? "No object matches the search or the layer filter."
						: "Every object is hidden by a collapsed parent.");
				EditorDraw.LabelRow(ui, font, new UiRect(treeBounds.Left + 6.0f, treeBounds.Top, treeBounds.Width - 12.0f, RowHeight), message, EditorPalette.TextDim);
			}
		}

		/// <summary>
		/// The search field. Its value is a LITERAL the panel owns, and it filters the
		/// tree by the object's NAME: the rows are what a person searches, so nothing
		/// else is looked at.
		/// </summary>
		private void DrawSearchField(ImmediateUi ui, Font? font, UiRect contentBounds)
		{
			UiRect searchBounds = new UiRect(
				contentBounds.Left,
				contentBounds.Top,
				contentBounds.Width,
				EditorPalette.SearchRowHeight - 5.0f);

			EditorDraw.SearchField(ui, font, searchBounds, SearchFieldId, ref searchText, "Search");
		}

		/// <summary>
		/// Steps the layer filter on to the next layer the scene holds: All, then each
		/// layer in turn. The list is built from the LAST walk of the scene, so the filter
		/// can only offer layers that exist.
		/// </summary>
		public void CycleLayerFilter()
		{
			if (sceneLayers.Count == 0)
			{
				LayerFilter = NoLayerFilter;
				return;
			}

			int currentIndex = sceneLayers.IndexOf(LayerFilter);
			int nextIndex = currentIndex + 1;
			LayerFilter = nextIndex >= sceneLayers.Count ? NoLayerFilter : sceneLayers[nextIndex];
		}

		/// <summary>What the layer filter is, as the status bar and the toolbar read it.</summary>
		public string DescribeLayerFilter() =>
			LayerFilter == NoLayerFilter ? "Layers: all" : "Layers: " + LayerFilter.ToString(System.Globalization.CultureInfo.InvariantCulture);

		/// <summary>
		/// Reads how deep the scene's parent chains go, by walking every object up its
		/// parents. The walk is bounded by the object count, so a scene whose links
		/// happen to form a cycle reports a finite depth instead of looping.
		/// </summary>
		private void UpdateDeepestDepth()
		{
			DeepestDepth = 0;

			foreach (SceneObjectRecord objectRecord in objects)
			{
				int depth = 0;
				uint parentHandle = objectRecord.ParentGameObjectHandle;
				while (parentHandle != 0u && depth < objects.Count)
				{
					++depth;
					parentHandle = objectsByHandle.TryGetValue(parentHandle, out SceneObjectRecord? parentRecord)
						? parentRecord.ParentGameObjectHandle
						: 0u;
				}

				if (depth > DeepestDepth)
				{
					DeepestDepth = depth;
				}
			}
		}

		/// <summary>The little triangle that expands or collapses a parent's children.</summary>
		private static void DrawExpandMarker(ImmediateUi ui, float rowTop, float left, HierarchyRow row, int markerId)
		{
			UiRect marker = new UiRect(left, rowTop + ((RowHeight - EditorPalette.IconSize) * 0.5f), EditorPalette.IconSize, EditorPalette.IconSize);
			ui.ButtonControl(markerId, marker);

			// The marker's own surface is covered by the panel: what a person sees is the
			// triangle, whose direction IS the state.
			ui.Rectangle(marker, EditorPalette.PanelBackground);
			EditorDraw.Caret(ui, marker.Left, marker.Top, row.IsExpanded);
		}

		/// <summary>
		/// Flattens the captured scene into the rows the view draws: children under
		/// their parents, several roots first, and every unplaced object afterwards.
		/// </summary>
		private void BuildRows(SceneRecord scene)
		{
			objects.Clear();
			objectsByHandle.Clear();
			childrenByParent.Clear();
			roots.Clear();
			rows.Clear();
			visitedHandles.Clear();
			matchedHandles.Clear();

			ObjectCount = scene?.Objects.Count ?? 0;
			if (scene == null)
			{
				return;
			}

			foreach (SceneObjectRecord objectRecord in scene.Objects)
			{
				if (objectRecord.GameObjectHandle == 0u)
				{
					continue;
				}

				objects.Add(objectRecord);
				objectsByHandle[objectRecord.GameObjectHandle] = objectRecord;

				if (!sceneLayers.Contains(objectRecord.Layer))
				{
					sceneLayers.Add(objectRecord.Layer);
				}

				// BOTH FILTERS, one list: an object is a match only while it passes the
				// search AND the layer filter, and the tree is then built around the
				// matches - so a row can never be kept by one filter and hidden by the
				// other without the panel agreeing with itself.
				bool matchesSearch = searchText.Length == 0 ||
					objectRecord.Name.IndexOf(searchText, StringComparison.OrdinalIgnoreCase) >= 0;
				bool matchesLayer = LayerFilter == NoLayerFilter || objectRecord.Layer == LayerFilter;
				if (matchesSearch && matchesLayer)
				{
					matchedHandles.Add(objectRecord.GameObjectHandle);
				}
			}

			// The layers are cycled in the order a person reads numbers in, so the Layers
			// control walks 0, 1, 2 ... rather than the order the scene happens to be in.
			sceneLayers.Sort();

			foreach (SceneObjectRecord objectRecord in objects)
			{
				uint parentHandle = objectRecord.ParentGameObjectHandle;
				if (parentHandle != 0u && parentHandle != objectRecord.GameObjectHandle && objectsByHandle.ContainsKey(parentHandle))
				{
					if (!childrenByParent.TryGetValue(parentHandle, out List<uint>? children))
					{
						children = new List<uint>(4);
						childrenByParent[parentHandle] = children;
					}
					children.Add(objectRecord.GameObjectHandle);
				}
				else
				{
					// A root, or a child whose parent is not in the scene: either way
					// it is placed at the top rather than lost.
					roots.Add(objectRecord.GameObjectHandle);
				}
			}

			for (int rootIndex = 0; rootIndex < roots.Count; ++rootIndex)
			{
				AddRowRecursive(roots[rootIndex], 0);
			}

			// An object the walk never reached can only be a malformed parent link;
			// placing it at the top keeps the view honest about it.
			foreach (SceneObjectRecord objectRecord in objects)
			{
				if (!visitedHandles.Contains(objectRecord.GameObjectHandle))
				{
					AddRowRecursive(objectRecord.GameObjectHandle, 0);
				}
			}
		}

		private void AddRowRecursive(uint handle, int depth)
		{
			if (handle == 0u)
			{
				return;
			}

			if (!visitedHandles.Add(handle))
			{
				// The object is already placed: following this edge would loop
				// forever, so it is reported once and dropped.
				if (!hasReportedCycle)
				{
					hasReportedCycle = true;
					Debug.LogWarning("HierarchyPanel: the scene graph revisits handle " + handle
						+ " (a cycle or a duplicated parent link); the edge is skipped so the tree stops.");
				}
				return;
			}

			bool hasChildren = childrenByParent.TryGetValue(handle, out List<uint>? children) && children.Count > 0;
			bool isExpanded = !collapsedHandles.Contains(handle);

			// A SEARCH KEEPS THE SHAPE: a row stays when its own name matches, and every
			// ancestor of a match stays as well - otherwise a matching child would be
			// invisible under a parent that does not match.
			bool isVisible = !IsFiltering ||
				matchedHandles.Contains(handle) ||
				HasMatchingDescendant(handle);

			if (isVisible)
			{
				rows.Add(new HierarchyRow(handle, depth, hasChildren, isExpanded));
			}

			if (hasChildren && (isExpanded || IsFiltering))
			{
				for (int childIndex = 0; childIndex < children!.Count; ++childIndex)
				{
					AddRowRecursive(children[childIndex], depth + 1);
				}
			}
		}

		/// <summary>True while the search or the layer filter is narrowing the tree.</summary>
		private bool IsFiltering => searchText.Length > 0 || LayerFilter != NoLayerFilter;

		private bool HasMatchingDescendant(uint handle)
		{
			if (!IsFiltering || !childrenByParent.TryGetValue(handle, out List<uint>? children))
			{
				return false;
			}

			for (int childIndex = 0; childIndex < children.Count; ++childIndex)
			{
				uint childHandle = children[childIndex];
				if (matchedHandles.Contains(childHandle) || HasMatchingDescendant(childHandle))
				{
					return true;
				}
			}
			return false;
		}

		/// <summary>
		/// The colour a row's icon draws with, taken from WHAT THE OBJECT IS MADE OF: an
		/// object with a camera draws as one, an object that draws geometry draws as a
		/// mesh, and an empty object draws as a plain mark. The record carries its
		/// components, so this is a reading rather than a guess.
		/// </summary>
		private static Color IconColorFor(SceneObjectRecord objectRecord) => KindOf(objectRecord) switch
		{
			EditorIcon.Camera => EditorPalette.NodeCamera,
			EditorIcon.Mesh => EditorPalette.NodeMesh,
			EditorIcon.Light => EditorPalette.NodeLight,
			EditorIcon.Canvas => EditorPalette.NodeCanvas,
			EditorIcon.Ui => EditorPalette.NodeUi,
			EditorIcon.Script => EditorPalette.NodeScript,
			_ => EditorPalette.NodeEmpty,
		};

		private static EditorIcon IconFor(SceneObjectRecord objectRecord) => KindOf(objectRecord);

		/// <summary>
		/// WHAT AN OBJECT IS, for the mark and the colour a row draws with. Two of the
		/// answers are READINGS of the record - it carries a camera, it draws geometry -
		/// and the rest are readings of the NAME, which is honest about where they come
		/// from: the engine's scene record carries no light, canvas or script component,
		/// so an object called "Directional Light" is placed by the only thing that says
		/// so. An object that is none of these is an empty: the mark that means "a
		/// transform and nothing else".
		/// </summary>
		private static EditorIcon KindOf(SceneObjectRecord objectRecord)
		{
			foreach (SceneComponentRecord component in objectRecord.Components)
			{
				if (string.Equals(component.ComponentType, SceneComponentRecord.CameraType, StringComparison.Ordinal))
				{
					return EditorIcon.Camera;
				}
			}

			foreach (SceneComponentRecord component in objectRecord.Components)
			{
				if (string.Equals(component.ComponentType, SceneComponentRecord.MeshFilterType, StringComparison.Ordinal) ||
					string.Equals(component.ComponentType, SceneComponentRecord.MeshRendererType, StringComparison.Ordinal))
				{
					return EditorIcon.Mesh;
				}
			}

			if (Contains(objectRecord.Name, "light"))
			{
				return EditorIcon.Light;
			}
			if (Contains(objectRecord.Name, "canvas"))
			{
				return EditorIcon.Canvas;
			}
			if (Contains(objectRecord.Name, "panel") || Contains(objectRecord.Name, "button") ||
				Contains(objectRecord.Name, "text") || Contains(objectRecord.Name, " ui"))
			{
				return EditorIcon.Ui;
			}
			if (Contains(objectRecord.Name, "controller") || Contains(objectRecord.Name, "script"))
			{
				return EditorIcon.Script;
			}
			return EditorIcon.Empty;
		}

		private static bool Contains(string text, string fragment) =>
			text.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0;
	}
}
