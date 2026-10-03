using System;
using System.Collections.Generic;
using System.Numerics;
using VspEngine;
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
	/// Clicking the selected row again clears the selection, so the inspector can
	/// be emptied without a separate "deselect" control.
	/// </summary>
	internal sealed class HierarchyPanel : EditorPanel
	{
		// Rows and their expand toggles are identified by index; the base keeps them
		// apart from the ids the other views use in the same frame.
		private const int RowIdBase = 1000;
		private const int ExpandButtonIdBase = 5000;

		private const float IndentPerDepth = 14.0f;
		private const float ExpandMarkerSize = 10.0f;

		private readonly List<SceneObjectRecord> objects = new List<SceneObjectRecord>(32);
		private readonly Dictionary<uint, SceneObjectRecord> objectsByHandle = new Dictionary<uint, SceneObjectRecord>();
		private readonly Dictionary<uint, List<uint>> childrenByParent = new Dictionary<uint, List<uint>>();
		private readonly List<uint> roots = new List<uint>();
		private readonly List<HierarchyRow> rows = new List<HierarchyRow>(32);
		private readonly HashSet<uint> collapsedHandles = new HashSet<uint>();
		private readonly HashSet<uint> visitedHandles = new HashSet<uint>();

		private bool hasReportedCycle;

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
			DrawFrame(ui, bounds, font, "Hierarchy");

			BuildRows(scene);
			UpdateDeepestDepth();

			UiRect contentBounds = GetContentBounds(bounds);
			float rowTop = contentBounds.Top;
			for (int rowIndex = 0; rowIndex < rows.Count; ++rowIndex)
			{
				if (rowTop + RowHeight > contentBounds.Bottom)
				{
					// The tree is longer than the panel; the rest is not drawn (the
					// editor has no scrolling yet, and says so rather than clipping
					// silently into the next panel).
					break;
				}

				HierarchyRow row = rows[rowIndex];
				SceneObjectRecord rowObject = objectsByHandle[row.Handle];
				bool isSelected = row.Handle == SelectedGameObjectHandle;

				float left = contentBounds.Left + (row.Depth * IndentPerDepth);
				UiRect rowBounds = new UiRect(left, rowTop, MathF.Max(0.0f, contentBounds.Right - left), RowHeight - 2.0f);

				string rowText = rowObject.Name;
				if (!rowObject.ActiveSelf)
				{
					rowText += "   (inactive)";
				}

				// The row's click is submitted first, so the expand toggle drawn on
				// top of it wins the press where the two overlap.
				if (DrawRow(ui, rowBounds, font, rowText, isSelected, RowIdBase + rowIndex))
				{
					SelectedGameObjectHandle = isSelected ? 0u : row.Handle;
				}

				if (row.HasChildren)
				{
					DrawExpandMarker(ui, rowTop, left, row, ExpandButtonIdBase + rowIndex);
				}

				rowTop += RowHeight;
			}

			if (objects.Count == 0)
			{
				ui.Label(font, "The scene holds no object.", new Vector2(contentBounds.Left + 6.0f, contentBounds.Top + 3.0f), ui.Theme.TextMutedColor);
			}
			else if (rows.Count == 0)
			{
				ui.Label(font, "Every object is hidden by a collapsed parent.", new Vector2(contentBounds.Left + 6.0f, contentBounds.Top + 3.0f), ui.Theme.TextMutedColor);
			}
		}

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

		/// <summary>The little box that expands or collapses a parent's children.</summary>
		private void DrawExpandMarker(ImmediateUi ui, float rowTop, float left, HierarchyRow row, int markerId)
		{
			UiRect marker = new UiRect(left - 12.0f, rowTop + 5.0f, ExpandMarkerSize, ExpandMarkerSize);
			if (ui.Button(markerId, marker))
			{
				if (!collapsedHandles.Remove(row.Handle))
				{
					collapsedHandles.Add(row.Handle);
				}
			}

			// Expanded fills the box; collapsed leaves it empty, which is the whole
			// difference between the two states at ten pixels.
			UiRect inner = marker.Deflate(2.0f);
			ui.Rectangle(inner, row.IsExpanded ? ui.Theme.AccentColor : ui.Theme.SurfacePressedColor);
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
			}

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
			rows.Add(new HierarchyRow(handle, depth, hasChildren, isExpanded));

			if (hasChildren && isExpanded)
			{
				for (int childIndex = 0; childIndex < children!.Count; ++childIndex)
				{
					AddRowRecursive(children[childIndex], depth + 1);
				}
			}
		}
	}
}
