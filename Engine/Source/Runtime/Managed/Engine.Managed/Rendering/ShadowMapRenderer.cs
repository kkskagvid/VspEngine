using System;
using System.Collections.Generic;

namespace VspEngine.Rendering
{
	/// <summary>
	/// Renders a frame's SHADOW MAP: the depth a light-space pass wrote, which the
	/// frame's lit draws then read.
	///
	/// It owns the part a pipeline should not have to: the render target the map
	/// lives in and the pass brackets around it. What a pipeline owns is what a
	/// shadow map is FOR - the casters - so it calls
	/// <see cref="BeginShadowPass"/>, binds the caster pipeline
	/// (<see cref="GetOrCreateCasterPipeline"/>) and records its draws, and calls
	/// <see cref="EndShadowPass"/>, which is what hands the map to the frame.
	///
	/// The caster pipeline comes from the PASS of the shader whose LightMode is
	/// "ShadowCaster", never from pass 0: a shader that has a shadow caster says so
	/// with its LightMode, and the engine reads that instead of guessing.
	///
	/// The map is a DEPTH attachment read with a texel fetch, so no comparison
	/// sampler is involved; see Assembly/Library/ShaderLibrary/Vsp/Shadow.hlsl.
	/// </summary>
	public sealed class ShadowMapRenderer : IDisposable
	{
		/// <summary>The light mode a shader's shadow-casting Pass declares (render.managed.yaml).</summary>
		public static string ShadowCasterLightMode =>
			EngineConfiguration.GetString(EngineConfiguration.ManagedRenderFileName, "shadows.lightMode");

		// The colours a shadow pass clears to: the MAP is cleared white (far depth)
		// and the frame is handed back to the back buffer cleared to the configured
		// black. Both are configuration (render.managed.yaml, "shadows").
		private static readonly Color ShadowMapClearColor = EngineConfiguration.GetColor(
			EngineConfiguration.ManagedRenderFileName, "shadows.clearColor");
		private static readonly Color BackBufferClearColor = EngineConfiguration.GetColor(
			EngineConfiguration.ManagedRenderFileName, "shadows.backBufferClearColor");

		/// <summary>Edge of the map a renderer uses when the caller does not say (render.managed.yaml).</summary>
		public static int DefaultResolution =>
			EngineConfiguration.GetInt(EngineConfiguration.ManagedRenderFileName, "shadows.defaultResolution");

		// The pipeline the caster pass of every shader uses, keyed by shader handle:
		// two draws of one shader share one pipeline.
		private readonly Dictionary<uint, GraphicsPipeline> casterPipelines = new Dictionary<uint, GraphicsPipeline>();

		private RenderTarget? target;
		private int resolution;
		private bool hasReportedFailure;

		private ShadowMapRenderer(RenderTarget map, int mapResolution)
		{
			target = map;
			resolution = mapResolution;
		}

		/// <summary>
		/// Creates a renderer with a shadow map of the given edge, in pixels.
		/// Returns null when the map could not be created - the reason is in the log.
		/// </summary>
		/// <param name="mapResolution">
		/// Edge of the map in pixels; 0 (the default) means the configured default
		/// (render.managed.yaml "shadows.defaultResolution"), so a caller that has no
		/// opinion gets the project's number.
		/// </param>
		public static ShadowMapRenderer? Create(int mapResolution = 0)
		{
			if (mapResolution <= 0)
			{
				mapResolution = DefaultResolution;
			}
			if (mapResolution <= 0)
			{
				Debug.LogError("Rendering.ShadowMapRenderer: a shadow map needs a size; "
					+ mapResolution + " was asked for.");
				return null;
			}

			// A shadow map IS its depth attachment, so the target keeps one and
			// publishes it as a texture.
			RenderTarget? map = RenderTarget.Create(mapResolution, mapResolution, true);
			if (map == null)
			{
				Debug.LogError("Rendering.ShadowMapRenderer: the " + mapResolution
					+ "x" + mapResolution + " shadow map could not be created.");
				return null;
			}

			Debug.Log("Rendering.ShadowMapRenderer: a " + mapResolution + "x" + mapResolution
				+ " shadow map is ready (depth bindless slot " + map.DepthBindlessSlot + ").");
			return new ShadowMapRenderer(map, mapResolution);
		}

		/// <summary>The target the map lives in, or null. Its depth is the map.</summary>
		public RenderTarget? ShadowMap => target;

		/// <summary>Edge of the map, in pixels.</summary>
		public int Resolution => resolution;

		/// <summary>True while the map is a live device resource.</summary>
		public bool IsValid => target != null && target.IsValid;

		/// <summary>
		/// Opens the shadow pass: the map is selected as the pass's target and the
		/// pass is cleared. The casters are drawn between this and
		/// <see cref="EndShadowPass"/>.
		/// </summary>
		public bool BeginShadowPass(CommandBuffer commandBuffer)
		{
			if (commandBuffer == null || !IsValid)
			{
				ReportFailure("the shadow map is not valid, so no shadow pass can be opened");
				return false;
			}

			// The depth is cleared to the far plane; the colour attachment the engine
			// always pairs with a depth one is cleared to black and never read.
			Color clearColor = ShadowMapClearColor;
			commandBuffer.SetRenderTarget(target, clearColor);
			commandBuffer.BeginRenderPass(clearColor);
			return true;
		}

		/// <summary>
		/// Closes the shadow pass and HANDS THE MAP TO THE FRAME: every lit draw of
		/// the frame reads it from there, so this is what makes the pass have an
		/// effect at all.
		/// </summary>
		public void EndShadowPass(CommandBuffer commandBuffer)
		{
			if (commandBuffer == null)
			{
				return;
			}

			commandBuffer.EndRenderPass();

			// The frame continues in the window, and it reads the map just written.
			commandBuffer.SetRenderTarget(null, BackBufferClearColor);
			commandBuffer.SetShadowMap(target);
		}

		/// <summary>
		/// The pipeline the pass of a shader whose LightMode is "ShadowCaster" uses,
		/// built on first use and cached. Returns null when the shader has no such
		/// pass - which is a shader that cannot cast a shadow, and the log says so.
		/// </summary>
		public GraphicsPipeline? GetOrCreateCasterPipeline(Shader? shader, uint uVertexStride, int variantIndex = 0)
		{
			if (shader == null || !shader.IsValid)
			{
				ReportFailure("a shadow caster was asked for without a valid shader");
				return null;
			}

			if (casterPipelines.TryGetValue(shader.NativeHandle, out GraphicsPipeline? cached))
			{
				return cached.IsValid ? cached : null;
			}

			int passIndex = shader.FindPassByLightMode(variantIndex, ShadowCasterLightMode);
			if (passIndex < 0)
			{
				ReportFailure("shader '" + shader.ShaderName + "' has no Pass with LightMode = \""
					+ ShadowCasterLightMode + "\", so it cannot cast a shadow");
				return null;
			}

			// A caster draws MESHES, so it is not the full-screen helper's zero-stride
			// pipeline: it is built here, with the vertex layout and the depth state
			// a shadow pass needs.
			GraphicsPipeline? pipeline = BuildCasterPipeline(shader, passIndex, variantIndex, uVertexStride);
			if (pipeline == null)
			{
				return null;
			}

			casterPipelines[shader.NativeHandle] = pipeline;
			return pipeline;
		}

		/// <summary>
		/// Builds a caster pipeline: the pass's two stages, culling OFF (a caster's
		/// back faces still occlude, and a light inside a room must see its walls),
		/// depth test on, depth write on - which is the whole point of the pass.
		///
		/// The vertex layout is the CALLER's stride with the POSITION attribute alone:
		/// a caster transforms a position and nothing else, so declaring the normals
		/// and colours a lit pipeline consumes would be exactly the pipeline/shader
		/// mismatch the validation layer reports.
		/// </summary>
		private GraphicsPipeline? BuildCasterPipeline(
			Shader shader,
			int passIndex,
			int variantIndex,
			uint uVertexStride)
		{
			ShaderModule? vertexShader = CreatePassStageShader(shader, passIndex, variantIndex, ShaderStage.Vertex);
			ShaderModule? fragmentShader = CreatePassStageShader(shader, passIndex, variantIndex, ShaderStage.Fragment);
			if (vertexShader == null || fragmentShader == null)
			{
				vertexShader?.Dispose();
				fragmentShader?.Dispose();
				ReportFailure("the shadow-caster pass of shader '" + shader.ShaderName + "' is missing a stage");
				return null;
			}

			GraphicsPipeline? pipeline;
			using (GraphicsPipelineBuilder builder = new GraphicsPipelineBuilder())
			{
				if (!builder.IsValid)
				{
					vertexShader.Dispose();
					fragmentShader.Dispose();
					return null;
				}

				builder
					.SetShader(ShaderStage.Vertex, vertexShader)
					.SetShader(ShaderStage.Fragment, fragmentShader)
					// The caller's stride, and the position alone: a caster reads a
					// position and writes a depth, and every other attribute would be
					// a vertex input the shader never consumes.
					.SetVertexLayout(uVertexStride,
						new VertexAttribute(0, 3, 0))
					.SetTopology(PrimitiveTopology.TriangleList)
					.SetCullMode(CullMode.None)
					.SetDepthTest(true, true, CompareOperation.LessOrEqual)
					.SetBlendEnabled(false);

				pipeline = builder.Build();
			}

			vertexShader.Dispose();
			fragmentShader.Dispose();
			return (pipeline != null && pipeline.IsValid) ? pipeline : null;
		}

		private static ShaderModule? CreatePassStageShader(
			Shader shader,
			int passIndex,
			int variantIndex,
			ShaderStage stage)
		{
			int byteCount = shader.GetPassStageSpirvSize(variantIndex, passIndex, stage);
			if (byteCount <= 0)
			{
				return null;
			}

			byte[] spirvCode = new byte[byteCount];
			if (!shader.CopyPassStageSpirv(variantIndex, passIndex, stage, spirvCode))
			{
				return null;
			}

			ShaderModule module = new ShaderModule(
				stage, shader.GetPassEntryPointName(variantIndex, passIndex, stage), spirvCode);
			return module.IsValid ? module : null;
		}

		private void ReportFailure(string reason)
		{
			if (hasReportedFailure)
			{
				return;
			}

			hasReportedFailure = true;
			Debug.LogError("Rendering.ShadowMapRenderer: " + reason + ".");
		}

		/// <summary>Releases the map and every caster pipeline.</summary>
		public void Dispose()
		{
			foreach (GraphicsPipeline pipeline in casterPipelines.Values)
			{
				pipeline.Dispose();
			}
			casterPipelines.Clear();

			target?.Dispose();
			target = null;
		}
	}
}