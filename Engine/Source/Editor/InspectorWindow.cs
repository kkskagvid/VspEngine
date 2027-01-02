using System;
using System.Collections.Generic;
using System.Numerics;
using System.IO;
using System.Linq;
using VspEngine.Assets;

using VspEngine;
using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor
{
	/// <summary>
	/// THE INSPECTOR, AS A WINDOW: the SELECTED object, shown as what it is MADE OF -
	/// its identity, its transform and one section per component - with every value
	/// editable in place.
	///
	/// WHAT IT DRAWS IS THE LIVE OBJECT: an edit writes the engine object in the
	/// same frame it is made, so there is no copy that could drift from the scene.
	/// The scene RECORD is read beside it for the one thing a live query cannot
	/// answer - which components an object carries - because the engine exposes
	/// components through their own types rather than through a list.
	///
	/// THE DRAWING IS <see cref="OnGUI"/>: the base class draws the window's chrome
	/// and then calls it. <see cref="FieldCount"/> counts the rows actually drawn,
	/// which is what the editor reports.
	///
	/// Nothing throws: no selection, a dead object or a component the engine no
	/// longer has draws what there is and reports zeros.
	/// </summary>
	public sealed partial class InspectorWindow : EditorDockWindow
	{
		private const int NameFieldId = 9001;
		private const int ActiveToggleId = 9002;
		private const int LayerFieldId = 9003;
		private const int PositionFieldIdBase = 9100;
		private const int RotationFieldIdBase = 9110;
		private const int ScaleFieldIdBase = 9120;
		private const int ProjectionDropdownId = 9200;
		private const int FieldOfViewFieldId = 9201;
		private const int NearClipFieldId = 9202;
		private const int FarClipFieldId = 9203;
		private const int OrthographicSizeFieldId = 9204;
		private const int MainCameraToggleId = 9205;
		private const int MeshDropdownId = 9300;
		private const int LightDirectionFieldIdBase = 9310;
		private const int LightIntensityFieldId = 9320;
		private const int LightColorFieldId = 9321;
		private const int LightTransformToggleId = 9322;
		private const int LightMainToggleId = 9323;
		private const int ColliderCenterFieldIdBase = 29330;
		private const int ColliderSizeFieldIdBase = 29340;
		private const int ColliderRadiusFieldId = 29350;
		private const int RestitutionFieldId = 29351;
		private const int FrictionFieldId = 29352;
		private const int MassFieldId = 9400;
		private const int UseGravityToggleId = 9401;
		private const int IsKinematicToggleId = 9402;
		private const int LinearDragFieldId = 9403;
		private const int AddComponentDropdownId = 9500;
		private const int AttachScriptDropdownId = 9501;
		private const int ScriptRowIdBase = 9700;

		private static readonly string[] AddableComponents = new[] { "Mesh Filter", "Mesh Renderer", "Camera", "Directional Light", "Box Collider", "Sphere Collider", "Rigidbody" };

		private static readonly string[] BuiltinMeshNames = new[] { "Cube", "Sphere", "Plane" };

		private readonly List<Collider> colliderBuffer = new List<Collider>(4);

		private float cursorTop;
		private float m_fScroll;
		private float m_fContentHeight;
		private uint m_uScrollTarget;
		private int m_iSectionIndex;
		private static readonly string[] s_vProjections = { "Perspective", "Orthographic" };
		private string nameText = string.Empty;
		private uint nameTextHandle;
		private string[] shaderNames = ["Default"];
		private string[] meshNames = BuiltinMeshNames;
		private AssetEntry[] meshEntries = [];
		private string[] scriptNames = [];

		internal void RefreshResources(IReadOnlyList<AssetEntry> assets)
		{
			try
			{
				string directory = VspEngine.Application.ExecutableDirectory;
				RefreshRenderingAssets(assets, Path.Combine(directory, "Shaders"));
				scriptNames = NativeBridge.DiscoverProjectScripts(Path.Combine(directory, Project.Current.GameAssemblyFileName));
				meshEntries = assets.Where(entry => entry.PackageType == ResourceType.Mesh ||
					(entry.PackageType == ResourceType.Reference && entry.AssetType == "Mesh")).ToArray();
				string root = ProjectAssets.AssetDirectoryPath;
				meshNames = BuiltinMeshNames.Concat(meshEntries.Select(entry => Path.GetRelativePath(root, entry.MetadataPath))).ToArray();
			}
			catch (Exception error) { Debug.LogError("Inspector resource discovery failed. " + error.Message); }
		}
		private readonly HashSet<string> collapsedComponents = new HashSet<string>(StringComparer.Ordinal);

		/// <summary>Opens the window at a rectangle. The application places it.</summary>
		public InspectorWindow(string title, UiRect initialBounds)
			: base(title, initialBounds)
		{
			Icon = EditorIcon.Inspector;
		}

		/// <summary>The object to show (null = nothing selected).</summary>
		public GameObject? SelectedObject { get; set; }

		/// <summary>The scene record of the frame, used for the components an object carries.</summary>
		public SceneRecord? Scene { get; set; }

		/// <summary>Rows the inspector drew last frame.</summary>
		public int FieldCount { get; private set; }

		/// <summary>
		/// WHAT THE WINDOW SHOWS, drawn by the base class once the chrome is done.
		/// </summary>
		protected override void OnGUI()
		{
			FieldCount = 0;
			m_iSectionIndex = 0;

			UiRect content = ContentBounds;
			if (content.Width <= 16.0f || content.Height <= 16.0f)
			{
				return;
			}

			GameObject? target = SelectedObject;
			if (inspectedAsset == null && (target == null || !target.IsValid || !target.HasValidTransform))
			{
				float fCardW = MathF.Min(260.0f, content.Width - 16.0f);
				float fCardH = 88.0f;
				UiRect pEmptyCard = new UiRect(
					content.Left + ((content.Width - fCardW) * 0.5f),
					content.Top + MathF.Min(48.0f, MathF.Max(12.0f, (content.Height - fCardH) * 0.25f)),
					fCardW, fCardH);
				Ui.Rectangle(pEmptyCard, EditorColors.TitleBackground);
				Ui.Border(pEmptyCard, EditorColors.Border, 1.0f);
				EditorIcons.Draw(Ui, EditorIcon.Inspector, new UiRect(pEmptyCard.Center.X - 10.0f, pEmptyCard.Top + 16.0f, 20.0f, 20.0f), EditorColors.Accent);
				Ui.LabelCentered(Font, "No Object Selected", new UiRect(pEmptyCard.Left + 8.0f, pEmptyCard.Top + 42.0f, pEmptyCard.Width - 16.0f, 18.0f), EditorColors.Text);
				Ui.LabelCentered(Font, "Select in Hierarchy or Scene", new UiRect(pEmptyCard.Left + 8.0f, pEmptyCard.Top + 60.0f, pEmptyCard.Width - 16.0f, 18.0f), EditorColors.TextFaint);
				return;
			}

			if (inspectedAsset == null && target != null && m_uScrollTarget != target.NativeHandle)
			{
				m_uScrollTarget = target.NativeHandle;
				m_fScroll = 0;
				m_fContentHeight = 0;
				collapsedComponents.Clear();
			}
			float fMaximumScroll = Math.Max(0, m_fContentHeight - content.Height);
			if (content.Contains(Ui.FrameInput.MousePosition)) m_fScroll -= Ui.FrameInput.ScrollDelta.Y * 72;
			m_fScroll = Math.Clamp(m_fScroll, 0, fMaximumScroll);
			UiRect pViewport = content;
			content = new UiRect(content.Left, content.Top, Math.Max(0, content.Width - 12), content.Height);
			cursorTop = content.Top - m_fScroll;
			Ui.DrawList?.PushClip(content);
			if (inspectedAsset != null) DrawRenderingAsset(content);
			else if (target != null) DrawGameObject(content, target);
			Ui.DrawList?.PopClip();
			m_fContentHeight = cursorTop - content.Top + m_fScroll;
			fMaximumScroll = Math.Max(0, m_fContentHeight - content.Height);
			if (fMaximumScroll > 0)
			{
				float fFraction = m_fScroll / fMaximumScroll;
				if (Ui.ScrollbarControl(9600, new UiRect(pViewport.Right - 10, pViewport.Top, 10, pViewport.Height), ref fFraction, pViewport.Height / m_fContentHeight)) m_fScroll = fFraction * fMaximumScroll;
			}
		}

		private void DrawGameObject(UiRect content, GameObject target)
		{
			DrawObjectHeader(content, target);
			DrawTransformSection(content, target);

			SceneObjectRecord? record = FindRecord(Scene, target.NativeHandle);
			MeshFilter? meshFilter = MeshRenderer.FindMeshFilter(target);

			if (meshFilter != null || HasRecordedComponent(record, SceneComponentRecord.MeshFilterType))
			{
				DrawMeshFilterSection(content, meshFilter);
			}
			if (HasRecordedComponent(record, SceneComponentRecord.MeshRendererType))
			{
				DrawMeshRendererSection(content, target);
			}

			Camera? camera = FindCamera(target);
			if (camera != null || HasRecordedComponent(record, SceneComponentRecord.CameraType))
			{
				DrawCameraSection(content, camera);
			}

			DrawDirectionalLightSection(content, target);
			DrawColliderSection(content, target);
			DrawRigidbodySection(content, target);
			DrawScripts(content, target, record);
			DrawAddComponentSection(content, target);
		}

		// -----------------------------------------------------------------
		// The object itself
		// -----------------------------------------------------------------

		/// <summary>The object's identity: its name, whether it is active and its layer.</summary>
		private void DrawObjectHeader(UiRect content, GameObject target)
		{
			string currentName = target.Name;
			if (nameTextHandle != target.NativeHandle || Ui.FocusedId != NameFieldId)
			{
				nameText = currentName;
				nameTextHandle = target.NativeHandle;
			}

			UiRect nameRow = TakeRow(content, EditorColors.RowHeight);
			DrawFieldLabel(nameRow, "Name");
			UiRect nameField = FieldBounds(nameRow);
			FieldCount++;
			if (Ui.InputFieldControl(NameFieldId, nameField, ref nameText, Font, "Name"))
				Ui.SetFocus(IMGUIUtility.InvalidId);
			if (nameText.Length > 0 && nameText != currentName)
			{
				target.Name = nameText;
			}

			UiRect activeRow = TakeRow(content, EditorColors.RowHeight);
			DrawFieldLabel(activeRow, "Active");
			bool isActive = target.ActiveSelf;
			UiRect activeBox = new UiRect(activeRow.Left + EditorColors.FieldNameWidth, activeRow.Top + 4.0f, 16.0f, 16.0f);
			FieldCount++;
			if (Ui.ToggleControl(ActiveToggleId, activeBox, ref isActive))
			{
				target.ActiveSelf = isActive;
			}

			UiRect layerRow = TakeRow(content, EditorColors.RowHeight);
			DrawFieldLabel(layerRow, "Layer");
			int layer = target.Layer;
			UiRect layerField = FieldBounds(layerRow);
			FieldCount++;
			if (Ui.IntFieldControl(LayerFieldId, layerField, ref layer, 0, 31, Font))
			{
				target.Layer = layer;
			}
		}

		/// <summary>The transform: position, rotation and scale, in the object's own space.</summary>
		private void DrawTransformSection(UiRect content, GameObject target)
		{
			if (!DrawSectionHeader(content, "Transform", EditorIcon.Transform)) return;
			Transform transform = target.Transform;

			Vector3 position = transform.LocalPosition;
			if (DrawVectorRow(content, "Position", PositionFieldIdBase, ref position, -10000.0f, 10000.0f))
			{
				transform.LocalPosition = position;
			}

			Vector3 rotation = transform.LocalEulerAngles;
			if (DrawVectorRow(content, "Rotation", RotationFieldIdBase, ref rotation, -3600.0f, 3600.0f))
			{
				transform.LocalEulerAngles = rotation;
			}

			Vector3 scale = transform.LocalScale;
			if (DrawVectorRow(content, "Scale", ScaleFieldIdBase, ref scale, 0.0001f, 10000.0f))
			{
				transform.LocalScale = scale;
			}
		}

		// -----------------------------------------------------------------
		// The components
		// -----------------------------------------------------------------

		/// <summary>A mesh filter: which mesh it holds, and the engine's own primitives to give it.</summary>
		private void DrawMeshFilterSection(UiRect content, MeshFilter? meshFilter)
		{
			if (!DrawSectionHeader(content, "Mesh Filter", EditorIcon.Mesh)) return;
			if (meshFilter == null) return;
			string current = meshFilter.Mesh?.Name ?? "Mesh";
			int index = Array.IndexOf(meshNames, current);
			FieldCount++;
			if (!Ui.DropdownControl(MeshDropdownId, TakeRow(content, EditorColors.RowHeight),
				meshNames, ref index, Font, current)) return;
			try
			{
				if (index >= BuiltinMeshNames.Length)
				{
					var entry = meshEntries[index - BuiltinMeshNames.Length];
					if ((entry.PackageType == ResourceType.Reference || entry.NeedsImport) &&
						!AssetCompiler.Import(entry.FilePath, out _)) return;
				}
				meshFilter.Mesh = index switch
				{
					0 => Mesh.CreateCube(1),
					1 => Mesh.CreateSphere(0.5f, 24, 16),
					2 => Mesh.CreatePlane(10, 10, 4, 4),
					_ => SceneSerializer.LoadMeshAsset(meshNames[index])
				};
			}
			catch (Exception error) { Debug.LogError("Mesh assignment failed. " + error.Message); }
		}

		private void DrawMeshRendererSection(UiRect content, GameObject target)
		{
			if (!DrawSectionHeader(content, "Mesh Renderer", EditorIcon.Material) || target.Renderer is not { } renderer) return;
			var assigned = renderer.Material;
			string source = SceneSerializer.MaterialSource(assigned);
			if (meshMaterials.Length > 1 || source.Length > 0)
			{
				if (Dropdown(content, "Material", 9302, meshMaterials, source.Length > 0 ? source : "None", out var path))
				{
					try { renderer.Material = path == "None" ? null : SceneSerializer.LoadMaterialAsset(path); }
					catch (Exception error) { Debug.LogError($"Cannot assign material. {error.Message}"); }
				}
				if (source.Length > 0)
				{
					DrawReadOnlyRow(content, "Shader", assigned?.Shader?.FileName ?? "Missing");
					return;
				}
			}
			string? current = assigned?.Shader?.FileName;
			int index = current == null ? 0 : Array.IndexOf(shaderNames, current, 1);
			UiRect row = TakeRow(content, EditorColors.RowHeight);
			DrawFieldLabel(row, "Shader");
			FieldCount++;
			if (!Ui.DropdownControl(9301, FieldBounds(row), shaderNames, ref index, Font, current ?? "Default")) return;
			if (index == 0) renderer.Material = null;
			else if (!ApplyShader(renderer, shaderNames[index]))
				Debug.LogError($"Could not apply '{shaderNames[index]}' to '{target.Name}'.");
		}

		internal static bool ApplyShader(MeshRenderer renderer, string name)
		{
			var shader = VspEngine.Shader.Load(name);
			if (shader == null || !shader.SupportsMesh) return false;
			// A shared material may be in use on another object.
			var material = Material.Create(shader);
			if (material == null) return false;
			renderer.Material = material;
			if (renderer.Material?.NativeHandle == material.NativeHandle) return true;
			material.Destroy();
			return false;
		}

		/// <summary>A camera: its lens, its clipping planes and whether it is the one the run renders through.</summary>
		private void DrawCameraSection(UiRect content, Camera? camera)
		{
			if (!DrawSectionHeader(content, "Camera", EditorIcon.Camera)) return;
			if (camera == null || !camera.IsValid)
			{
				DrawReadOnlyRow(content, "Camera", "(not available)");
				return;
			}

			UiRect projectionRow = TakeRow(content, EditorColors.RowHeight);
			DrawFieldLabel(projectionRow, "Projection");
			FieldCount++;
			int projectionIndex = camera.ProjectionMode == CameraProjectionMode.Orthographic ? 1 : 0;
			if (Ui.DropdownControl(ProjectionDropdownId, FieldBounds(projectionRow), s_vProjections, ref projectionIndex, Font))
			{
				camera.ProjectionMode = projectionIndex == 1 ? CameraProjectionMode.Orthographic : CameraProjectionMode.Perspective;
			}

			if (camera.ProjectionMode == CameraProjectionMode.Orthographic)
			{
				float orthographicSize = camera.OrthographicSize;
				if (DrawFloatRow(content, "Size", OrthographicSizeFieldId, ref orthographicSize, 0.01f, 10000.0f))
				{
					camera.OrthographicSize = orthographicSize;
				}
			}
			else
			{
				float fieldOfView = camera.FieldOfView;
				if (DrawFloatRow(content, "Field of View", FieldOfViewFieldId, ref fieldOfView, 1.0f, 179.0f))
				{
					camera.FieldOfView = fieldOfView;
				}
			}

			float nearClip = camera.NearClipPlane;
			if (DrawFloatRow(content, "Near", NearClipFieldId, ref nearClip, 0.001f, 10000.0f))
			{
				camera.NearClipPlane = Math.Min(nearClip, MathF.BitDecrement(camera.FarClipPlane));
			}

			float farClip = camera.FarClipPlane;
			if (DrawFloatRow(content, "Far", FarClipFieldId, ref farClip, 0.001f, 1000000.0f))
			{
				camera.FarClipPlane = farClip;
			}

			UiRect mainRow = TakeRow(content, EditorColors.RowHeight);
			DrawFieldLabel(mainRow, "Main Camera");
			bool isMain = camera.IsMain;
			FieldCount++;
			UiRect mainBox = new UiRect(mainRow.Left + EditorColors.FieldNameWidth, mainRow.Top + 4.0f, 16.0f, 16.0f);
			if (Ui.ToggleControl(MainCameraToggleId, mainBox, ref isMain)) camera.IsMain = isMain;
		}

		/// <summary>A directional light: its one direction, its colour and its intensity.</summary>
		private void DrawDirectionalLightSection(UiRect content, GameObject target)
		{
			DirectionalLight? light = target.DirectionalLight;
			if (light == null || !light.IsValid)
			{
				return;
			}

			if (!DrawSectionHeader(content, "Directional Light", EditorIcon.Light)) return;

			Vector3 direction = light.Direction;
			if (DrawVectorRow(content, "Direction", LightDirectionFieldIdBase, ref direction, -1.0f, 1.0f))
			{
				light.Direction = direction;
			}

			float intensity = light.Intensity;
			if (DrawFloatRow(content, "Intensity", LightIntensityFieldId, ref intensity, 0.0f, 100.0f))
			{
				light.Intensity = intensity;
			}

			UiRect colorRow = TakeRow(content, EditorColors.RowHeight);
			DrawFieldLabel(colorRow, "Color");
			Color color = light.Color;
			FieldCount++;
			if (Ui.ColorFieldControl(LightColorFieldId, FieldBounds(colorRow), ref color, Font))
			{
				light.Color = color;
			}

			UiRect transformRow = TakeRow(content, EditorColors.RowHeight);
			DrawFieldLabel(transformRow, "Use Rotation");
			bool useTransformRotation = light.UseTransformRotation;
			FieldCount++;
			UiRect transformBox = new UiRect(transformRow.Left + EditorColors.FieldNameWidth, transformRow.Top + 4.0f, 16.0f, 16.0f);
			if (Ui.ToggleControl(LightTransformToggleId, transformBox, ref useTransformRotation))
			{
				light.UseTransformRotation = useTransformRotation;
			}

			UiRect mainRow = TakeRow(content, EditorColors.RowHeight);
			DrawFieldLabel(mainRow, "Main Light");
			bool isMain = light.IsMain;
			FieldCount++;
			UiRect mainBox = new UiRect(mainRow.Left + EditorColors.FieldNameWidth, mainRow.Top + 4.0f, 16.0f, 16.0f);
			if (Ui.ToggleControl(LightMainToggleId, mainBox, ref isMain)) light.IsMain = isMain;
		}

		/// <summary>Every collider the object carries, one section each.</summary>
		private void DrawColliderSection(UiRect content, GameObject target)
		{
			colliderBuffer.Clear();
			colliderBuffer.AddRange(Collider.GetColliders(target));
			if (colliderBuffer.Count == 0)
			{
				return;
			}

			for (int colliderIndex = 0; colliderIndex < colliderBuffer.Count; ++colliderIndex)
			{
				Collider collider = colliderBuffer[colliderIndex];
				if (!DrawSectionHeader(content, collider.Shape + " Collider " + (colliderIndex + 1), EditorIcon.Physics)) continue;

				if (collider is BoxCollider boxCollider)
				{
					Vector3 size = boxCollider.Size;
					if (DrawVectorRow(content, "Size", ColliderSizeFieldIdBase + (colliderIndex * 32), ref size, 0.001f, 10000.0f))
					{
						boxCollider.Size = size;
					}
				}
				else if (collider is SphereCollider sphereCollider)
				{
					float radius = sphereCollider.Radius;
					if (DrawFloatRow(content, "Radius", ColliderRadiusFieldId + (colliderIndex * 32), ref radius, 0.001f, 10000.0f))
					{
						sphereCollider.Radius = radius;
					}
				}

				Vector3 center = collider.Center;
				if (DrawVectorRow(content, "Center", ColliderCenterFieldIdBase + (colliderIndex * 32), ref center, -10000.0f, 10000.0f))
				{
					collider.Center = center;
				}

				float restitution = collider.Restitution;
				if (DrawFloatRow(content, "Restitution", RestitutionFieldId + (colliderIndex * 32), ref restitution, 0.0f, 1.0f))
				{
					collider.Restitution = restitution;
				}

				float friction = collider.Friction;
				if (DrawFloatRow(content, "Friction", FrictionFieldId + (colliderIndex * 32), ref friction, 0.0f, 1.0f))
				{
					collider.Friction = friction;
				}
			}
		}

		/// <summary>A rigidbody: its mass, gravity, kinematic flag and drag.</summary>
		private void DrawRigidbodySection(UiRect content, GameObject target)
		{
			Rigidbody? rigidbody = Rigidbody.Get(target);
			if (rigidbody == null || !rigidbody.IsValid)
			{
				return;
			}

			if (!DrawSectionHeader(content, "Rigidbody", EditorIcon.Physics)) return;

			float mass = rigidbody.Mass;
			if (DrawFloatRow(content, "Mass", MassFieldId, ref mass, 0.0001f, 100000.0f))
			{
				rigidbody.Mass = mass;
			}

			UiRect gravityRow = TakeRow(content, EditorColors.RowHeight);
			DrawFieldLabel(gravityRow, "Use Gravity");
			bool useGravity = rigidbody.UseGravity;
			FieldCount++;
			UiRect gravityBox = new UiRect(gravityRow.Left + EditorColors.FieldNameWidth, gravityRow.Top + 4.0f, 16.0f, 16.0f);
			if (Ui.ToggleControl(UseGravityToggleId, gravityBox, ref useGravity))
			{
				rigidbody.UseGravity = useGravity;
			}

			UiRect kinematicRow = TakeRow(content, EditorColors.RowHeight);
			DrawFieldLabel(kinematicRow, "Is Kinematic");
			bool isKinematic = rigidbody.IsKinematic;
			FieldCount++;
			UiRect kinematicBox = new UiRect(kinematicRow.Left + EditorColors.FieldNameWidth, kinematicRow.Top + 4.0f, 16.0f, 16.0f);
			if (Ui.ToggleControl(IsKinematicToggleId, kinematicBox, ref isKinematic))
			{
				rigidbody.IsKinematic = isKinematic;
			}

			float linearDrag = rigidbody.LinearDrag;
			if (DrawFloatRow(content, "Linear Drag", LinearDragFieldId, ref linearDrag, 0.0f, 1000.0f))
			{
				rigidbody.LinearDrag = linearDrag;
			}
		}

		private void DrawScripts(UiRect content, GameObject target, SceneObjectRecord? record)
		{
			if (record == null || (scriptNames.Length == 0 && !HasRecordedComponent(record, SceneComponentRecord.ScriptType))) return;
			if (!DrawSectionHeader(content, "Scripts", EditorIcon.Script)) return;
			uint index = 0;
			foreach (var component in record.Components)
			{
				if (component.ComponentType != SceneComponentRecord.ScriptType) continue;
				UiRect row = TakeRow(content, EditorColors.RowHeight);
				Ui.Rectangle(row, EditorColors.TitleBackground);
				Ui.Border(row, EditorColors.SubtleDivider, 1.0f);
				int id = ScriptRowIdBase + (int)index * 2;
				bool enabled = component.Enabled;
				if (Ui.ToggleControl(id, new UiRect(row.Left + 4, row.Top + 4, 16, 16), ref enabled)
					&& !target.SetAttachedScriptEnabled(index, enabled))
					Debug.LogError($"Could not update '{component.ScriptTypeName}'.");
				Ui.LabelControl(IMGUIUtility.InvalidId, new UiRect(row.Left + 22, row.Top, row.Width - 92, row.Height),
					component.ScriptTypeName, Font, EditorColors.Text);
				if (EditorWidgets.IconButton(Ui, id + 1, new UiRect(row.Right - 66, row.Top + 1, 65, row.Height - 2),
					EditorIcon.Trash, "Remove", Font, true, false, null, null, EditorColors.AccentStop)
					&& !target.DetachScript(index))
					Debug.LogError($"Could not remove '{component.ScriptTypeName}'.");
				FieldCount++;
				++index;
			}
			if (scriptNames.Length == 0) return;
			int choice = -1;
			if (Ui.DropdownControl(AttachScriptDropdownId, TakeRow(content, EditorColors.RowHeight), scriptNames,
				ref choice, Font, "Attach Script") && !target.AttachScript(scriptNames[choice]))
				Debug.LogError($"Could not attach '{scriptNames[choice]}'.");
			FieldCount++;
		}

		private void DrawAddComponentSection(UiRect content, GameObject target)
		{
			cursorTop += 8;
			int choice = -1;
			if (Ui.DropdownControl(AddComponentDropdownId, TakeRow(content, EditorColors.RowHeight),
				AddableComponents, ref choice, Font, "Add Component"))
				AddComponent(AddableComponents[choice], target);
			FieldCount++;
		}

		// -----------------------------------------------------------------
		// Drawing helpers
		// -----------------------------------------------------------------

		/// <summary>The rectangle for the next row, and the cursor moves past it.</summary>
		private UiRect TakeRow(UiRect content, float height)
		{
			UiRect row = new UiRect(content.Left, cursorTop, content.Width, height);
			cursorTop += height + 2.0f;
			return row;
		}

		/// <summary>The rectangle a field's control occupies, right of its name.</summary>
		private static UiRect FieldBounds(UiRect row) =>
			new UiRect(
				row.Left + EditorColors.FieldNameWidth,
				row.Top,
				MathF.Max(20.0f, row.Width - EditorColors.FieldNameWidth - 4.0f),
				row.Height);

		/// <summary>A component's title bar, which is what says where a section starts.</summary>
		internal bool IsSectionExpanded(string sTitle) => !collapsedComponents.Contains(sTitle);

		internal void SetSectionExpanded(string sTitle, bool bExpanded)
		{
			if (bExpanded) collapsedComponents.Remove(sTitle);
			else collapsedComponents.Add(sTitle);
		}

		private bool DrawSectionHeader(UiRect content, string title, EditorIcon eIcon = EditorIcon.None)
		{
			cursorTop += 8;
			UiRect row = TakeRow(content, 26);
			bool bExpanded = IsSectionExpanded(title);
			bool bClicked = Ui.InteractiveRegion(18000 + m_iSectionIndex++, row, true, out bool bHovered, out bool _);
			if (bClicked)
			{
				bExpanded = !bExpanded;
				SetSectionExpanded(title, bExpanded);
			}
			Color pIconColor = EditorColors.ForIcon(eIcon);
			Ui.Rectangle(row, bHovered ? EditorColors.Hover : EditorColors.HeaderBackground);
			Ui.Border(row, EditorColors.Border, 1.0f);
			Ui.Rectangle(new UiRect(row.Left, row.Top, 2.0f, row.Height), pIconColor);
			Ui.Chevron(new UiRect(row.Left + 6.0f, row.Top + 7.0f, 12.0f, 12.0f), bExpanded, EditorColors.TextDim);
			float fTitleLeft = row.Left + 21.0f;
			if (eIcon != EditorIcon.None)
			{
				EditorIcons.Draw(Ui, eIcon, new UiRect(fTitleLeft, row.Top + 6.5f, 13.0f, 13.0f), pIconColor);
				fTitleLeft += 18.0f;
			}
			if (Font != null && Font.IsValid)
			{
				float fTextTop = row.Top + MathF.Max(0.0f, (row.Height - Font.LineHeight) * 0.5f);
				Ui.Label(Font, title, new Vector2(fTitleLeft, fTextTop), EditorColors.TextBright);
			}
			FieldCount++;
			return bExpanded;
		}

		private void DrawFieldLabel(UiRect row, string sLabel)
		{
			if (Font == null || !Font.IsValid) return;
			float fTextTop = row.Top + MathF.Max(0.0f, (row.Height - Font.LineHeight) * 0.5f);
			Ui.Label(Font, sLabel, new Vector2(row.Left + 4.0f, fTextTop), EditorColors.TextDim);
		}

		/// <summary>A row whose value cannot be edited here.</summary>
		private void DrawReadOnlyRow(UiRect content, string label, string value)
		{
			UiRect row = TakeRow(content, EditorColors.RowHeight);
			DrawFieldLabel(row, label);
			if (Font != null && Font.IsValid)
			{
				float fTextTop = row.Top + MathF.Max(0.0f, (row.Height - Font.LineHeight) * 0.5f);
				Ui.Label(Font, value, new Vector2(row.Left + EditorColors.FieldNameWidth, fTextTop), EditorColors.Text);
			}
			FieldCount++;
		}

		/// <summary>A name and one editable number.</summary>
		private bool DrawFloatRow(UiRect content, string label, int id, ref float value, float minimum, float maximum)
		{
			UiRect row = TakeRow(content, EditorColors.RowHeight);
			DrawFieldLabel(row, label);
			FieldCount++;
			return Ui.FloatFieldControl(id, FieldBounds(row), ref value, minimum, maximum, 3, Font);
		}

		/// <summary>A name and three editable numbers, one per axis.</summary>
		private bool DrawVectorRow(UiRect content, string label, int idBase, ref Vector3 value, float minimum, float maximum)
		{
			UiRect row = TakeRow(content, EditorColors.RowHeight);
			DrawFieldLabel(row, label);

			float axisPillWidth = 14f;
			float fieldsLeft = row.Left + MathF.Min(EditorColors.FieldNameWidth, row.Width * 0.30f);
			float fieldsWidth = MathF.Max(30.0f, row.Right - fieldsLeft - 4.0f);
			float slotWidth = MathF.Max(20.0f, (fieldsWidth - 4.0f) / 3.0f);
			float fieldWidth = MathF.Max(14.0f, slotWidth - axisPillWidth);

			Span<float> components = stackalloc float[] { value.X, value.Y, value.Z };
			bool wasChanged = false;
			for (int axis = 0; axis < 3; ++axis)
			{
				float slotLeft = fieldsLeft + (axis * (slotWidth + 2.0f));
				UiRect pillBounds = new UiRect(slotLeft, row.Top + 1.0f, axisPillWidth, row.Height - 2.0f);
				Ui.Rectangle(pillBounds, AxisColor(axis));
				Ui.LabelCentered(Font, ((char)('X' + axis)).ToString(), pillBounds, EditorColors.TextBright);
				UiRect fieldBounds = new UiRect(slotLeft + axisPillWidth, row.Top, fieldWidth, row.Height);
				FieldCount++;
				if (Ui.FloatFieldControl(idBase + axis, fieldBounds, ref components[axis], minimum, maximum, 3, Font))
				{
					wasChanged = true;
				}
			}

			if (wasChanged)
			{
				value = new Vector3(components[0], components[1], components[2]);
			}
			return wasChanged;
		}

		private static Color AxisColor(int axis) => axis switch
		{
			0 => EditorColors.AxisX,
			1 => EditorColors.AxisY,
			_ => EditorColors.AxisZ,
		};

		// -----------------------------------------------------------------
		// Editing the engine
		// -----------------------------------------------------------------

		/// <summary>
		/// ONE COMPONENT IS ADDED, through the engine's own factory for that kind, and
		/// the result is logged: a control that quietly did nothing would be worse than
		/// one that fails loudly.
		/// </summary>
		private static void AddComponent(string componentName, GameObject selectedObject)
		{
			switch (componentName)
			{
				case "Mesh Filter":
					if (MeshFilter.Create(selectedObject) != null)
					{
						Debug.Log("Editor: the inspector added a Mesh Filter to '" + selectedObject.Name + "'.");
					}
					break;
				case "Mesh Renderer":
					if (MeshRenderer.Create(selectedObject) != null)
					{
						Debug.Log("Editor: the inspector added a Mesh Renderer to '" + selectedObject.Name + "'.");
					}
					break;
				case "Camera":
					if (Camera.Create(selectedObject) != null)
					{
						Debug.Log("Editor: the inspector added a Camera to '" + selectedObject.Name + "'.");
					}
					break;
				case "Directional Light":
					if (DirectionalLight.Create(selectedObject) != null)
					{
						Debug.Log("Editor: the inspector added a Directional Light to '" + selectedObject.Name + "'.");
					}
					break;
				case "Box Collider":
					if (BoxCollider.Create(selectedObject) != null)
					{
						Debug.Log("Editor: the inspector added a Box Collider to '" + selectedObject.Name + "'.");
					}
					break;
				case "Sphere Collider":
					if (SphereCollider.Create(selectedObject) != null)
					{
						Debug.Log("Editor: the inspector added a Sphere Collider to '" + selectedObject.Name + "'.");
					}
					break;
				case "Rigidbody":
					if (Rigidbody.Create(selectedObject) != null)
					{
						Debug.Log("Editor: the inspector added a Rigidbody to '" + selectedObject.Name + "'.");
					}
					break;
			}
		}

		// -----------------------------------------------------------------
		// Reading the object
		// -----------------------------------------------------------------

		/// <summary>The record of one object in this frame's scene, or null.</summary>
		private static SceneObjectRecord? FindRecord(SceneRecord? scene, uint handle)
		{
			if (scene == null || handle == 0u)
			{
				return null;
			}

			for (int objectIndex = 0; objectIndex < scene.Objects.Count; ++objectIndex)
			{
				if (scene.Objects[objectIndex].GameObjectHandle == handle)
				{
					return scene.Objects[objectIndex];
				}
			}
			return null;
		}

		/// <summary>Whether the record says the object carries a component of the given type.</summary>
		private static bool HasRecordedComponent(SceneObjectRecord? record, string componentType)
		{
			if (record == null)
			{
				return false;
			}

			for (int componentIndex = 0; componentIndex < record.Components.Count; ++componentIndex)
			{
				if (string.Equals(record.Components[componentIndex].ComponentType, componentType, StringComparison.Ordinal))
				{
					return true;
				}
			}
			return false;
		}

		/// <summary>The camera on one object, found by its owner - the engine's own query.</summary>
		private static Camera? FindCamera(GameObject gameObject)
		{
			Camera[] cameras = Camera.All();
			for (int cameraIndex = 0; cameraIndex < cameras.Length; ++cameraIndex)
			{
				GameObject? owner = cameras[cameraIndex].OwnerGameObject;
				if (owner != null && owner.NativeHandle == gameObject.NativeHandle)
				{
					return cameras[cameraIndex];
				}
			}
			return null;
		}
	}
}
