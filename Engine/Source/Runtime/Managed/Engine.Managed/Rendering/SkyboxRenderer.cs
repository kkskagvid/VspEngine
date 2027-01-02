using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.IO;
using VspEngine.Assets;

namespace VspEngine.Rendering
{
	/// <summary>
	/// The per-draw constant block the engine's sky shader declares: the three
	/// gradient colours, the sun and the falloffs that shape them.
	///
	/// The layout must stay identical to the VspSky block in
	/// Assembly/Library/ShaderLibrary/Runtime/SkyboxCommon.hlsl - the reflection HLSLCC produced
	/// for that block is what the engine checks the block it fills against.
	///
	/// A sky needs no per-draw state of its own (it is one fullscreen triangle), so
	/// this block IS the sky: everything the shader shades comes from here, and
	/// everything here comes from the sky's material.
	/// </summary>
	[StructLayout(LayoutKind.Sequential, Pack = 4)]
	internal struct SkyDrawConstants
	{
		public Vector4 ZenithColor;    // offset 0   (rgb = the colour overhead)
		public Vector4 HorizonColor;   // offset 16  (rgb = the colour at eye level)
		public Vector4 GroundColor;    // offset 32  (rgb = the colour below the horizon)
		public Vector4 SunDirection;   // offset 48  (xyz = the direction towards the sun, w = intensity)
		public Vector4 SunColor;       // offset 64  (rgb = the sun's colour, a = cosine of its angular radius)
		public Vector4 SkyShape;       // offset 80  (x = zenith falloff, y = below-horizon falloff, z = glow falloff)
	}

	/// <summary>
	/// Draws a full-screen triangle using the sky material selected by the pipeline or game.
	/// </summary>
	internal static class SkyboxRenderer
	{
		/// <summary>
		/// The properties the engine reads off a sky material, in the order the
		/// shader's own Properties block declares them. They are the contract a
		/// replacement sky shader has to keep.
		/// </summary>
		public static class PropertyNames
		{
			public const string ZenithColor = "_ZenithColor";
			public const string HorizonColor = "_HorizonColor";
			public const string GroundColor = "_GroundColor";
			public const string SunColor = "_SunColor";
			public const string SunDirection = "_SunDirection";
			public const string SunIntensity = "_SunIntensity";
			public const string SunAngularSize = "_SunAngularSize";
			public const string ZenithFalloff = "_ZenithFalloff";
			public const string GroundFalloff = "_GroundFalloff";
			public const string SunGlowFalloff = "_SunGlowFalloff";
		}

		/// <summary>Vertices the sky is drawn with: the corners of the triangle SV_VertexID generates.</summary>
		private const uint SkyboxVertexCount = 3;

		/// <summary>Degrees of arc one radian is worth; the angular size is authored in degrees.</summary>
		private const float DegreesToRadians = 0.01745329251994329577f;

		// One pipeline per sky shader: a game that replaces the material with one of
		// its own shaders gets a pipeline for it, and the engine's default keeps its
		// own.
		private static readonly Dictionary<uint, GraphicsPipeline> pipelinesByShader = new Dictionary<uint, GraphicsPipeline>();

		// Set once the engine has reported why the sky cannot be drawn, so a missing
		// shader is one line in the log rather than one per frame.
		private static bool hasReportedFailure;

		internal static Shader Validate(MaterialAsset asset)
		{
			var shader = asset.ResolveShader();
			if (!shader.SupportsSkybox)
				throw new InvalidDataException($"'{asset.ShaderName}' is not a full-screen Background shader.");
			return shader;
		}

		internal static Material Load(string relativePath)
		{
			var asset = MaterialAsset.Load(PipelineFiles.SkyboxPath(relativePath));
			var material = asset.Instantiate(Validate(asset));
			try
			{
				if (GetOrCreatePipeline(material) == null)
					throw new InvalidOperationException($"Cannot build skybox '{relativePath}'.");
				Debug.LogInfo($"SkyboxRenderer: the engine's sky is ready ({relativePath}, shader '{asset.ShaderName}').");
				return material;
			}
			catch
			{
				material.Destroy();
				throw;
			}
		}

		public static void DrawSky(CommandBuffer commandBuffer)
		{
			Material? material = RenderSettings.ResolvedSkybox;
			if (material == null || !material.IsValid)
			{
				return;
			}

			GraphicsPipeline? pipeline = GetOrCreatePipeline(material);
			if (pipeline == null)
			{
				return;
			}

			commandBuffer.BindPipeline(pipeline);

			// The whole sky is the per-draw constant block, and the block is the
			// material.
			SkyDrawConstants drawConstants = BuildDrawConstants(material);
			commandBuffer.SetDrawConstants(in drawConstants);

			commandBuffer.Draw(SkyboxVertexCount);
		}

		/// <summary>
		/// Releases the cached sky pipelines. The engine calls it
		/// while the graphics backend is still alive.
		/// </summary>
		public static void ReleaseResources()
		{
			foreach (GraphicsPipeline pipeline in pipelinesByShader.Values)
			{
				pipeline.Dispose();
			}
			pipelinesByShader.Clear();

			hasReportedFailure = false;
		}

		/// <summary>
		/// The pipeline that draws a material's sky: no vertex input at all (the
		/// triangle comes from SV_VertexID), no culling, and a depth test that always
		/// passes without ever writing depth - which is what lets the sky be painted
		/// first and still leave the depth buffer to the scene.
		/// </summary>
		private static GraphicsPipeline? GetOrCreatePipeline(Material material)
		{
			Shader? shader = material.Shader;
			if (shader == null || !shader.IsValid)
			{
				ReportFailure("a sky material without a shader was set");
				return null;
			}

			if (pipelinesByShader.TryGetValue(shader.NativeHandle, out GraphicsPipeline? cachedPipeline))
			{
				return cachedPipeline.IsValid ? cachedPipeline : null;
			}

			ShaderModule? vertexShader = CreateStageShader(shader, ShaderStage.Vertex);
			ShaderModule? fragmentShader = CreateStageShader(shader, ShaderStage.Fragment);
			if (vertexShader == null || fragmentShader == null)
			{
				vertexShader?.Dispose();
				fragmentShader?.Dispose();
				ReportFailure("the sky shader '" + shader.ShaderName + "' is missing a stage");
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
					.SetVertexStride(0)                          // no vertex buffer: the corners come from SV_VertexID
					.SetTopology(PrimitiveTopology.TriangleList)
					.SetCullMode(CullMode.None)
					.SetDepthTest(true, false, CompareOperation.Always)
					.SetBlendEnabled(false);

				pipeline = builder.Build();
			}

			vertexShader.Dispose();
			fragmentShader.Dispose();

			if (pipeline == null || !pipeline.IsValid)
			{
				ReportFailure("the sky pipeline of shader '" + shader.ShaderName + "' could not be created");
				return null;
			}

			pipelinesByShader[shader.NativeHandle] = pipeline;
			return pipeline;
		}

		/// <summary>
		/// Reads one stage of one variant of a sky shader out of the container the
		/// compiler wrote, and hands it to the backend as a module.
		/// </summary>
		private static ShaderModule? CreateStageShader(Shader shader, ShaderStage stage)
		{
			// The sky has one variant, so variant 0 is the whole shader; the pass is
			// the one the shader declares for this draw.
			const int variantIndex = 0;
			int passIndex = shader.ResolvePassIndex(variantIndex, Shader.DefaultLightMode);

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

		/// <summary>
		/// Builds the frame's sky from a material: every value the shader reads comes
		/// off the material, so replacing the material replaces the sky with no other
		/// change anywhere.
		/// </summary>
		private static SkyDrawConstants BuildDrawConstants(Material material)
		{
			// How large the sun looks is authored in degrees - the unit a person states
			// an angle in - and carried to the shader as the cosine of that angle,
			// because the shader compares it with a dot product.
			float angularSizeDegrees = material.GetFloat(PropertyNames.SunAngularSize, 3.5f);
			float cosAngularRadius = MathF.Cos(angularSizeDegrees * DegreesToRadians);
			if (cosAngularRadius < 0.0f)
			{
				cosAngularRadius = 0.0f;
			}

			Vector4 sunDirection = material.GetVector(PropertyNames.SunDirection, new Vector4(0.0f, 1.0f, 0.0f, 0.0f));
			Vector3 normalizedSunDirection = NativeMath.Normalize(new Vector3(sunDirection.X, sunDirection.Y, sunDirection.Z));

			SkyDrawConstants drawConstants = default;
			drawConstants.ZenithColor = material.GetVector(PropertyNames.ZenithColor, new Vector4(0.16f, 0.34f, 0.66f, 1.0f));
			drawConstants.HorizonColor = material.GetVector(PropertyNames.HorizonColor, new Vector4(0.62f, 0.74f, 0.90f, 1.0f));
			drawConstants.GroundColor = material.GetVector(PropertyNames.GroundColor, new Vector4(0.26f, 0.31f, 0.40f, 1.0f));
			drawConstants.SunColor = material.GetVector(PropertyNames.SunColor, new Vector4(1.0f, 0.95f, 0.84f, 1.0f));
			drawConstants.SunColor.W = cosAngularRadius;
			drawConstants.SunDirection = new Vector4(
				normalizedSunDirection,
				material.GetFloat(PropertyNames.SunIntensity, 1f));
			drawConstants.SkyShape = new Vector4(
				material.GetFloat(PropertyNames.ZenithFalloff, 0.65f),
				material.GetFloat(PropertyNames.GroundFalloff, 0.5f),
				material.GetFloat(PropertyNames.SunGlowFalloff, 32f),
				0.0f);
			return drawConstants;
		}

		private static void ReportFailure(string reason)
		{
			if (hasReportedFailure)
			{
				return;
			}

			hasReportedFailure = true;
			Debug.LogError("SkyboxRenderer: " + reason + "; frames are drawn without a sky.");
		}
	}
}