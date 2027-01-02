using System.Numerics;
using System.Runtime.InteropServices;

namespace VspEngine.Rendering
{
	/// <summary>
	/// BLOOM: the light that spills out of the bright parts of a frame.
	///
	/// It is the engine's worked example of a post-processing effect, and it is
	/// built the way any effect is: the engine renders the pipeline's passes into
	/// an offscreen target when a pipeline has a chain, and this effect reads that
	/// target through its BINDLESS SLOT, keeps its own half-resolution targets for
	/// the bright pass and the blur, and finally draws the sum of the scene and
	/// the bloom into the back buffer's pass.
	///
	/// Its three steps are three PASSES of the engine's post-processing shader
	/// (Assembly/Library/ShaderLibrary/Runtime/PostProcess.vsf):
	///
	///   1. PREFILTER  keeps only what is brighter than the threshold, with a
	///                 soft knee so the edge of the glow does not band;
	///   2. BLUR       a separable gaussian, run twice - horizontally and then
	///                 vertically - which is why a 9-tap kernel looks like a much
	///                 wider one;
	///   3. COMPOSITE  adds the blurred glow to the scene.
	///
	/// The three intermediate targets are HALF the frame's size: a glow has no
	/// detail to lose, and quartering the pixels is what makes a wide blur cheap.
	/// They follow the frame: when the window is resized the engine rebuilds the
	/// targets it knows about (see <see cref="RenderTarget"/>), and this effect
	/// notices the frame's size change and rebuilds its own.
	/// </summary>
	public sealed class BloomEffect : PostProcessEffect
	{
		/// <summary>
		/// Name of the engine shader every bloom pass comes from: the name of the
		/// compiled container, which is the FILE name HLSLCC wrote ("PostProcess"),
		/// not the shader's own "Vsp/PostProcess" title - a shader is asked for by
		/// what the compiler called its file, exactly like the engine's sky.
		/// </summary>
		/// <summary>Container the bloom passes are read from (render.managed.yaml).</summary>
		public static string ShaderName =>
			EngineConfiguration.GetString(EngineConfiguration.ManagedRenderFileName, "postProcess.shader");

		/// <summary>The three Pass blocks of that shader, in the order they run.</summary>
		private const int PrefilterPassIndex = 0;
		private const int BlurPassIndex = 1;
		private const int CompositePassIndex = 2;

		// The shared vertex entry point lives in PostProcessCommon.hlsl rather than
		// in the Pass blocks, so the pass is named by its FRAGMENT entry point when
		// a failure has to say which one it was.
		// The pass NAMES are configuration too (render.managed.yaml,
		// "postProcess.prefilterPass/blurPass/compositePass"); the pass INDICES stay
		// code because they are the pass order of the compiled shader container.
		private static readonly string PrefilterPassName = EngineConfiguration.GetString(
			EngineConfiguration.ManagedRenderFileName, "postProcess.prefilterPass");
		private static readonly string BlurPassName = EngineConfiguration.GetString(
			EngineConfiguration.ManagedRenderFileName, "postProcess.blurPass");
		private static readonly string CompositePassName = EngineConfiguration.GetString(
			EngineConfiguration.ManagedRenderFileName, "postProcess.compositePass");

		// The colour the effect's own targets are cleared to (render.managed.yaml,
		// "postProcess.clearColor"), shared by the bright pass and both blurs.
		private static readonly Color ClearColor = EngineConfiguration.GetColor(
			EngineConfiguration.ManagedRenderFileName, "postProcess.clearColor");

		/// <summary>
		/// The per-draw block every bloom pass reads. Its layout is the one
		/// Assembly/Library/ShaderLibrary/Runtime/PostProcessCommon.hlsl declares, member for member:
		/// 48 bytes, so it fits the block the engine binds with room to spare.
		/// </summary>
		[StructLayout(LayoutKind.Sequential)]
		private struct BloomConstants
		{
			/// <summary>x = threshold, y = knee, z = intensity, w = reserved.</summary>
			public Vector4 BloomParameters;

			/// <summary>xy = the texel step to blur along, in UV units; zw = reserved.</summary>
			public Vector4 BlurDirection;

			/// <summary>x = the scene's bindless slot, y = the bloom's, zw = reserved.</summary>
			public uint SourceSlot;
			public uint BloomSlot;
			public uint Reserved0;
			public uint Reserved1;
		}

		private readonly Shader? shader;
		private FullScreenPass? prefilterPass;
		private FullScreenPass? blurPass;
		private FullScreenPass? compositePass;

		private RenderTarget? prefilterTarget;
		private RenderTarget? blurTarget;
		private RenderTarget? resultTarget;

		private int builtWidth;
		private int builtHeight;
		private bool hasReportedFailure;

		// THE LOOK DEFAULTS ARE CONFIGURATION (render.managed.yaml, "postProcess"):
		// a project that sets its own threshold/knee/intensity overrides them.
		/// <summary>How bright a pixel has to be before it glows. 0..1.</summary>
		public float Threshold { get; set; } = EngineConfiguration.GetFloat(
			EngineConfiguration.ManagedRenderFileName, "postProcess.defaultThreshold");

		/// <summary>How softly the threshold is crossed, which is what stops the glow banding.</summary>
		public float Knee { get; set; } = EngineConfiguration.GetFloat(
			EngineConfiguration.ManagedRenderFileName, "postProcess.defaultKnee");

		/// <summary>How much of the glow is added back. 0 turns the effect off without removing it.</summary>
		public float Intensity { get; set; } = EngineConfiguration.GetFloat(
			EngineConfiguration.ManagedRenderFileName, "postProcess.defaultIntensity");

		/// <summary>How much smaller than the frame the glow is computed at.</summary>
		public int DownsampleFactor { get; set; } = EngineConfiguration.GetInt(
			EngineConfiguration.ManagedRenderFileName, "postProcess.defaultDownsampleFactor");

		public override string Name => "Bloom";

		/// <summary>
		/// Creates the effect and loads the shader it is made of. Returns null when
		/// the shader could not be read - the reason is in the log, and a pipeline
		/// that gets null simply has no bloom.
		/// </summary>
		public static BloomEffect? Create()
		{
			Shader? bloomShader = Shader.Load(ShaderName);
			if (bloomShader == null)
			{
				Debug.LogError("Rendering.BloomEffect: the engine's post-processing shader '"
					+ ShaderName + "' could not be loaded.");
				return null;
			}

			BloomEffect effect = new BloomEffect(bloomShader);
			if (!effect.EnsurePasses())
			{
				effect.Dispose();
				return null;
			}

			Debug.Log("Rendering.BloomEffect: bloom is ready (shader '" + ShaderName + "', passes '"
				+ PrefilterPassName + "', '" + BlurPassName + "', '" + CompositePassName + "').");
			return effect;
		}

		private BloomEffect(Shader bloomShader)
		{
			shader = bloomShader;
		}

		/// <summary>Builds the three passes from the shader, once.</summary>
		private bool EnsurePasses()
		{
			if (prefilterPass != null && blurPass != null && compositePass != null)
			{
				return true;
			}

			if (shader == null || !shader.IsValid)
			{
				ReportFailure("the post-processing shader is not valid");
				return false;
			}

			int passCount = shader.GetPassCount(0);
			if (passCount < 3)
			{
				ReportFailure("shader '" + shader.ShaderName + "' has " + passCount
					+ " pass(es); bloom needs the three the engine ships");
				return false;
			}

			prefilterPass = FullScreenPass.Create(shader, PrefilterPassIndex);
			blurPass = FullScreenPass.Create(shader, BlurPassIndex);
			compositePass = FullScreenPass.Create(shader, CompositePassIndex);

			return prefilterPass != null && blurPass != null && compositePass != null;
		}

		/// <summary>
		/// Creates (or re-creates, after a frame size change) the three intermediate
		/// targets. The glow is computed at a fraction of the frame's size, and a
		/// rank of zero is refused rather than dividing by it.
		/// </summary>
		private bool EnsureTargets(int width, int height)
		{
			int factor = DownsampleFactor >= 1 ? DownsampleFactor : 1;
			int targetWidth = width / factor;
			int targetHeight = height / factor;
			if (targetWidth < 1 || targetHeight < 1)
			{
				ReportFailure("the frame is " + width + "x" + height
					+ ", too small for a glow at 1/" + factor);
				return false;
			}

			if (prefilterTarget != null && builtWidth == targetWidth && builtHeight == targetHeight)
			{
				return true;
			}

			ReleaseTargets();

			// No depth: the glow is a colour-only picture and nothing tests against it.
			prefilterTarget = RenderTarget.Create(targetWidth, targetHeight, false);
			blurTarget = RenderTarget.Create(targetWidth, targetHeight, false);
			resultTarget = RenderTarget.Create(targetWidth, targetHeight, false);
			if (prefilterTarget == null || blurTarget == null || resultTarget == null)
			{
				ReportFailure("the glow targets could not be created at " + targetWidth + "x" + targetHeight);
				ReleaseTargets();
				return false;
			}

			builtWidth = targetWidth;
			builtHeight = targetHeight;
			return true;
		}

		/// <summary>
		/// Runs the bright pass and the two blur passes, each on its own target.
		/// This is the half that runs BEFORE the back buffer's pass is opened.
		/// </summary>
		public override void RenderIntermediate(PostProcessContext context)
		{
			if (!EnsurePasses() || !EnsureTargets(context.Width, context.Height))
			{
				return;
			}

			CommandBuffer commandBuffer = context.CommandBuffer;
			Color black = ClearColor;

			// 1. The bright pass: the scene, thresholded, into the glow target.
			BloomConstants prefilterConstants = default;
			prefilterConstants.BloomParameters = new Vector4(Threshold, Knee, Intensity, 0.0f);
			prefilterConstants.SourceSlot = (uint)context.SourceColorBindlessSlot;

			commandBuffer.SetRenderTarget(prefilterTarget, black);
			commandBuffer.BeginRenderPass(black);
			prefilterPass!.Draw(commandBuffer, in prefilterConstants);
			commandBuffer.EndRenderPass();

			// 2. The two blur passes. The horizontal one reads the bright pass and
			// writes the first scratch target; the vertical one reads that and
			// writes the result. Separating them is what makes a 9-tap kernel
			// behave like a 81-tap one.
			float texelWidth = 1.0f / builtWidth;
			float texelHeight = 1.0f / builtHeight;

			BloomConstants blurConstants = default;
			blurConstants.BloomParameters = new Vector4(Threshold, Knee, Intensity, 0.0f);
			blurConstants.SourceSlot = (uint)prefilterTarget!.ColorBindlessSlot;

			blurConstants.BlurDirection = new Vector4(texelWidth, 0.0f, 0.0f, 0.0f);
			commandBuffer.SetRenderTarget(blurTarget, black);
			commandBuffer.BeginRenderPass(black);
			blurPass!.Draw(commandBuffer, in blurConstants);
			commandBuffer.EndRenderPass();

			blurConstants.BlurDirection = new Vector4(0.0f, texelHeight, 0.0f, 0.0f);
			blurConstants.SourceSlot = (uint)blurTarget!.ColorBindlessSlot;
			commandBuffer.SetRenderTarget(resultTarget, black);
			commandBuffer.BeginRenderPass(black);
			blurPass.Draw(commandBuffer, in blurConstants);
			commandBuffer.EndRenderPass();

			// The next pass draws into the frame, so the frame's target is put back:
			// a pass that left a target selected would send the engine's interface
			// into the glow.
			commandBuffer.SetRenderTarget(null, black);
		}

		/// <summary>
		/// Adds the glow to the scene, INSIDE the back buffer's pass - which the
		/// engine has already opened, so this records a draw and nothing else.
		/// </summary>
		public override void Composite(PostProcessContext context)
		{
			if (resultTarget == null || resultTarget.ColorBindlessSlot < 0 || context.SourceColorBindlessSlot < 0)
			{
				return;
			}

			BloomConstants compositeConstants = default;
			compositeConstants.BloomParameters = new Vector4(Threshold, Knee, Intensity, 0.0f);
			compositeConstants.SourceSlot = (uint)context.SourceColorBindlessSlot;
			compositeConstants.BloomSlot = (uint)resultTarget.ColorBindlessSlot;

			compositePass?.Draw(context.CommandBuffer, in compositeConstants);
		}

		private void ReleaseTargets()
		{
			prefilterTarget?.Dispose();
			blurTarget?.Dispose();
			resultTarget?.Dispose();
			prefilterTarget = null;
			blurTarget = null;
			resultTarget = null;
			builtWidth = 0;
			builtHeight = 0;
		}

		private void ReportFailure(string reason)
		{
			if (hasReportedFailure)
			{
				return;
			}

			hasReportedFailure = true;
			Debug.LogError("Rendering.BloomEffect: " + reason + ".");
		}

		/// <summary>Releases the targets, the passes and the shader.</summary>
		public override void Dispose()
		{
			ReleaseTargets();
			prefilterPass?.Dispose();
			blurPass?.Dispose();
			compositePass?.Dispose();
			prefilterPass = null;
			blurPass = null;
			compositePass = null;
		}
	}
}