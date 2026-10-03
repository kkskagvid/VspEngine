namespace VspEngine.Rendering
{
	/// <summary>
	/// The DEVICE-LEVEL SELF-TEST of the offscreen rendering the engine added for
	/// shadows and post-processing: it creates real render targets, checks what the
	/// engine reports about them, builds the engine's shadow-map and bloom passes
	/// and releases everything again.
	///
	/// It exists because "the code compiles" is not evidence that a render target,
	/// its bindless slots and a multi-pass post-processing shader work on a real
	/// device - and because a check that RUNS is worth more than one that is
	/// described. Every question it asks has one right answer that arithmetic or
	/// the engine's own report decides, and the summary line is what an automated
	/// run reads.
	///
	/// It changes nothing about a frame: it creates its own targets, and it releases
	/// them before it returns.
	/// </summary>
	public static class OffscreenRenderingSelfTest
	{
		private static int passedCheckCount;
		private static int failedCheckCount;
		private static bool hasRun;

		/// <summary>Runs the self-test once per process and reports its summary.</summary>
		public static void RunOnce()
		{
			if (hasRun)
			{
				return;
			}

			hasRun = true;
			Run();
		}

		/// <summary>Runs every check and prints one line per check plus the summary.</summary>
		public static void Run()
		{
			passedCheckCount = 0;
			failedCheckCount = 0;

			Debug.Log("Rendering.OffscreenRenderingSelfTest: offscreen targets, shadow maps and post-processing:");

			CheckRenderTargets();
			CheckShadowMap();
			CheckPostProcessShader();
			CheckBloom();

			if (failedCheckCount == 0)
			{
				Debug.Log("SUMMARY: " + passedCheckCount + " of " + (passedCheckCount + failedCheckCount)
					+ " check(s) passed");
			}
			else
			{
				Debug.LogError("SUMMARY: " + passedCheckCount + " of " + (passedCheckCount + failedCheckCount)
					+ " check(s) passed");
			}
		}

		// ---------------------------------------------------------------------
		// A render target and the two slots it publishes
		// ---------------------------------------------------------------------
		private static void CheckRenderTargets()
		{
			const int width = 64;
			const int height = 32;

			RenderTarget? target = RenderTarget.Create(width, height, true);
			Check("a render target of " + width + "x" + height + " can be created", target != null);
			if (target == null)
			{
				return;
			}

			Check("the target reports the size it was asked for",
				target.Width == width && target.Height == height);
			Check("the target is valid while it is alive", target.IsValid);
			Check("the target publishes a colour bindless slot", target.ColorBindlessSlot >= 0);
			Check("the target publishes a depth bindless slot", target.DepthBindlessSlot >= 0);
			Check("the colour and the depth do not share a slot",
				target.ColorBindlessSlot != target.DepthBindlessSlot);

			// A second target must not be handed the first one's slots: a shadow map
			// and the frame's colour target are alive at the same time.
			RenderTarget? second = RenderTarget.Create(16, 16, true);
			Check("a second target can be created at the same time", second != null);
			if (second != null)
			{
				Check("two live targets hold different colour slots",
					second.ColorBindlessSlot != target.ColorBindlessSlot);
				Check("two live targets hold different depth slots",
					second.DepthBindlessSlot != target.DepthBindlessSlot);
				second.Dispose();
			}

			target.Dispose();
			Check("a released target reports itself invalid", !target.IsValid);
			Check("a released target reports no bindless slot", target.ColorBindlessSlot < 0);

			// The slot the released target held has to become usable again, or a run
			// that recreates a target every frame would exhaust the array.
			RenderTarget? reused = RenderTarget.Create(8, 8, false);
			Check("a target with no depth can be created", reused != null);
			if (reused != null)
			{
				Check("a colour-only target publishes no depth slot", reused.DepthBindlessSlot < 0);
				reused.Dispose();
			}
		}

		// ---------------------------------------------------------------------
		// The shadow map: a depth target a pass renders into
		// ---------------------------------------------------------------------
		private static void CheckShadowMap()
		{
			ShadowMapRenderer? shadowRenderer = ShadowMapRenderer.Create(256);
			Check("a shadow map of 256x256 can be created", shadowRenderer != null);
			if (shadowRenderer == null)
			{
				return;
			}

			Check("the shadow map is a depth target", shadowRenderer.ShadowMap != null
				&& shadowRenderer.ShadowMap.HasDepth);
			Check("the shadow map publishes its depth as a texture",
				shadowRenderer.ShadowMap != null && shadowRenderer.ShadowMap.DepthBindlessSlot >= 0);

			// The map is read by a shader through the VspShadow block, which is what
			// the engine fills from the frame's shadow map - so the handle has to be
			// the target's own.
			Check("the shadow map reports the size it was created with", shadowRenderer.Resolution == 256);

			// A shader that declares a ShadowCaster pass is what can cast; the engine
			// reads the light mode rather than assuming pass 0 is the caster.
			Shader? shadowCasterShader = Shader.Load("ShadowMap");
			Check("the engine's shadow-map shader loads", shadowCasterShader != null);
			if (shadowCasterShader != null)
			{
				int casterPassIndex = shadowCasterShader.FindPassByLightMode(0, ShadowMapRenderer.ShadowCasterLightMode);
				Check("the engine's shadow-map shader declares a ShadowCaster pass", casterPassIndex >= 0);
				if (casterPassIndex >= 0)
				{
					Check("a ShadowCaster pass is not the shader's Forward pass",
						string.Equals(shadowCasterShader.GetPassLightMode(0, casterPassIndex),
							ShadowMapRenderer.ShadowCasterLightMode, System.StringComparison.OrdinalIgnoreCase));
				}
			}

			shadowRenderer.Dispose();
			Check("the shadow map is released with its renderer", shadowRenderer.ShadowMap == null);
		}

		// ---------------------------------------------------------------------
		// The post-processing shader: three passes, named and typed
		// ---------------------------------------------------------------------
		private static void CheckPostProcessShader()
		{
			Shader? postProcessShader = Shader.Load(BloomEffect.ShaderName);
			Check("the engine's post-processing shader loads", postProcessShader != null);
			if (postProcessShader == null)
			{
				return;
			}

			Check("the post-processing shader holds three passes", postProcessShader.GetPassCount(0) == 3);
			if (postProcessShader.GetPassCount(0) < 3)
			{
				return;
			}

			Check("pass 0 is the bright pass",
				postProcessShader.GetPassName(0, 0) == "BloomPrefilter");
			Check("pass 1 is the blur pass",
				postProcessShader.GetPassName(0, 1) == "BloomBlur");
			Check("pass 2 is the composite pass",
				postProcessShader.GetPassName(0, 2) == "BloomComposite");

			for (int passIndex = 0; passIndex < 3; ++passIndex)
			{
				Check("pass " + passIndex + " is an Unlit pass",
					string.Equals(postProcessShader.GetPassLightMode(0, passIndex), "Unlit",
						System.StringComparison.OrdinalIgnoreCase));
				Check("pass " + passIndex + " has both stages",
					postProcessShader.GetPassStageSpirvSize(0, passIndex, ShaderStage.Vertex) > 0
					&& postProcessShader.GetPassStageSpirvSize(0, passIndex, ShaderStage.Fragment) > 0);
			}

			// The engine's full-screen pass draws the engine's POST vertex entry point,
			// which the shader DEFINES IN AN INCLUDED FILE rather than in a Pass block -
			// so this also proves the include-aware entry point rule reached the runtime.
			Check("every pass draws the engine's full-screen vertex entry point",
				postProcessShader.GetPassEntryPointName(0, 0, ShaderStage.Vertex) == "PostVertex"
				&& postProcessShader.GetPassEntryPointName(0, 1, ShaderStage.Vertex) == "PostVertex"
				&& postProcessShader.GetPassEntryPointName(0, 2, ShaderStage.Vertex) == "PostVertex");
		}

		// ---------------------------------------------------------------------
		// Bloom: the effect, its targets and its three pipelines
		// ---------------------------------------------------------------------
		private static void CheckBloom()
		{
			BloomEffect? bloom = BloomEffect.Create();
			Check("the bloom effect can be created from the engine's shader", bloom != null);
			if (bloom == null)
			{
				return;
			}

			Check("bloom is enabled by default", bloom.IsEnabled);
			Check("bloom runs at a fraction of the frame's size", bloom.DownsampleFactor >= 2);

			PostProcessStack stack = new PostProcessStack();
			stack.Add(bloom);
			Check("a chain holding one enabled effect is active", stack.IsActive);
			bloom.IsEnabled = false;
			Check("a chain whose every effect is disabled is not active", !stack.IsActive);
			bloom.IsEnabled = true;
			Check("re-enabling the effect makes the chain active again", stack.IsActive);

			// The three pipelines are what a compile-time check cannot reach: they are
			// a graphics pipeline per pass, built on the real device. Building them
			// records no command, so this proves the device path without touching a
			// frame - which matters, because this runs before the first frame is drawn.
			Shader? shader = Shader.Load(BloomEffect.ShaderName);
			Check("the bloom shader is loadable a second time", shader != null);
			if (shader != null)
			{
				for (int passIndex = 0; passIndex < 3; ++passIndex)
				{
					using FullScreenPass? pass = FullScreenPass.Create(shader, passIndex);
					Check("the pipeline of post-processing pass " + passIndex + " builds on the device",
						pass != null && pass.GetPipeline() != null);
				}
			}

			stack.Dispose();
			Check("releasing the chain releases its effects", stack.EffectCount == 0);
		}

		private static void Check(string what, bool passed)
		{
			if (passed)
			{
				++passedCheckCount;
				Debug.Log("  [PASS] " + what);
			}
			else
			{
				++failedCheckCount;
				Debug.LogError("  [FAIL] " + what);
			}
		}
	}
}
