using System;
using System.Runtime.InteropServices;

namespace VspEngine.Rendering
{
	/// <summary>
	/// ONE FULL-SCREEN DRAW of a shader PASS: the pipeline of a pass that takes no
	/// vertex input at all (its triangle comes from SV_VertexID) and the three
	/// commands a pass is made of.
	///
	/// It exists so a post-processing effect does not have to know how a pipeline
	/// is assembled: an effect names the shader and the PASS it wants, and this
	/// hands it a pipeline whose vertex stride is zero and whose state is the flat
	/// 2D default - no culling, no depth test, no blending, because a full-screen
	/// pass replaces the image rather than covering it.
	/// </summary>
	public sealed class FullScreenPass : IDisposable
	{
		/// <summary>Vertices a full-screen triangle is made of.</summary>
		public const uint VertexCount = 3;

		private readonly Shader shader;
		private readonly int variantIndex;
		private readonly int passIndex;
		private readonly int viewCount;
		private GraphicsPipeline? pipeline;
		private bool hasReportedFailure;

		private FullScreenPass(Shader shader, int variantIndex, int passIndex, int viewCount)
		{
			this.shader = shader;
			this.variantIndex = variantIndex;
			this.passIndex = passIndex;
			this.viewCount = viewCount;
		}

		/// <summary>The pass's name, as the shader file writes it.</summary>
		public string PassName => shader != null ? shader.GetPassName(variantIndex, passIndex) : string.Empty;

		/// <summary>
		/// Builds a full-screen pass of one Pass block of a shader. Returns null
		/// when the pass has no modules of both stages - the reason is in the log.
		///
		/// viewCount is how many VIEWS the pass this full-screen draw runs inside
		/// has: 1 for an ordinary pass, and the target's own view count for a
		/// MULTIVIEW one, whose pipeline must be built against the multiview render
		/// pass of that count.
		/// </summary>
		public static FullScreenPass? Create(Shader? shader, int passIndex, int variantIndex = 0, int viewCount = 1)
		{
			if (shader == null || !shader.IsValid)
			{
				Debug.LogError("Rendering.FullScreenPass: the shader is not valid.");
				return null;
			}
			if (passIndex < 0 || passIndex >= shader.GetPassCount(variantIndex))
			{
				Debug.LogError("Rendering.FullScreenPass: shader '" + shader.ShaderName
					+ "' has no pass " + passIndex + " in variant " + variantIndex + ".");
				return null;
			}

			if (viewCount < 1 || viewCount > RenderTarget.MaxViewCount)
			{
				Debug.LogError("Rendering.FullScreenPass: a pass has 1 to " + RenderTarget.MaxViewCount
					+ " view(s); " + viewCount + " was asked for.");
				return null;
			}

			return new FullScreenPass(shader, variantIndex, passIndex, viewCount);
		}

		/// <summary>Builds the pass's pipeline on first use and caches it.</summary>
		public GraphicsPipeline? GetPipeline()
		{
			if (pipeline != null)
			{
				return pipeline.IsValid ? pipeline : null;
			}

			ShaderModule? vertexShader = CreateStageShader(Rendering.ShaderStage.Vertex);
			ShaderModule? fragmentShader = CreateStageShader(Rendering.ShaderStage.Fragment);
			if (vertexShader == null || fragmentShader == null)
			{
				vertexShader?.Dispose();
				fragmentShader?.Dispose();
				ReportFailure("pass '" + PassName + "' of shader '" + shader.ShaderName + "' is missing a stage");
				return null;
			}

			GraphicsPipeline? built;
			using (GraphicsPipelineBuilder builder = new GraphicsPipelineBuilder())
			{
				if (!builder.IsValid)
				{
					vertexShader.Dispose();
					fragmentShader.Dispose();
					ReportFailure("the pipeline builder is unavailable");
					return null;
				}

				builder
					.SetShader(Rendering.ShaderStage.Vertex, vertexShader)
					.SetShader(Rendering.ShaderStage.Fragment, fragmentShader)
					.SetVertexStride(0)                        // the corners come from SV_VertexID
					.SetTopology(PrimitiveTopology.TriangleList)
					.SetCullMode(CullMode.None)
					.SetDepthTest(false, false, CompareOperation.Always)
					.SetBlendEnabled(false)
					.SetViewCount(viewCount);

				built = builder.Build();
			}

			vertexShader.Dispose();
			fragmentShader.Dispose();

			if (built == null || !built.IsValid)
			{
				ReportFailure("the pipeline of pass '" + PassName + "' could not be created");
				return null;
			}

			pipeline = built;
			return pipeline;
		}

		/// <summary>
		/// Records the pass: bind its pipeline, set the per-draw block it reads and
		/// draw the full-screen triangle.
		/// </summary>
		public void Draw<TValue>(CommandBuffer commandBuffer, in TValue constants) where TValue : struct
		{
			if (commandBuffer == null)
			{
				Debug.LogError("Rendering.FullScreenPass: the command buffer is null.");
				return;
			}

			GraphicsPipeline? passPipeline = GetPipeline();
			if (passPipeline == null)
			{
				return;
			}

			commandBuffer.BindPipeline(passPipeline);
			commandBuffer.SetDrawConstants(in constants);
			commandBuffer.Draw(VertexCount);
		}

		/// <summary>Reads one stage of one pass of the shader out of its container.</summary>
		private ShaderModule? CreateStageShader(Rendering.ShaderStage stage)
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
			Debug.LogError("Rendering.FullScreenPass: " + reason + ".");
		}

		public void Dispose()
		{
			pipeline?.Dispose();
			pipeline = null;
		}
	}
}
