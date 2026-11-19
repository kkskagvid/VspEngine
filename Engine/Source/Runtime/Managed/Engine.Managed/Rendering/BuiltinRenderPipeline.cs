using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace VspEngine.Rendering
{
	/// <summary>
	/// THE ENGINE'S BUILT-IN PIPELINE: what a run is rendered with when the project
	/// installed no pipeline of its own.
	///
	/// WHY IT EXISTS. The engine ships no GAME pipeline - the flow of a frame is a
	/// game's to write - but a run still has to show something, and the one pipeline
	/// that must always exist is the FALLBACK: a project that has not written one
	/// yet, an editor whose project brings none. It draws the frame's own draw list
	/// through the engine's <c>Vsp/SceneView</c> shader, from the scene's MAIN camera,
	/// which is the same camera a game would render from.
	///
	/// IT RECORDS PASSES INSIDE the frame the engine opened: the engine has already
	/// cleared it, painted its sky and handed it the camera, so this pipeline draws
	/// the scene's meshes and nothing else. It never opens a render pass of its own.
	///
	/// THE LIGHT IS THE FRAME'S. The Forward pass of the shader reads the frame's
	/// lighting block, which the engine resolves from the scene's main
	/// <see cref="VspEngine.DirectionalLight"/> - so a scene with a light is lit by
	/// it, and a scene with none is lit by nothing, exactly as a game's own pipeline
	/// would find it.
	///
	/// Nothing here throws: a failure is logged once and the frame is left to the
	/// engine (the clear, the sky and the interface still happen).
	/// </summary>
	public sealed class BuiltinRenderPipeline : RenderPipeline
	{
		// THE SHADER/PASS NAMES ARE CONFIGURATION (Resource/render.managed.yaml): the
		// container the fallback pipeline loads and the LightMode passes a lit and an
		// unlit draw are recorded with. A project that ships its own pipeline names
		// its own shaders in its own project parameters instead.
		private static readonly string ShaderName = EngineConfiguration.GetString(
			EngineConfiguration.ManagedRenderFileName, "builtinPipeline.sceneShader");

		/// <summary>The pass a LIT draw is recorded with; the Unlit pass is a fallback.</summary>
		private static readonly string ForwardLightMode = EngineConfiguration.GetString(
			EngineConfiguration.ManagedRenderFileName, "builtinPipeline.forwardLightMode");

		/// <summary>The pass the engine's editor views use, and the fallback here.</summary>
		private static readonly string UnlitLightMode = EngineConfiguration.GetString(
			EngineConfiguration.ManagedRenderFileName, "builtinPipeline.unlitLightMode");

		// The vertex layout the engine's SceneView shader declares: POSITION at
		// location 0 and NORMAL at location 1, both float3, interleaved. This is a
		// CONTRACT with the compiled shader (a byte layout), not a business value.
		private const int VertexStride = 24;

		/// <summary>The colour a mesh is drawn in when nothing says what it is made of (render.managed.yaml).</summary>
		private static readonly Vector4 DefaultMeshColor = EngineConfiguration.GetVector4(
			EngineConfiguration.ManagedRenderFileName, "builtinPipeline.defaultMeshColor");

		/// <summary>One mesh's geometry on the device, and the shape it was built from.</summary>
		[StructLayout(LayoutKind.Sequential, Pack = 4)]
		private struct SceneViewVertex
		{
			public Vector3 Position;
			public Vector3 Normal;
		}

		/// <summary>The per-draw block of the engine's scene shader: where the draw is and its colour.</summary>
		[StructLayout(LayoutKind.Sequential, Pack = 4)]
		private struct SceneViewDrawConstants
		{
			public Matrix4x4 WorldMatrix;   // offset 0
			public Vector4 DiffuseColor;    // offset 64
		}

		private sealed class MeshBuffers
		{
			public VertexBuffer? Vertices;
			public IndexBuffer? Indices;
			public int VertexCount;
			public int TriangleCount;
		}

		private readonly Dictionary<uint, MeshBuffers> buffersByMesh = new Dictionary<uint, MeshBuffers>();
		private Shader? sceneViewShader;
		private GraphicsPipeline? sceneViewPipeline;
		private string activeLightMode = string.Empty;
		private bool hasReportedPipelineFailure;
		private bool hasReportedNoCamera;

		/// <summary>True once the pipeline exists and a scene can be drawn with it.</summary>
		public bool IsReady => sceneViewPipeline != null && sceneViewPipeline.IsValid;

		/// <summary>
		/// The camera the frame is looked at with: the SCENE's MAIN camera, and null
		/// while none was selected - which is a frame nobody looks at rather than a
		/// camera this pipeline invents. A scene with no main camera renders nothing.
		/// </summary>
		public override Camera? Camera => VspEngine.Camera.GetMainCamera();

		/// <summary>Draws the frame's own draw list: the scene's meshes, from the scene's camera.</summary>
		public override void Render(ScriptableRenderContext context)
		{
			if (context == null)
			{
				return;
			}

			Camera? frameCamera = VspEngine.Camera.GetMainCamera();
			if (frameCamera == null || !frameCamera.IsValid)
			{
				// THE SCENE HAS NO CAMERA TO LOOK THROUGH. Saying so once is what keeps
				// "the window is black" from being a mystery; rendering nothing is the
				// documented behaviour, not a failure.
				if (!hasReportedNoCamera)
				{
					hasReportedNoCamera = true;
					Debug.Log("BuiltinRenderPipeline: the scene has no MAIN camera selected, so the frame is "
						+ "rendered without one (nothing is drawn). Select a camera as the main camera to render "
						+ "the scene through it.");
				}
				return;
			}

			hasReportedNoCamera = false;
			if (!EnsurePipeline())
			{
				return;
			}

			CommandBuffer commandBuffer = context.CommandBuffer;
			commandBuffer.SetViewport(0.0f, 0.0f, context.BackbufferWidth, context.BackbufferHeight);
			commandBuffer.SetScissor(0, 0, (uint)context.BackbufferWidth, (uint)context.BackbufferHeight);
			commandBuffer.BindPipeline(sceneViewPipeline!);

			IReadOnlyList<RenderDrawItem> drawItems = context.DrawItems;
			for (int drawIndex = 0; drawIndex < drawItems.Count; ++drawIndex)
			{
				DrawDrawItem(commandBuffer, drawItems[drawIndex]);
			}
		}

		/// <summary>Releases the shader handle, the pipeline and every mesh buffer.</summary>
		public override void Dispose()
		{
			foreach (MeshBuffers buffers in buffersByMesh.Values)
			{
				buffers.Vertices?.Dispose();
				buffers.Indices?.Dispose();
			}
			buffersByMesh.Clear();

			sceneViewPipeline?.Dispose();
			sceneViewPipeline = null;
			// A Shader is a handle into the engine's shader library, which owns the
			// loaded container: the pipeline drops the reference and nothing more.
			sceneViewShader = null;
			activeLightMode = string.Empty;
			hasReportedPipelineFailure = false;
			hasReportedNoCamera = false;
		}

		/// <summary>Records one drawable: its mesh, at its world matrix, in the shader's colour.</summary>
		private bool DrawDrawItem(CommandBuffer commandBuffer, RenderDrawItem drawItem)
		{
			Mesh? mesh = MeshRenderer.ResolveMesh(drawItem.ComponentHandle);
			if (mesh == null || !mesh.IsValid)
			{
				// A renderable without a mesh is part of the draw list and simply has
				// nothing to draw, which the engine documents as a normal state.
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
		/// afterwards. A mesh whose shape changed is rebuilt, so an edited scene does
		/// not draw the geometry it had before.
		/// </summary>
		private MeshBuffers GetOrCreateMeshBuffers(Mesh mesh)
		{
			uint meshHandle = mesh.NativeHandle;
			int vertexCount = mesh.VertexCount;
			int triangleCount = mesh.TriangleCount;

			if (buffersByMesh.TryGetValue(meshHandle, out MeshBuffers? cached))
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
				return new MeshBuffers();
			}

			Vector3[] positions = mesh.Vertices;
			Vector3[] normals = mesh.Normals;
			uint[] triangles = mesh.Triangles;
			if (positions.Length != vertexCount || triangles.Length != triangleCount * 3)
			{
				Debug.LogError("BuiltinRenderPipeline: mesh " + meshHandle + " reports " + vertexCount
					+ " vertex(es) and " + triangleCount + " triangle(s) but handed over " + positions.Length
					+ " and " + (triangles.Length / 3) + "; the draw is skipped rather than read past its data.");
				return new MeshBuffers();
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
				Debug.LogError("BuiltinRenderPipeline: the buffers of mesh " + meshHandle
					+ " could not be created; the mesh is not drawn.");
				return new MeshBuffers();
			}

			if (!vertexBuffer.Update<SceneViewVertex>(vertices) || !indexBuffer.Update(triangles))
			{
				vertexBuffer.Dispose();
				indexBuffer.Dispose();
				Debug.LogError("BuiltinRenderPipeline: the buffers of mesh " + meshHandle
					+ " could not be filled; the mesh is not drawn.");
				return new MeshBuffers();
			}

			MeshBuffers created = new MeshBuffers();
			created.Vertices = vertexBuffer;
			created.Indices = indexBuffer;
			created.VertexCount = vertexCount;
			created.TriangleCount = triangleCount;
			buffersByMesh[meshHandle] = created;
			return created;
		}

		/// <summary>
		/// Loads the engine's scene shader and builds the pipeline it is drawn with,
		/// once. The LIT pass is the one that is wanted - a scene the built-in pipeline
		/// draws is lit by the scene's own directional light - and the Unlit pass is
		/// the fallback for a container that was built before the lit one existed.
		/// </summary>
		private bool EnsurePipeline()
		{
			if (IsReady)
			{
				return true;
			}

			if (sceneViewShader == null)
			{
				sceneViewShader = Shader.Load(ShaderName);
				if (sceneViewShader == null)
				{
					ReportPipelineFailureOnce("the engine's '" + ShaderName + "' shader could not be loaded");
					return false;
				}
			}

			int variantIndex = 0;
			int passIndex = sceneViewShader.FindPassByLightMode(variantIndex, ForwardLightMode);
			string lightMode = ForwardLightMode;
			if (passIndex < 0)
			{
				passIndex = sceneViewShader.FindPassByLightMode(variantIndex, UnlitLightMode);
				lightMode = UnlitLightMode;
				if (passIndex >= 0)
				{
					Debug.Log("BuiltinRenderPipeline: the engine's '" + ShaderName + "' shader has no pass with "
						+ "LightMode = \"" + ForwardLightMode + "\", so the scene is drawn with its '"
						+ UnlitLightMode + "' pass and is not lit by the scene's directional light.");
				}
			}

			if (passIndex < 0)
			{
				ReportPipelineFailureOnce("the engine's '" + ShaderName + "' shader has neither a \""
					+ ForwardLightMode + "\" nor an \"" + UnlitLightMode + "\" pass");
				return false;
			}

			ShaderModule? vertexStage = CreateStageModule(sceneViewShader, variantIndex, passIndex, ShaderStage.Vertex);
			ShaderModule? fragmentStage = CreateStageModule(sceneViewShader, variantIndex, passIndex, ShaderStage.Fragment);
			if (vertexStage == null || fragmentStage == null)
			{
				vertexStage?.Dispose();
				fragmentStage?.Dispose();
				ReportPipelineFailureOnce("a stage module of the engine's '" + ShaderName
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
						.SetCullMode(CullMode.Back)
						.SetDepthTest(true, true, CompareOperation.LessOrEqual)
						.SetBlendEnabled(false);

					pipeline = builder.Build();
				}
			}

			vertexStage.Dispose();
			fragmentStage.Dispose();

			if (pipeline == null || !pipeline.IsValid)
			{
				ReportPipelineFailureOnce("the pipeline of the engine's '" + ShaderName + "' shader could not be created");
				return false;
			}

			sceneViewPipeline = pipeline;
			activeLightMode = lightMode;
			Debug.Log("BuiltinRenderPipeline: the engine's built-in pipeline draws the scene's meshes with shader '"
				+ ShaderName + "' (pass " + passIndex + ", LightMode " + activeLightMode + ") from the scene's main camera.");
			return true;
		}

		/// <summary>One stage of one pass as a module the backend takes.</summary>
		private static ShaderModule? CreateStageModule(Shader sourceShader, int variantIndex, int passIndex, ShaderStage stage)
		{
			int byteCount = sourceShader.GetPassStageSpirvSize(variantIndex, passIndex, stage);
			if (byteCount <= 0)
			{
				Debug.LogError("BuiltinRenderPipeline: shader '" + sourceShader.ShaderName + "' variant " + variantIndex
					+ " pass " + passIndex + " has no " + stage + " module.");
				return null;
			}

			byte[] spirvCode = new byte[byteCount];
			if (!sourceShader.CopyPassStageSpirv(variantIndex, passIndex, stage, spirvCode))
			{
				Debug.LogError("BuiltinRenderPipeline: the " + stage + " module of shader '" + sourceShader.ShaderName
					+ "' variant " + variantIndex + " pass " + passIndex + " could not be read.");
				return null;
			}

			ShaderModule compiledStage = new ShaderModule(
				stage, sourceShader.GetPassEntryPointName(variantIndex, passIndex, stage), spirvCode);
			if (!compiledStage.IsValid)
			{
				Debug.LogError("BuiltinRenderPipeline: the backend rejected the " + stage + " module of shader '"
					+ sourceShader.ShaderName + "' variant " + variantIndex + " pass " + passIndex + ".");
				return null;
			}
			return compiledStage;
		}

		/// <summary>Says why the built-in pipeline cannot draw, ONCE, rather than every frame.</summary>
		private void ReportPipelineFailureOnce(string reason)
		{
			if (hasReportedPipelineFailure)
			{
				return;
			}

			hasReportedPipelineFailure = true;
			Debug.LogError("BuiltinRenderPipeline: " + reason + "; the frame is drawn without the scene.");
		}
	}
}