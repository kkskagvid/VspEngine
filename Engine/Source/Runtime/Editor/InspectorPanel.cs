using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

using VspEditor.Viewports;

using VspEngine;
using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor
{
	/// <summary>
	/// THE INSPECTOR VIEW: the selected object AS ITS COMPONENTS, and the one view that
	/// EDITS the scene rather than reading it.
	///
	/// WHAT IT EDITS, AND HOW. Every field here goes through the engine's PUBLIC managed
	/// API - <see cref="Transform" /> for the transform, <see cref="Camera" /> for a
	/// camera, <see cref="Collider" /> and <see cref="Rigidbody" /> for the physics
	/// components, <see cref="MeshFilter" /> for the geometry - so what a person changes
	/// is the game's own object, seen by the game in the same frame, and never a copy the
	/// editor keeps. That is the difference between this panel and the scene view's
	/// transform toolbar: the toolbar is one ROW of numbers, this is every component the
	/// object has.
	///
	/// NO EDIT RULE OF ITS OWN. A transform component is applied through
	/// <see cref="TransformToolbar.TryApplyComponent" /> - the same call the transform
	/// toolbar and the Edit menu make - so a value typed here cannot be one no other
	/// control could produce. The other components are single setters the engine exposes,
	/// and each is written once, on COMMIT.
	///
	/// WHEN A NUMBER IS COMMITTED: on Enter, or when the field loses the focus (see
	/// <see cref="EditorDraw.NumberField" />). A field that wrote on every keystroke would
	/// move an object to 1 on the way to typing 11.
	///
	/// WHAT IS SHOWN IS WHAT THE OBJECT HAS. A component the object does not carry draws
	/// no block, and the ones it does carry are read back from the engine every frame, so
	/// a block can never outlive the component it describes. The capturer's record is used
	/// only for the values the public API does not report cheaply (a mesh's vertex count,
	/// the object's children).
	/// </summary>
	internal sealed class InspectorPanel : EditorPanel
	{
		// The ids every control of this panel is submitted with. They live in a range of
		// their own so the panel's fields can never collide with another view's rows.
		private const int ComponentHeadIdBase = 4100;
		private const int AddComponentButtonId = 4900;
		private const int AddComponentMenuIdBase = 4950;

		private const int NameFieldId = 9001;
		private const int ActiveToggleId = 9002;
		private const int LayerFieldId = 9003;

		private const int PositionFieldId = 9100;
		private const int RotationFieldId = 9110;
		private const int ScaleFieldId = 9120;

		private const int ProjectionButtonId = 9200;
		private const int FieldOfViewSliderId = 9201;
		private const int NearClipFieldId = 9202;
		private const int FarClipFieldId = 9203;
		private const int OrthographicSizeFieldId = 9204;

		private const int AssignMeshButtonId = 9300;

		private const int ColliderCenterFieldId = 9310;
		private const int BoxSizeFieldId = 9320;
		private const int SphereRadiusFieldId = 9330;
		private const int RestitutionFieldId = 9340;
		private const int FrictionFieldId = 9341;

		private const int MassFieldId = 9400;
		private const int UseGravityToggleId = 9401;
		private const int IsKinematicToggleId = 9402;
		private const int LinearDragFieldId = 9403;

		/// <summary>What the Add Component control can add, in the order it offers them.</summary>
		private static readonly string[] AddableComponents =
			{ "Camera", "Mesh Renderer", "Box Collider", "Sphere Collider", "Rigidbody" };

		private readonly HashSet<string> collapsedComponents = new HashSet<string>(StringComparer.Ordinal);
		private readonly EditorDraw.FieldTextState fieldText = new EditorDraw.FieldTextState();
		private readonly TransformTarget transformTarget = new TransformTarget(null);

		private uint lastSelectedHandle;
		private int assignMeshIndex;
		private bool isAddComponentMenuShown;

		/// <summary>How many rows the last draw wrote (what the host reports).</summary>
		public int FieldCount { get; private set; }

		/// <summary>True while a transform is edited in the object's own space rather than the world's.</summary>
		public bool IsLocalSpace { get; set; }

		public void Draw(ImmediateUi ui, Font? font, UiRect bounds, GameObject? selectedObject, SceneRecord? scene)
		{
			DrawFrame(ui, bounds, font, "Inspector", EditorIcon.Properties);

			UiRect contentBounds = GetContentBounds(bounds);
			FieldCount = 0;

			if (selectedObject == null || !selectedObject.IsValid)
			{
				lastSelectedHandle = 0u;
				isAddComponentMenuShown = false;
				fieldText.ForgetAll();
				EditorDraw.LabelRow(ui, font, new UiRect(contentBounds.Left + 4.0f, contentBounds.Top, contentBounds.Width - 8.0f, RowHeight),
					"Nothing is selected.", EditorPalette.TextDim);
				return;
			}

			// A NEW SELECTION FORGETS WHAT WAS BEING TYPED: half-typed text belongs to the
			// object it was typed for, and a field that carried it to the next one would
			// commit a value nobody meant for it.
			if (selectedObject.NativeHandle != lastSelectedHandle)
			{
				lastSelectedHandle = selectedObject.NativeHandle;
				isAddComponentMenuShown = false;
				fieldText.ForgetAll();
			}

			SceneObjectRecord? record = FindRecord(scene, selectedObject.NativeHandle);
			float rowTop = contentBounds.Top;
			int fieldCount = 0;

			bool HasRoom(float height) => rowTop + height <= contentBounds.Bottom;

			void Row(string name, string value)
			{
				if (!HasRoom(RowHeight)) { return; }
				EditorDraw.PropertyRow(ui, font, new UiRect(contentBounds.Left + 6.0f, rowTop, contentBounds.Width - 12.0f, RowHeight), name, value);
				rowTop += RowHeight + 3.0f;
				++fieldCount;
			}

			// A row of three numbers, either as a TRANSFORM CHANNEL (read and written
			// through the engine's transform, with the transform toolbar's own edit rule) or
			// as a VALUE the caller reads and writes itself - a collider's centre, a box's
			// size - where committing one axis replaces that one component.
			void VectorForTransform(string name, TransformChannel channel, int idBase)
			{
				if (!HasRoom(RowHeight)) { return; }
				Vector3 value = transformTarget.Read(channel);
				UiRect rowBounds = new UiRect(contentBounds.Left + 6.0f, rowTop, contentBounds.Width - 12.0f, RowHeight);
				int axis = EditorDraw.VectorEditor(ui, font, rowBounds, idBase, fieldText, name, value, out float committed);
				rowTop += RowHeight + 3.0f;
				++fieldCount;
				if (axis >= 0)
				{
					ApplyTransform(channel, axis, committed, selectedObject);
				}
			}

			void VectorValue(string name, Vector3 value, int idBase, Action<Vector3> apply)
			{
				if (!HasRoom(RowHeight)) { return; }
				UiRect rowBounds = new UiRect(contentBounds.Left + 6.0f, rowTop, contentBounds.Width - 12.0f, RowHeight);
				int axis = EditorDraw.VectorEditor(ui, font, rowBounds, idBase, fieldText, name, value, out float committed);
				rowTop += RowHeight + 3.0f;
				++fieldCount;
				if (axis >= 0)
				{
					apply(WithComponent(value, axis, committed));
				}
			}

			void Number(string name, int id, float value, Action<float> apply)
			{
				if (!HasRoom(RowHeight)) { return; }
				UiRect rowBounds = new UiRect(contentBounds.Left + 6.0f, rowTop, contentBounds.Width - 12.0f, RowHeight);
				bool didCommit = EditorDraw.NumberRow(ui, font, rowBounds, id, fieldText, name, value, out float committed);
				rowTop += RowHeight + 3.0f;
				++fieldCount;
				if (didCommit)
				{
					apply(committed);
				}
			}

			void Toggle(string name, int id, bool value, Action<bool> apply)
			{
				if (!HasRoom(RowHeight)) { return; }
				UiRect rowBounds = new UiRect(contentBounds.Left + 6.0f, rowTop, contentBounds.Width - 12.0f, RowHeight);
				bool current = value;
				bool didChange = EditorDraw.ToggleRow(ui, font, rowBounds, id, name, ref current);
				rowTop += RowHeight + 3.0f;
				++fieldCount;
				if (didChange)
				{
					apply(current);
				}
			}

			void Slider(string name, int id, float value, float minimum, float maximum, Action<float> apply)
			{
				if (!HasRoom(RowHeight)) { return; }
				UiRect rowBounds = new UiRect(contentBounds.Left + 6.0f, rowTop, contentBounds.Width - 12.0f, RowHeight);
				float current = value;
				bool didChange = EditorDraw.SliderRow(ui, font, rowBounds, id, name, ref current, minimum, maximum);
				rowTop += RowHeight + 3.0f;
				++fieldCount;
				if (didChange)
				{
					apply(current);
				}
			}

			// -----------------------------------------------------------------
			// The object itself
			// -----------------------------------------------------------------
			DrawObjectHeader(ui, font, contentBounds, selectedObject);
			rowTop += RowHeight + 9.0f;
			++fieldCount;

			bool isActive = selectedObject.ActiveSelf;
			if (HasRoom(RowHeight))
			{
				UiRect activeBounds = new UiRect(contentBounds.Left + 6.0f, rowTop, contentBounds.Width - 12.0f, RowHeight);
				if (EditorDraw.ToggleRow(ui, font, activeBounds, ActiveToggleId, "Active", ref isActive))
				{
					selectedObject.ActiveSelf = isActive;
					Debug.Log("Editor: the inspector set '" + selectedObject.Name + "' active = " + (isActive ? "true" : "false") + ".");
				}
				rowTop += RowHeight + 3.0f;
				++fieldCount;
			}

			Number("Layer", LayerFieldId, selectedObject.Layer, value =>
			{
				selectedObject.Layer = (int)value;
				Debug.Log("Editor: the inspector set '" + selectedObject.Name + "' layer = " + ((int)value).ToString(CultureInfo.InvariantCulture) + ".");
			});

			Row("Handle", selectedObject.NativeHandle.ToString(CultureInfo.InvariantCulture));
			Row("Parent", selectedObject.Parent != null ? selectedObject.Parent.Name : "(scene root)");
			if (record != null)
			{
				Row("Children", CountChildren(scene, record.GameObjectHandle).ToString(CultureInfo.InvariantCulture));
			}

			// -----------------------------------------------------------------
			// Transform
			// -----------------------------------------------------------------
			Transform? transform = selectedObject.HasValidTransform ? selectedObject.Transform : null;
			if (transform != null &&
				BeginComponent(ui, font, contentBounds, ComponentHeadIdBase + 1, "Transform", EditorIcon.Mesh, EditorPalette.NodeMesh, ref rowTop, ref fieldCount))
			{
				transformTarget.SetTransform(transform);
				transformTarget.IsLocalSpace = IsLocalSpace;
				VectorForTransform("Position", TransformChannel.Position, PositionFieldId);
				VectorForTransform("Rotation", TransformChannel.Rotation, RotationFieldId);
				VectorForTransform("Scale", TransformChannel.Scale, ScaleFieldId);
			}

			// -----------------------------------------------------------------
			// Camera
			// -----------------------------------------------------------------
			Camera? camera = FindCamera(selectedObject);
			if (camera != null &&
				BeginComponent(ui, font, contentBounds, ComponentHeadIdBase + 2, "Camera", EditorIcon.Camera, EditorPalette.NodeCamera, ref rowTop, ref fieldCount))
			{
				if (HasRoom(RowHeight))
				{
					string projectionName = camera.ProjectionMode == CameraProjectionMode.Orthographic ? "Orthographic" : "Perspective";
					UiRect projectionBounds = new UiRect(contentBounds.Left + 6.0f, rowTop, contentBounds.Width - 12.0f, RowHeight);
					EditorDraw.Text(ui, font, new UiRect(projectionBounds.Left, projectionBounds.Top, 100.0f, projectionBounds.Height), "Projection", EditorPalette.TextDim);
					UiRect buttonBounds = new UiRect(projectionBounds.Left + 100.0f, projectionBounds.Top, MathF.Max(40.0f, projectionBounds.Width - 100.0f), projectionBounds.Height);
					if (EditorDraw.TextButton(ui, font, buttonBounds, ProjectionButtonId, projectionName, false, false))
					{
						camera.ProjectionMode = camera.ProjectionMode == CameraProjectionMode.Orthographic
							? CameraProjectionMode.Perspective
							: CameraProjectionMode.Orthographic;
						Debug.Log("Editor: the inspector set '" + selectedObject.Name + "' camera projection to " + camera.ProjectionMode + ".");
					}
					rowTop += RowHeight + 3.0f;
					++fieldCount;
				}

				if (camera.ProjectionMode == CameraProjectionMode.Orthographic)
				{
					Number("Orthographic Size", OrthographicSizeFieldId, camera.OrthographicSize, value =>
					{
						camera.OrthographicSize = MathF.Max(0.01f, value);
						Debug.Log("Editor: the inspector set '" + selectedObject.Name + "' camera size to " + EditorDraw.FormatNumber(camera.OrthographicSize) + ".");
					});
				}
				else
				{
					Slider("Field of View", FieldOfViewSliderId, camera.FieldOfView, 1.0f, 179.0f, value =>
					{
						camera.FieldOfView = value;
						Debug.Log("Editor: the inspector set '" + selectedObject.Name + "' camera field of view to " + EditorDraw.FormatNumber(value) + ".");
					});
				}

				Number("Near Clip", NearClipFieldId, camera.NearClipPlane, value =>
				{
					camera.NearClipPlane = MathF.Max(0.001f, value);
					Debug.Log("Editor: the inspector set '" + selectedObject.Name + "' camera near clip to " + EditorDraw.FormatNumber(camera.NearClipPlane) + ".");
				});
				Number("Far Clip", FarClipFieldId, camera.FarClipPlane, value =>
				{
					camera.FarClipPlane = MathF.Max(camera.NearClipPlane + 0.001f, value);
					Debug.Log("Editor: the inspector set '" + selectedObject.Name + "' camera far clip to " + EditorDraw.FormatNumber(camera.FarClipPlane) + ".");
				});
			}

			// -----------------------------------------------------------------
			// Mesh filter and renderer
			// -----------------------------------------------------------------
			MeshFilter? meshFilter = MeshRenderer.FindMeshFilter(selectedObject);
			bool hasMeshFilter = meshFilter != null || HasRecordedComponent(record, SceneComponentRecord.MeshFilterType);
			if (hasMeshFilter &&
				BeginComponent(ui, font, contentBounds, ComponentHeadIdBase + 3, "Mesh Filter", EditorIcon.Mesh, EditorPalette.NodeMesh, ref rowTop, ref fieldCount))
			{
				Mesh? currentMesh = meshFilter?.Mesh;
				Row("Mesh", currentMesh != null ? MeshName(currentMesh) : "(none)");
				if (meshFilter != null && HasRoom(RowHeight + 4.0f))
				{
					UiRect assignBounds = new UiRect(
						contentBounds.Left + MathF.Max(6.0f, (contentBounds.Width - 150.0f) * 0.5f),
						rowTop,
						MathF.Min(150.0f, contentBounds.Width - 12.0f),
						RowHeight + 2.0f);
					if (EditorDraw.Button(ui, font, assignBounds, AssignMeshButtonId, "Assign " + BuiltinMeshNames[assignMeshIndex]))
					{
						AssignBuiltinMesh(meshFilter, selectedObject);
					}
					rowTop += RowHeight + 5.0f;
					++fieldCount;
				}
			}

			if (HasRecordedComponent(record, SceneComponentRecord.MeshRendererType) &&
				BeginComponent(ui, font, contentBounds, ComponentHeadIdBase + 4, "Mesh Renderer", EditorIcon.Prefab, EditorPalette.NodeMesh, ref rowTop, ref fieldCount))
			{
				Row("Draws", "through the mesh filter beside it");
			}

			// -----------------------------------------------------------------
			// Physics
			// -----------------------------------------------------------------
			Collider? collider = FindCollider(selectedObject);
			if (collider != null &&
				BeginComponent(ui, font, contentBounds, ComponentHeadIdBase + 5, DescribeCollider(collider), EditorIcon.Prefab, EditorPalette.NodeMesh, ref rowTop, ref fieldCount))
			{
				VectorValue("Center", collider.Center, ColliderCenterFieldId, value =>
				{
					collider.Center = value;
					Debug.Log("Editor: the inspector set the collider's centre to " + Describe(value) + ".");
				});

				if (collider is BoxCollider box)
				{
					VectorValue("Size", box.Size, BoxSizeFieldId, value =>
					{
						box.Size = value;
						Debug.Log("Editor: the inspector set the box collider's size to " + Describe(value) + ".");
					});
				}

				if (collider is SphereCollider sphere)
				{
					Number("Radius", SphereRadiusFieldId, sphere.Radius, value =>
					{
						sphere.Radius = MathF.Max(0.001f, value);
						Debug.Log("Editor: the inspector set the sphere collider's radius to " + EditorDraw.FormatNumber(sphere.Radius) + ".");
					});
				}

				Number("Restitution", RestitutionFieldId, collider.Restitution, value =>
				{
					collider.Restitution = Math.Clamp(value, 0.0f, 1.0f);
					Debug.Log("Editor: the inspector set the collider's restitution to " + EditorDraw.FormatNumber(collider.Restitution) + ".");
				});
				Number("Friction", FrictionFieldId, collider.Friction, value =>
				{
					collider.Friction = MathF.Max(0.0f, value);
					Debug.Log("Editor: the inspector set the collider's friction to " + EditorDraw.FormatNumber(collider.Friction) + ".");
				});
			}

			Rigidbody? rigidbody = Rigidbody.Get(selectedObject);
			if (rigidbody != null &&
				BeginComponent(ui, font, contentBounds, ComponentHeadIdBase + 6, "Rigidbody", EditorIcon.Prefab, EditorPalette.NodeCamera, ref rowTop, ref fieldCount))
			{
				Number("Mass", MassFieldId, rigidbody.Mass, value =>
				{
					rigidbody.Mass = MathF.Max(0.0001f, value);
					Debug.Log("Editor: the inspector set the rigidbody's mass to " + EditorDraw.FormatNumber(rigidbody.Mass) + ".");
				});
				Toggle("Use Gravity", UseGravityToggleId, rigidbody.UseGravity, value =>
				{
					rigidbody.UseGravity = value;
					Debug.Log("Editor: the inspector set the rigidbody's Use Gravity = " + (value ? "true" : "false") + ".");
				});
				Toggle("Is Kinematic", IsKinematicToggleId, rigidbody.IsKinematic, value =>
				{
					rigidbody.IsKinematic = value;
					Debug.Log("Editor: the inspector set the rigidbody's Is Kinematic = " + (value ? "true" : "false") + ".");
				});
				Number("Linear Drag", LinearDragFieldId, rigidbody.LinearDrag, value =>
				{
					rigidbody.LinearDrag = MathF.Max(0.0f, value);
					Debug.Log("Editor: the inspector set the rigidbody's linear drag to " + EditorDraw.FormatNumber(rigidbody.LinearDrag) + ".");
				});
			}

			// -----------------------------------------------------------------
			// Add Component
			// -----------------------------------------------------------------
			if (HasRoom(RowHeight + 8.0f))
			{
				UiRect buttonBounds = new UiRect(
					contentBounds.Left + MathF.Max(6.0f, (contentBounds.Width - 150.0f) * 0.5f),
					rowTop + 6.0f,
					MathF.Min(150.0f, contentBounds.Width - 12.0f),
					RowHeight + 4.0f);
				if (EditorDraw.Button(ui, font, buttonBounds, AddComponentButtonId, isAddComponentMenuShown ? "Add Component ▴" : "Add Component"))
				{
					isAddComponentMenuShown = !isAddComponentMenuShown;
				}
				rowTop += RowHeight + 12.0f;
				++fieldCount;
			}

			if (isAddComponentMenuShown)
			{
				for (int componentIndex = 0; componentIndex < AddableComponents.Length; ++componentIndex)
				{
					if (!HasRoom(RowHeight)) { break; }
					UiRect itemBounds = new UiRect(contentBounds.Left + 6.0f, rowTop, contentBounds.Width - 12.0f, RowHeight);
					bool wasClicked = EditorDraw.TextButton(ui, font, itemBounds, AddComponentMenuIdBase + componentIndex, AddableComponents[componentIndex]);
					rowTop += RowHeight + 2.0f;
					++fieldCount;
					if (wasClicked)
					{
						AddComponent(AddableComponents[componentIndex], selectedObject);
						isAddComponentMenuShown = false;
					}
				}
			}

			FieldCount = fieldCount;
		}

		// -----------------------------------------------------------------
		// The object's own header
		// -----------------------------------------------------------------

		/// <summary>
		/// The head of the selected object: the box that says whether it is active, its
		/// name - which a person can RENAME, because a name is the game's own property -
		/// and the design's "Static" readout.
		/// </summary>
		private void DrawObjectHeader(ImmediateUi ui, Font? font, UiRect contentBounds, GameObject selectedObject)
		{
			UiRect headerBounds = new UiRect(contentBounds.Left, contentBounds.Top, contentBounds.Width, RowHeight + 6.0f);
			ui.Rectangle(headerBounds, EditorPalette.ComponentBackground);

			UiRect checkBounds = new UiRect(headerBounds.Left + 7.0f, headerBounds.Top + 6.0f, 14.0f, 14.0f);
			ui.Rectangle(checkBounds, EditorPalette.InputBackground);
			ui.Border(checkBounds, EditorPalette.Border, ui.Theme.LineThickness);
			if (selectedObject.ActiveSelf)
			{
				ui.Rectangle(checkBounds.Deflate(4.0f), EditorPalette.TextBright);
			}

			UiRect nameBounds = new UiRect(headerBounds.Left + 28.0f, headerBounds.Top + 3.0f, MathF.Max(20.0f, headerBounds.Width - 120.0f), headerBounds.Height - 6.0f);
			string name = selectedObject.Name ?? string.Empty;
			if (ui.InputFieldControl(NameFieldId, nameBounds, ref name, font, "Object name") &&
				!string.IsNullOrWhiteSpace(name) &&
				!string.Equals(name, selectedObject.Name, StringComparison.Ordinal))
			{
				selectedObject.Name = name;
				Debug.Log("Editor: the inspector renamed the selected object to '" + name + "'.");
			}

			float tailWidth = MathF.Min(70.0f, headerBounds.Width * 0.28f);
			EditorDraw.Text(
				ui,
				font,
				new UiRect(headerBounds.Right - tailWidth - 18.0f, headerBounds.Top, tailWidth, headerBounds.Height),
				"Static",
				EditorPalette.TextDim);
			EditorDraw.Caret(ui, headerBounds.Right - 15.0f, headerBounds.Top + 10.0f, true);
		}

		/// <summary>
		/// Draws a component's head and reports whether its rows should be drawn: a
		/// collapsed component keeps its head and hides everything under it, which is the
		/// one piece of state this view owns.
		/// </summary>
		private bool BeginComponent(
			ImmediateUi ui,
			Font? font,
			UiRect contentBounds,
			int headId,
			string title,
			EditorIcon icon,
			Color iconColor,
			ref float rowTop,
			ref int fieldCount)
		{
			if (rowTop + RowHeight + 4.0f > contentBounds.Bottom)
			{
				return false;
			}

			bool isExpanded = !collapsedComponents.Contains(title);
			UiRect headBounds = new UiRect(contentBounds.Left, rowTop, contentBounds.Width, RowHeight + 4.0f);
			if (EditorDraw.ComponentHead(ui, font, headBounds, headId, title, icon, isExpanded, iconColor))
			{
				if (!collapsedComponents.Remove(title))
				{
					collapsedComponents.Add(title);
				}
			}

			rowTop += RowHeight + 8.0f;
			++fieldCount;
			return isExpanded;
		}

		// -----------------------------------------------------------------
		// Applying an edit
		// -----------------------------------------------------------------

		/// <summary>
		/// One component of one transform channel, through the SAME rule the transform
		/// toolbar and the Edit menu use - so an edit made here cannot reach a value no
		/// other control could, and a refusal is reported rather than swallowed.
		/// </summary>
		private void ApplyTransform(TransformChannel channel, int axis, float value, GameObject selectedObject)
		{
			TransformTarget target = new TransformTarget(selectedObject.HasValidTransform ? selectedObject.Transform : null)
			{
				IsLocalSpace = IsLocalSpace,
			};
			if (!target.IsValid)
			{
				Debug.LogError("InspectorPanel: the selected object has no transform to edit.");
				return;
			}

			if (!TransformToolbar.TryApplyComponent(target, channel, axis, value, out string errorText))
			{
				Debug.LogError("InspectorPanel: the transform edit was refused: " + errorText);
				return;
			}

			Vector3 changed = target.Read(channel);
			Debug.Log("Editor: the inspector changed '" + selectedObject.Name + "' " + DescribeChannel(channel)
				+ " to (" + EditorDraw.FormatNumber(changed.X) + ", " + EditorDraw.FormatNumber(changed.Y) + ", "
				+ EditorDraw.FormatNumber(changed.Z) + ").");
		}

		/// <summary>
		/// ONE COMPONENT IS ADDED, through the engine's own factory for that kind, and
		/// the result is logged: a control that quietly did nothing would be worse than
		/// one that fails loudly.
		/// </summary>
		private static void AddComponent(string componentName, GameObject selectedObject)
		{
			switch (componentName)
			{
				case "Camera":
					if (Camera.Create(selectedObject) != null)
					{
						Debug.Log("Editor: the inspector added a Camera to '" + selectedObject.Name + "'.");
					}
					break;
				case "Mesh Renderer":
					if (MeshRenderer.Create(selectedObject) != null)
					{
						Debug.Log("Editor: the inspector added a Mesh Renderer to '" + selectedObject.Name + "'.");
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

		/// <summary>
		/// Gives the object's mesh filter one of the engine's own primitives, cycling
		/// through them: a mesh is what makes an object visible, and the engine builds
		/// these three itself, so the editor can hand one over without a mesh browser.
		/// </summary>
		private void AssignBuiltinMesh(MeshFilter meshFilter, GameObject selectedObject)
		{
			Mesh? mesh = assignMeshIndex switch
			{
				1 => Mesh.CreateSphere(0.5f, 24, 16),
				2 => Mesh.CreatePlane(10.0f, 10.0f, 4, 4),
				_ => Mesh.CreateCube(1.0f),
			};

			if (mesh == null)
			{
				Debug.LogError("InspectorPanel: the engine could not build the '" + BuiltinMeshNames[assignMeshIndex] + "' mesh.");
				return;
			}

			meshFilter.Mesh = mesh;
			Debug.Log("Editor: the inspector set '" + selectedObject.Name + "' mesh to " + BuiltinMeshNames[assignMeshIndex] + ".");
			assignMeshIndex = (assignMeshIndex + 1) % BuiltinMeshNames.Length;
		}

		private static readonly string[] BuiltinMeshNames = { "Cube", "Sphere", "Plane" };

		/// <summary>The same vector with ONE component replaced, which is how a vector row edits.</summary>
		private static Vector3 WithComponent(Vector3 value, int axis, float component) => axis switch
		{
			0 => new Vector3(component, value.Y, value.Z),
			1 => new Vector3(value.X, component, value.Z),
			_ => new Vector3(value.X, value.Y, component),
		};

		// -----------------------------------------------------------------
		// Reading the object
		// -----------------------------------------------------------------

		private static Camera? FindCamera(GameObject gameObject)
		{
			foreach (Camera camera in Camera.All())
			{
				if (camera != null && camera.IsValid && camera.OwnerGameObject != null &&
					camera.OwnerGameObject.NativeHandle == gameObject.NativeHandle)
				{
					return camera;
				}
			}
			return null;
		}

		private static Collider? FindCollider(GameObject gameObject)
		{
			foreach (Collider collider in Collider.GetColliders(gameObject))
			{
				if (collider != null && collider.IsValid)
				{
					return collider;
				}
			}
			return null;
		}

		private static bool HasRecordedComponent(SceneObjectRecord? record, string componentType)
		{
			if (record == null)
			{
				return false;
			}

			foreach (SceneComponentRecord component in record.Components)
			{
				if (string.Equals(component.ComponentType, componentType, StringComparison.Ordinal))
				{
					return true;
				}
			}
			return false;
		}

		private static SceneObjectRecord? FindRecord(SceneRecord? scene, uint handle)
		{
			if (scene == null)
			{
				return null;
			}

			foreach (SceneObjectRecord record in scene.Objects)
			{
				if (record.GameObjectHandle == handle)
				{
					return record;
				}
			}
			return null;
		}

		private static int CountChildren(SceneRecord? scene, uint parentHandle)
		{
			if (scene == null || parentHandle == 0u)
			{
				return 0;
			}

			int childCount = 0;
			foreach (SceneObjectRecord record in scene.Objects)
			{
				if (record.ParentGameObjectHandle == parentHandle && record.GameObjectHandle != parentHandle)
				{
					++childCount;
				}
			}
			return childCount;
		}

		/// <summary>The mesh's own name, or the engine's kind when it has none of its own.</summary>
		private static string MeshName(Mesh mesh) =>
			string.IsNullOrEmpty(mesh.Name) ? "(unnamed mesh)" : mesh.Name;

		/// <summary>A collider's block is titled by what SHAPE it is.</summary>
		private static string DescribeCollider(Collider collider) => collider.Shape switch
		{
			ColliderShape.Box => "Box Collider",
			ColliderShape.Sphere => "Sphere Collider",
			ColliderShape.Mesh => "Mesh Collider",
			_ => "Collider",
		};

		private static string Describe(Vector3 value) =>
			"(" + EditorDraw.FormatNumber(value.X) + ", " + EditorDraw.FormatNumber(value.Y) + ", " + EditorDraw.FormatNumber(value.Z) + ")";

		/// <summary>The channel's name, as a person reads it in a log.</summary>
		private static string DescribeChannel(TransformChannel channel) => channel switch
		{
			TransformChannel.Rotation => "rotation",
			TransformChannel.Scale => "scale",
			_ => "position",
		};
	}
}
