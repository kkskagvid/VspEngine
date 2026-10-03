using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

using VspEngine;
using VspEngine.Rendering;
using VspEngine.UI;

namespace VspEditor.Viewports
{
	/// <summary>
	/// THE HOST THE VIEWS WERE WAITING FOR: it renders a view's camera into an
	/// offscreen target and hands the target to the panel that shows it.
	///
	/// WHY IT EXISTS. A viewport panel draws what a target holds and owns nothing -
	/// that is what keeps it a view rather than a renderer - so SOMEBODY has to
	/// create the target, draw the scene into it and give it back. This is that
	/// somebody, and it is the editor's own because an editor shows a scene before
	/// any game pipeline exists: a run that hosts the editor as its application has
	/// no game to draw the scene, so the editor has to.
	///
	/// WHAT IT DRAWS WITH. One engine shader (<c>Vsp/SceneView</c>, declared by the
	/// engine so a tool can draw a mesh without shipping a shader of its own), one
	/// pipeline, one target per view and one pair of buffers per mesh. A draw is a
	/// mesh at its world matrix in a flat colour, which is what the editor knows
	/// about the scene: geometry and where it is. Reading a material's own values
	/// would mean reading a shader's properties, which is a game's business.
	///
	/// WHERE IT RUNS. From the pipeline's OFF-SCREEN PREPASS, with no render pass
	/// open: the engine documents that hook as exactly this - a pass of its own on a
	/// render target, before the frame's own pass exists - and it hands the frame
	/// back to the back buffer afterwards, so a view here cannot capture the frame.
	///
	/// Nothing here throws. A step that cannot be done is logged, reported by the
	/// view as "no picture yet", and retried on a later frame.
	/// </summary>
	internal sealed class EditorViewportRenderer : IDisposable
	{
		// The vertex layout the engine's scene-view shader declares: POSITION at
		// location 0 and NORMAL at location 1, both float3, interleaved - the same
		// shape the engine's depth pass reads, so a mesh that draws in one draws in
		// the other.
		private const int VertexStride = 24;

		// The name the container is LOADED by, which is the container file's own name
		// in the engine's shader directory: the engine stages its runtime shaders flat
		// (Engine/Shaders/Runtime/SceneView.vsf becomes Shaders/SceneView.vsfo) and the
		// loader resolves "<name>.vsfo" against that directory, so a name carrying the
		// shader's "Vsp/" prefix - which is its INTERNAL name, in the container - would
		// ask for a "Vsp" subdirectory that the staging does not create.
		private const string SceneViewShaderName = "SceneView";
		private const string SceneViewLightMode = "Unlit";

		// What a view is cleared to before the scene is drawn into it: a dark
		// neutral, so geometry that is not lit is still readable against it.
		private static readonly Color ViewClearColor = new Color(0.10f, 0.11f, 0.13f, 1.0f);

		// The flat colour the editor draws a mesh in when it has nothing else to say
		// about it.
		private static readonly Vector4 DefaultMeshColor = new Vector4(0.72f, 0.74f, 0.78f, 1.0f);

		private readonly Dictionary<uint, MeshBuffers> buffersByMesh = new Dictionary<uint, MeshBuffers>();

		private Shader? sceneViewShader;
		private GraphicsPipeline? sceneViewPipeline;
		private bool hasReportedPipelineFailure;
		private bool hasReportedEmptyDrawList;

		private RenderTarget? sceneViewTarget;
		private RenderTarget? gameViewTarget;
		private int sceneTargetWidth;
		private int sceneTargetHeight;
		private int gameTargetWidth;
		private int gameTargetHeight;

		/// <summary>Draws submitted by the views of the last frame (for a host that reports).</summary>
		public int DrawnDrawCount { get; private set; }

		/// <summary>Views rendered in the current frame (0, 1 or 2).</summary>
		public int RenderedViewCount { get; private set; }

		/// <summary>True once the shader and its pipeline exist.</summary>
		public bool IsReady => sceneViewPipeline != null && sceneViewPipeline.IsValid;

		/// <summary>The target the Scene view shows, or null while it has none.</summary>
		public RenderTarget? SceneViewTarget => sceneViewTarget;

		/// <summary>The target the Game view shows, or null while it has none.</summary>
		public RenderTarget? GameViewTarget => gameViewTarget;

		/// <summary>
		/// The per-draw block the engine's scene-view shader declares: where the draw
		/// is and what colour it is drawn in. The layout has to stay identical to the
		/// VspPreDraw block of SceneViewCommon.hlsl (64 bytes + 16), and WorldMatrix is
		/// uploaded as a System.Numerics.Matrix4x4, which is why the shader declares it
		/// row_major.
		/// </summary>
		[StructLayout(LayoutKind.Sequential, Pack = 4)]
		private struct SceneViewDrawConstants
		{
			public Matrix4x4 WorldMatrix;   // offset 0
			public Vector4 DiffuseColor;    // offset 64
		}

		/// <summary>One mesh's geometry on the device, and the shape it was built from.</summary>
		private struct MeshBuffers
		{
			public VertexBuffer? Vertices;
			public IndexBuffer? Indices;
			public int VertexCount;
			public int TriangleCount;
		}

		/// <summary>
		/// Makes sure a target of the given size exists for a view, re-creating it
		/// when the size changed. False - with the reason already logged - when the
		/// device refused one.
		/// </summary>
		public bool EnsureTarget(string viewName, int width, int height, bool isSceneView)
		{
			if (width <= 0 || height <= 0)
			{
				// A view that was never laid out has no size yet: not an error, and
				// not something to log every frame.
				return false;
			}

			RenderTarget? current = isSceneView ? sceneViewTarget : gameViewTarget;
			int currentWidth = isSceneView ? sceneTargetWidth : gameTargetWidth;
			int currentHeight = isSceneView ? sceneTargetHeight : gameTargetHeight;
			if (current != null && current.IsValid && currentWidth == width && currentHeight == height)
			{
				return true;
			}

			current?.Dispose();

			RenderTarget? created = RenderTarget.Create(width, height, true);
			if (created == null)
			{
				Debug.LogError("Editor viewport renderer: the '" + viewName + "' view could not get a "
					+ width + "x" + height + " offscreen target, so it keeps its placeholder.");
				if (isSceneView) { sceneViewTarget = null; sceneTargetWidth = 0; sceneTargetHeight = 0; }
				else { gameViewTarget = null; gameTargetWidth = 0; gameTargetHeight = 0; }
				return false;
			}

			if (isSceneView)
			{
				sceneViewTarget = created;
				sceneTargetWidth = width;
				sceneTargetHeight = height;
			}
			else
			{
				gameViewTarget = created;
				gameTargetWidth = width;
				gameTargetHeight = height;
			}

			Debug.Log("Editor viewport renderer: the '" + viewName + "' view renders into a "
				+ width + "x" + height + " offscreen target (colour slot " + created.ColorBindlessSlot + ").");
			return true;
		}

		/// <summary>
		/// Renders one view: the scene's drawables through the given camera, into the
		/// given target, inside a pass of its own. False when there was nothing to
		/// render with (reported here, once per reason).
		/// </summary>
		public bool RenderView(
			CommandBuffer commandBuffer,
			string viewName,
			Camera? viewCamera,
			RenderTarget? target,
			IReadOnlyList<RenderDrawItem> drawItems)
		{
			if (commandBuffer == null || target == null || !target.IsValid)
			{
				return false;
			}

			if (viewCamera == null || !viewCamera.IsValid)
			{
				// A view with no camera has nothing to look through; the panel says
				// so in its own report, so this is not repeated into the log.
				return false;
			}

			if (!EnsurePipeline())
			{
				return false;
			}

			// The view's pass. A prepass runs with no render pass open, so this one
			// opens and closes its own - and the engine hands the frame back to the
			// back buffer after every prepass, so the frame cannot be captured here.
			commandBuffer.SetRenderTarget(target, ViewClearColor);
			commandBuffer.BeginRenderPass(ViewClearColor);

			// The camera of THIS view is FRAME state, which is why the prepass hook is
			// where a renderer draws from a camera that is not the frame's - the same
			// reason the engine's shadow pass runs here. The host restores the frame's
			// own camera when it is done with the views.
			commandBuffer.SetCamera(viewCamera);
			commandBuffer.BindPipeline(sceneViewPipeline!);

			int drawnDrawCount = 0;
			for (int drawIndex = 0; drawIndex < drawItems.Count; ++drawIndex)
			{
				RenderDrawItem drawItem = drawItems[drawIndex];
				if (!DrawDrawItem(commandBuffer, drawItem))
				{
					continue;
				}
				++drawnDrawCount;
			}

			commandBuffer.EndRenderPass();

			// A view can be legitimately EMPTY, and saying so ONCE is the difference
			// between "the editor is broken" and "this run's scene holds nothing the
			// engine can draw": the frame's draw list is built from renderable
			// COMPONENTS, and a game that draws through its own buffers has none that
			// carry a mesh.
			ReportEmptyDrawListOnce(viewName, drawItems, drawnDrawCount);

			DrawnDrawCount += drawnDrawCount;
			++RenderedViewCount;
			return true;
		}

		/// <summary>
		/// Says once - and only once - why a view's picture is empty, with the numbers
		/// that make it checkable: how many renderable components the frame held and how
		/// many of them the view was able to draw.
		/// </summary>
		private void ReportEmptyDrawListOnce(string viewName, IReadOnlyList<RenderDrawItem> drawItems, int drawnDrawCount)
		{
			if (drawnDrawCount > 0 || hasReportedEmptyDrawList)
			{
				return;
			}

			hasReportedEmptyDrawList = true;

			// WHERE the undrawable items are, as well as how many: a component handle
			// means nothing in a log, and a position is what tells a reader which object
			// of the scene the frame holds and cannot draw.
			string itemList = string.Empty;
			for (int itemIndex = 0; itemIndex < drawItems.Count && itemIndex < 8; ++itemIndex)
			{
				Vector3 itemPosition = drawItems[itemIndex].Position;
				itemList += (itemIndex == 0 ? " " : ", ") + "[at ("
					+ FormatComponent(itemPosition.X) + ", " + FormatComponent(itemPosition.Y) + ", "
					+ FormatComponent(itemPosition.Z) + ")]";
			}

			Debug.Log("Editor viewport renderer: the '" + viewName + "' view holds a picture but drew nothing: the "
				+ "frame's draw list holds " + drawItems.Count + " renderable component(s) and none of them could be "
				+ "resolved to a mesh - a game that draws through its own buffers has no mesh renderer to draw."
				+ (itemList.Length > 0 ? " They are" + itemList + "." : string.Empty));
		}

		/// <summary>One number of a position, at the precision a step is worth reading at.</summary>
		private static string FormatComponent(float value) =>
			value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

		/// <summary>Records one drawable, or reports why it could not be drawn.</summary>
		private bool DrawDrawItem(CommandBuffer commandBuffer, RenderDrawItem drawItem)
		{
			Mesh? mesh = MeshRenderer.ResolveMesh(drawItem.ComponentHandle);
			if (mesh == null || !mesh.IsValid)
			{
				// A renderable without a mesh is part of the draw list and simply has
				// nothing to draw: the engine documents that, so it is not a failure.
				return false;
			}

			MeshBuffers buffers = GetOrCreateMeshBuffers(mesh);
			if (buffers.Vertices == null || buffers.Indices == null || buffers.TriangleCount <= 0)
			{
				return false;
			}

			SceneViewDrawConstants drawConstants = default;
			drawConstants.WorldMatrix = drawItem.WorldMatrix;
			drawConstants.DiffuseColor = DefaultMeshColor;

			commandBuffer.BindVertexBuffer(buffers.Vertices);
			commandBuffer.BindIndexBuffer(buffers.Indices);
			commandBuffer.SetDrawConstants(in drawConstants);
			commandBuffer.DrawIndexed((uint)(buffers.TriangleCount * 3));
			return true;
		}

		/// <summary>
		/// The device buffers of a mesh, built the first time it is drawn and reused
		/// afterwards. A mesh whose vertex or triangle count changed is rebuilt, which
		/// is what keeps an edited scene from drawing the geometry it had before.
		/// </summary>
		private MeshBuffers GetOrCreateMeshBuffers(Mesh mesh)
		{
			uint meshHandle = mesh.NativeHandle;
			int vertexCount = mesh.VertexCount;
			int triangleCount = mesh.TriangleCount;

			if (buffersByMesh.TryGetValue(meshHandle, out MeshBuffers cached))
			{
				if (cached.VertexCount == vertexCount && cached.TriangleCount == triangleCount)
				{
					return cached;
				}

				cached.Vertices?.Dispose();
				cached.Indices?.Dispose();
				buffersByMesh.Remove(meshHandle);
			}

			if (vertexCount <= 0 || triangleCount <= 0)
			{
				return default;
			}

			Vector3[] positions = mesh.Vertices;
			Vector3[] normals = mesh.Normals;
			uint[] triangles = mesh.Triangles;
			if (positions.Length != vertexCount || triangles.Length != triangleCount * 3)
			{
				Debug.LogError("Editor viewport renderer: mesh " + meshHandle + " reports "
					+ vertexCount + " vertex/vertex(es) and " + triangleCount
					+ " triangle(s) but handed over " + positions.Length + " and " + (triangles.Length / 3)
					+ "; the draw is skipped rather than read past its data.");
				return default;
			}

			SceneViewVertex[] vertices = new SceneViewVertex[vertexCount];
			for (int vertexIndex = 0; vertexIndex < vertexCount; ++vertexIndex)
			{
				vertices[vertexIndex].Position = positions[vertexIndex];
				vertices[vertexIndex].Normal = vertexIndex < normals.Length ? normals[vertexIndex] : Vector3.UnitY;
			}

			VertexBuffer? vertexBuffer = new VertexBuffer((uint)(vertexCount * VertexStride));
			IndexBuffer? indexBuffer = new IndexBuffer((uint)triangles.Length);
			if (!vertexBuffer.IsValid || !indexBuffer.IsValid)
			{
				vertexBuffer.Dispose();
				indexBuffer.Dispose();
				Debug.LogError("Editor viewport renderer: the buffers of mesh " + meshHandle
					+ " could not be created; the mesh is not drawn.");
				return default;
			}

			if (!vertexBuffer.Update<SceneViewVertex>(vertices) || !indexBuffer.Update(triangles))
			{
				vertexBuffer.Dispose();
				indexBuffer.Dispose();
				Debug.LogError("Editor viewport renderer: the buffers of mesh " + meshHandle
					+ " could not be filled; the mesh is not drawn.");
				return default;
			}

			MeshBuffers created = default;
			created.Vertices = vertexBuffer;
			created.Indices = indexBuffer;
			created.VertexCount = vertexCount;
			created.TriangleCount = triangleCount;
			buffersByMesh[meshHandle] = created;
			return created;
		}

		/// <summary>
		/// Loads the engine's scene-view shader and builds the pipeline it is drawn
		/// with, once. A failure is reported ONCE: retrying it every frame would fill
		/// the log with the same line while the views say what they are missing.
		/// </summary>
		private bool EnsurePipeline()
		{
			if (IsReady)
			{
				return true;
			}

			if (sceneViewShader == null)
			{
				sceneViewShader = Shader.Load(SceneViewShaderName);
				if (sceneViewShader == null)
				{
					ReportPipelineFailureOnce("the engine's '" + SceneViewShaderName + "' shader could not be loaded");
					return false;
				}
			}

			int passIndex = sceneViewShader.ResolvePassIndex(0, SceneViewLightMode);
			if (passIndex < 0)
			{
				ReportPipelineFailureOnce("the engine's '" + SceneViewShaderName
					+ "' shader has no pass with LightMode = \"" + SceneViewLightMode + "\"");
				return false;
			}

			ShaderModule? vertexStage = CreateStageModule(sceneViewShader, passIndex, ShaderStage.Vertex);
			ShaderModule? fragmentStage = CreateStageModule(sceneViewShader, passIndex, ShaderStage.Fragment);
			if (vertexStage == null || fragmentStage == null)
			{
				vertexStage?.Dispose();
				fragmentStage?.Dispose();
				ReportPipelineFailureOnce("a stage module of the engine's '" + SceneViewShaderName
					+ "' shader could not be handed to the backend");
				return false;
			}

			GraphicsPipeline? pipeline = null;
			using (GraphicsPipelineBuilder builder = new GraphicsPipelineBuilder())
			{
				if (builder.IsValid)
				{
					builder
						.SetShader(ShaderStage.Vertex, vertexStage)
						.SetShader(ShaderStage.Fragment, fragmentStage)
						.SetVertexLayout(
							VertexStride,
							new VertexAttribute(0, 3, 0),     // position
							new VertexAttribute(1, 3, 12))    // normal
						.SetTopology(PrimitiveTopology.TriangleList)
						.SetCullMode(CullMode.Back)           // the scene is made of closed shapes
						.SetDepthTest(true, true, CompareOperation.LessOrEqual)
						.SetBlendEnabled(false);              // an editor's view is opaque geometry

					pipeline = builder.Build();
				}
			}

			vertexStage.Dispose();
			fragmentStage.Dispose();

			if (pipeline == null || !pipeline.IsValid)
			{
				ReportPipelineFailureOnce("the pipeline of the engine's '" + SceneViewShaderName + "' shader could not be created");
				pipeline?.Dispose();
				return false;
			}

			sceneViewPipeline = pipeline;
			Debug.Log("Editor viewport renderer: the views draw the scene with the engine's '"
				+ SceneViewShaderName + "' shader (pass " + passIndex + ", LightMode " + SceneViewLightMode + ").");
			return true;
		}

		/// <summary>Reads one stage of the shader as a module the backend can build a pipeline from.</summary>
		private static ShaderModule? CreateStageModule(Shader sourceShader, int passIndex, ShaderStage stage)
		{
			int byteCount = sourceShader.GetPassStageSpirvSize(0, passIndex, stage);
			if (byteCount <= 0)
			{
				return null;
			}

			byte[] spirvCode = new byte[byteCount];
			if (!sourceShader.CopyPassStageSpirv(0, passIndex, stage, spirvCode))
			{
				return null;
			}

			ShaderModule module = new ShaderModule(stage, sourceShader.GetPassEntryPointName(0, passIndex, stage), spirvCode);
			return module.IsValid ? module : null;
		}

		private void ReportPipelineFailureOnce(string reason)
		{
			if (hasReportedPipelineFailure)
			{
				return;
			}

			hasReportedPipelineFailure = true;
			Debug.LogError("Editor viewport renderer: " + reason + "; the Scene and Game views keep their placeholders.");
		}

		/// <summary>Begins a frame: the per-frame counters are the frame's, not the run's.</summary>
		public void BeginFrame()
		{
			DrawnDrawCount = 0;
			RenderedViewCount = 0;
		}

		/// <summary>Releases the shader, the pipeline, the targets and every mesh's buffers.</summary>
		public void Dispose()
		{
			sceneViewPipeline?.Dispose();
			sceneViewPipeline = null;
			sceneViewShader = null;

			sceneViewTarget?.Dispose();
			sceneViewTarget = null;
			gameViewTarget?.Dispose();
			gameViewTarget = null;
			sceneTargetWidth = 0;
			sceneTargetHeight = 0;
			gameTargetWidth = 0;
			gameTargetHeight = 0;

			foreach (MeshBuffers buffers in buffersByMesh.Values)
			{
				buffers.Vertices?.Dispose();
				buffers.Indices?.Dispose();
			}
			buffersByMesh.Clear();

			hasReportedPipelineFailure = false;
		}

		/// <summary>
		/// One vertex as the engine's scene-view shader reads it: position then
		/// normal, both float3, which is the layout the pipeline declares.
		/// </summary>
		[StructLayout(LayoutKind.Sequential, Pack = 4)]
		private struct SceneViewVertex
		{
			public Vector3 Position;
			public Vector3 Normal;
		}
	}
}
