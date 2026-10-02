using System.Collections.Generic;
using System.Numerics;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEngine.Editor
{
	/// <summary>
	/// THE HIERARCHY VIEW: every game object the scene holds, one row each, and
	/// which one is selected.
	///
	/// The list is read from the scene EVERY FRAME rather than cached: an editor
	/// that showed a copy would keep showing objects the game destroyed and would
	/// miss the ones it created between two frames. Reading it is what makes the
	/// view an editor instead of a snapshot.
	///
	/// Clicking the selected row again clears the selection, so the inspector can
	/// be emptied without a separate "deselect" control.
	/// </summary>
	internal sealed class HierarchyPanel : EditorPanel
	{
		// Rows are identified by index; the base keeps them apart from the ids the
		// other views use in the same frame.
		private const int RowIdBase = 1000;

		private readonly List<GameObject> gameObjects = new List<GameObject>(32);

		/// <summary>The object the user picked, or 0 while nothing is selected.</summary>
		public uint SelectedGameObjectHandle { get; set; }

		/// <summary>
		/// The first object of the list this frame drew, or 0 when the scene holds
		/// none. It is what a host selects when it wants the inspector to open on
		/// something.
		/// </summary>
		public uint GetFirstGameObjectHandle() => gameObjects.Count > 0 ? gameObjects[0].NativeHandle : 0u;

		/// <summary>How many objects the last draw saw (what the host reports).</summary>
		public int ObjectCount { get; private set; }

		public void Draw(ImmediateUi ui, Font? font, UiRect bounds)
		{
			DrawFrame(ui, bounds, font, "Hierarchy");

			gameObjects.Clear();
			uint liveObjectCount = NativeApi.VspScene_GetLiveGameObjectCount();
			for (uint objectIndex = 0u; objectIndex < liveObjectCount; ++objectIndex)
			{
				uint gameObjectHandle = NativeApi.VspScene_GetGameObjectHandle(objectIndex);
				if (gameObjectHandle != 0u)
				{
					gameObjects.Add(new GameObject(gameObjectHandle));
				}
			}
			ObjectCount = gameObjects.Count;

			UiRect contentBounds = GetContentBounds(bounds);
			float rowTop = contentBounds.Top;
			for (int rowIndex = 0; rowIndex < gameObjects.Count; ++rowIndex)
			{
				if (rowTop + RowHeight > contentBounds.Bottom)
				{
					// The list is longer than the panel; the rest is not drawn (the
					// editor has no scrolling yet, and says so rather than clipping
					// silently into the next panel).
					break;
				}

				GameObject gameObject = gameObjects[rowIndex];
				bool isSelected = gameObject.NativeHandle == SelectedGameObjectHandle;

				string rowText = gameObject.Name;
				if (!gameObject.ActiveSelf)
				{
					rowText += "   (inactive)";
				}

				UiRect rowBounds = new UiRect(contentBounds.Left, rowTop, contentBounds.Width, RowHeight - 2.0f);
				if (DrawRow(ui, rowBounds, font, rowText, isSelected, RowIdBase + rowIndex))
				{
					SelectedGameObjectHandle = isSelected ? 0u : gameObject.NativeHandle;
				}

				rowTop += RowHeight;
			}

			if (gameObjects.Count == 0)
			{
				ui.Label(font, "The scene holds no object.", new Vector2(contentBounds.Left + 6.0f, contentBounds.Top + 3.0f), ui.Theme.TextMutedColor);
			}
		}
	}
}
