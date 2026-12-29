using System;
using System.Collections.Generic;
using System.Numerics;

namespace VspEngine.Rendering
{
	/// <summary>
	/// Drives the programmable render pipeline. The native host calls
	/// <see cref="Render"/> once per frame, right after the scripts updated:
	/// the manager gathers the frame's draw list from the native scene, opens a
	/// frame in the wrapped graphics API, hands the context to the active
	/// pipeline and makes sure the frame gets closed.
	///
	/// The built-in renderer loads project assets unless the game installs a custom pipeline.
	/// </summary>
	public static class RenderPipelineManager
	{
		private static readonly List<RenderDrawItem> frameDrawItems = new List<RenderDrawItem>();
		private static readonly ScriptableRenderContext renderContext = new ScriptableRenderContext();

		// Scratch buffers the native transform getters fill; kept here so
		// gathering a frame allocates nothing.
		private static readonly float[] positionXyzScratch = new float[3];
		private static readonly float[] worldMatrixScratch = new float[16];

		private static RenderPipeline? activePipeline;
		private static Func<RenderPipeline>? defaultPipelineFactory;

		// Scratch buffers the native light resolver fills, and what the last frame
		// reported, so the transition between "lit by the scene's sun" and "the scene
		// has no light" is said ONCE instead of once per frame.
		private static readonly float[] frameLightDirectionIntensity = new float[4];
		private static readonly float[] frameLightColorRgb = new float[3];
		private static uint lastFrameLightHandle;
		private static bool hasReportedNoFrameLight;

		// The target a post-processed frame's scene is rendered into, and the size it
		// was built for. The engine owns it because it belongs to the FRAME rather
		// than to an effect: several effects of one chain all read the same picture.
		private static RenderTarget? frameTarget;
		private static int frameTargetWidth;
		private static int frameTargetHeight;
		private static RenderTarget? s_pSceneOutput;
		private static int s_iOutputWidth;
		private static int s_iOutputHeight;
		public const float PreviewFieldOfViewRadians = 50f * MathF.PI / 180f;
		private static (Vector3 Eye, Vector3 Forward, float OrthographicSize)? s_pPreviewView;
		public static bool HasPreviewView => s_pPreviewView.HasValue;

		/// <summary>Sets an independent scene preview camera. Pass null to resume the game camera.</summary>
		public static void SetPreviewView(Vector3? vEye, Vector3 vTarget = default) => SetPreviewView(vEye, vTarget, 0);

		/// <summary>A positive half-height selects orthographic projection.</summary>
		public static void SetPreviewView(Vector3? vEye, Vector3 vTarget, float orthographicSize)
		{
			if (vEye is Vector3 eye) SetPreviewDirection(eye, vTarget - eye, orthographicSize);
			else s_pPreviewView = null;
		}

		/// <summary>Uses the preview rig's world-space forward axis directly, even at large coordinates.</summary>
		public static void SetPreviewDirection(Vector3 eye, Vector3 forward, float orthographicSize)
		{
			s_pPreviewView = forward.LengthSquared() > 0.000001f ? (eye, forward, orthographicSize) : null;
		}

		/// <summary>Latest scene image, including post-processing, for an embedded viewport.</summary>
		public static int SceneOutputBindlessSlot => s_pSceneOutput?.ColorBindlessSlot ?? -1;

		/// <summary>Routes scene rendering to a texture while keeping UI on the window.</summary>
		public static void ConfigureSceneOutput(int iWidth, int iHeight)
		{
			s_iOutputWidth = Math.Max(0, iWidth);
			s_iOutputHeight = Math.Max(0, iHeight);
		}

		private static void EnsureSceneOutput()
		{
			if (s_iOutputWidth <= 0 || s_iOutputHeight <= 0)
			{
				s_pSceneOutput?.Dispose();
				s_pSceneOutput = null;
				return;
			}
			if (s_pSceneOutput?.Width == s_iOutputWidth && s_pSceneOutput.Height == s_iOutputHeight) return;
			s_pSceneOutput?.Dispose();
			s_pSceneOutput = RenderTarget.Create(s_iOutputWidth, s_iOutputHeight, true);
		}

		/// <summary>
		/// The pipeline the next frame runs. The
		/// getter builds the pipeline the game registered as its default, so a
		/// game can keep a fresh pipeline per graphics device.
		/// </summary>
		public static RenderPipeline? ActivePipeline
		{
			get => activePipeline ??= defaultPipelineFactory?.Invoke() ?? new BuiltinRenderPipeline();
			set
			{
				if (!ReferenceEquals(activePipeline, value))
				{
					activePipeline?.Dispose();
					activePipeline = value;
				}
			}
		}

		/// <summary>
		/// A hook the ENGINE calls once per frame, AFTER the active pipeline's own
		/// off-screen prepasses and before the frame's render pass is opened.
		///
		/// WHAT IT IS FOR. A tool that has to draw off-screen passes of its own cannot be
		/// the run's pipeline - a game owns that - and cannot wait for the frame's pass
		/// either, because a pass may only be opened while no other pass is. The editor's
		/// viewports are exactly that case: they render the run's scene into their own
		/// targets, and they have to do it whether the run has a game pipeline or none.
		///
		/// The frame's camera is handed over because a viewport shows the run's own view,
		/// and a hook cannot ask a pipeline that may not exist which camera that is. The
		/// frame is put back on the back buffer after the hook returns, so a hook cannot
		/// capture the frame's own pass.
		/// </summary>
		public static Action<ScriptableRenderContext, Camera?>? FramePrepassHook { get; set; }

		public static event Action<ScriptableRenderContext>? BeforeFrame;

		/// <summary>
		/// Sets the factory used while no pipeline was installed explicitly. A game
		/// assembly calls this during startup to install its own default; null restores the built-in renderer.
		/// </summary>
		public static void SetDefaultPipelineFactory(Func<RenderPipeline>? pipelineFactory)
		{
			defaultPipelineFactory = pipelineFactory;
			if (activePipeline != null)
			{
				activePipeline.Dispose();
				activePipeline = null;
			}
		}

		/// <summary>
		/// Runs one frame. The ENGINE frames it - it gathers the draw list, hands the
		/// frame its camera, opens its render pass and paints the sky into it - and the
		/// active pipeline records its own passes inside that frame. A frame nobody
		/// installed a pipeline for is still a frame: it shows the engine's sky.
		/// </summary>
		public static void Render()
		{
			RenderPipeline? pipeline = ActivePipeline;
			try { pipeline?.PrepareFrame(); }
			catch (Exception error) { Debug.LogError($"Pipeline preparation failed. {error.Message}"); }
			GatherDrawItems();

			// THE FRAME'S LIGHT is the SCENE's: the main directional light the scene
			// selected, resolved into the block every lit shader of this frame reads.
			// A scene with no directional light is lit by nothing, which is what makes
			// "the scene must have a Directional Light to be lit" true rather than a
			// default nobody asked for.
			int iWindowWidth = RhiApi.VspRhi_GetBackbufferWidth();
			int iWindowHeight = RhiApi.VspRhi_GetBackbufferHeight();
			// A minimized window has no drawable extent until the next resize.
			if (iWindowWidth <= 0 || iWindowHeight <= 0) return;
			EnsureSceneOutput();
			renderContext.BeginFrame(frameDrawItems, s_pSceneOutput?.Width ?? iWindowWidth, s_pSceneOutput?.Height ?? iWindowHeight);
			try { BeforeFrame?.Invoke(renderContext); }
			catch (Exception error) { Debug.LogError($"Scene preparation failed. {error.Message}"); }
			ResolveFrameLight();

			CommandBuffer commandBuffer = renderContext.CommandBuffer;

			// The camera the frame is looked at with. Asking a pipeline for it is what
			// lets it build its resources before its first pass runs, so the very first
			// frame already has a camera and a sky.
			Camera? frameCamera = pipeline?.Camera;
			if (s_pPreviewView is { } pView)
			{
				RhiApi.VspRhi_SetFrameViewDirection(pView.Eye.X, pView.Eye.Y, pView.Eye.Z, pView.Forward.X,
					pView.Forward.Y, pView.Forward.Z, renderContext.BackbufferWidth / (float)Math.Max(1, renderContext.BackbufferHeight),
					PreviewFieldOfViewRadians, pView.OrthographicSize);
			}
			else if (frameCamera != null)
			{
				commandBuffer.SetCamera(frameCamera);
			}

			// A pipeline with a POST-PROCESSING chain renders into an offscreen target
			// instead of the window, because an effect can only look at what was drawn
			// if what was drawn is somewhere it can sample. A pipeline without one
			// draws straight into the window, exactly as it always did.
			PostProcessStack? postProcess = pipeline?.PostProcess;
			bool bUsePostProcess = postProcess != null && postProcess.IsActive;

			if (bUsePostProcess && !EnsureFrameTarget(
				renderContext.BackbufferWidth, renderContext.BackbufferHeight))
			{
				// The target could not be created (it said so in the log); the frame is
				// drawn directly rather than not drawn at all.
				bUsePostProcess = false;
			}

			// The pipeline's OFF-SCREEN prepasses, with no render pass open: a shadow
			// pass is a pass of its own on a render target, and it has to run before
			// the frame's pass exists so that every lit draw of the frame can read
			// what it produced.
			RenderPipelinePrepasses(pipeline, renderContext);

			// ... and then the ENGINE's own hook, which is where a tool that is not the
			// run's pipeline draws its off-screen passes (the editor's viewports).
			InvokeFramePrepassHook(renderContext, frameCamera);

			if (!bUsePostProcess)
			{
				RenderIntoBackBuffer(commandBuffer, pipeline, frameCamera, iWindowWidth, iWindowHeight);
				renderContext.Submit();
				return;
			}

			// 1. The scene, into the offscreen target: the sky and every pass of the
			//    pipeline, exactly as they would be drawn into the window.
			RenderTarget sceneTarget = frameTarget!;
			commandBuffer.SetRenderTarget(sceneTarget, RenderSettings.BackgroundColor);
			commandBuffer.BeginRenderPass(RenderSettings.BackgroundColor);
			if ((frameCamera != null || HasPreviewView) && pipeline?.DrawSky != false)
			{
				SkyboxRenderer.DrawSky(commandBuffer);
			}
			RenderPipelinePasses(pipeline!, renderContext);
			commandBuffer.EndRenderPass();

			// 2. The effects' own passes. They run with NO render pass open, so an
			//    effect is free to open and close the passes of its own targets.
			commandBuffer.SetRenderTarget(null, RenderSettings.BackgroundColor);
			PostProcessContext postContext = new PostProcessContext(
				commandBuffer,
				renderContext,
				sceneTarget,
				sceneTarget.ColorBindlessSlot,
				sceneTarget.DepthBindlessSlot);
			postProcess!.RenderIntermediate(postContext);

			// 3. The window's pass: the effects composite their result into it and the
			//    engine's interface is drawn on top, in the same pass, so the UI is
			//    never post-processed and a glow cannot blur the HUD.
			commandBuffer.SetRenderTarget(s_pSceneOutput, RenderSettings.BackgroundColor);
			commandBuffer.BeginRenderPass(RenderSettings.BackgroundColor);
			postProcess.Composite(postContext);
			BeginInterfacePass(commandBuffer);

			// The INTERFACE is the engine's, like the sky: it is drawn here - after
			// the pipeline's passes and inside the frame the engine opened - so a
			// game shows a UI without recording it, and a game that records nothing
			// still shows one. Both layout sources go through it: the JSON layout
			// first, then the canvas the game builds in code (VspEngine.UI.UiSystem).
			UiFrameBridge.RenderFrame?.Invoke(commandBuffer, iWindowWidth, iWindowHeight);

			commandBuffer.EndRenderPass();

			renderContext.Submit();
		}

		/// <summary>
		/// Draws the frame straight into the window: the path a pipeline without a
		/// post-processing chain takes, and the one the engine has always had.
		/// </summary>
		private static void RenderIntoBackBuffer(
			CommandBuffer commandBuffer,
			RenderPipeline? pipeline,
			Camera? frameCamera, int iWindowWidth, int iWindowHeight)
		{
			commandBuffer.SetRenderTarget(s_pSceneOutput, RenderSettings.BackgroundColor);

			// The frame's render pass belongs to the frame, not to a pass of the game:
			// it is opened here, cleared to the colour the game set, and the engine's
			// sky is painted into it before the first thing the game draws - so the sky
			// is behind everything, whatever the pipeline does.
			commandBuffer.BeginRenderPass(RenderSettings.BackgroundColor);
			if ((frameCamera != null || HasPreviewView) && pipeline?.DrawSky != false)
			{
				SkyboxRenderer.DrawSky(commandBuffer);
			}

			RenderPipelinePasses(pipeline, renderContext);

			BeginInterfacePass(commandBuffer);
			UiFrameBridge.RenderFrame?.Invoke(commandBuffer, iWindowWidth, iWindowHeight);

			// ... and it is closed here, so a pass that forgot to is still inside a
			// complete frame rather than one the backend refuses.
			commandBuffer.EndRenderPass();
		}

		private static void BeginInterfacePass(CommandBuffer pCommands)
		{
			if (s_pSceneOutput == null) return;
			UiFrameBridge.RenderSceneFrame?.Invoke(pCommands, s_pSceneOutput.Width, s_pSceneOutput.Height);
			pCommands.EndRenderPass();
			pCommands.SetRenderTarget(null, RenderSettings.BackgroundColor);
			pCommands.BeginRenderPass(RenderSettings.BackgroundColor);
		}

		/// <summary>
		/// Runs the pipeline's off-screen prepasses while NO render pass is open, and
		/// reports a broken one instead of propagating it. The frame's target is left
		/// selected as the back buffer afterwards, so a prepass that forgot to hand
		/// the frame back cannot send the frame's own passes into a shadow map.
		/// </summary>
		private static void RenderPipelinePrepasses(RenderPipeline? pipeline, ScriptableRenderContext context)
		{
			if (pipeline == null)
			{
				return;
			}

			try
			{
				pipeline.RenderPrepasses(context);
			}
			catch (Exception exception)
			{
				Debug.LogError("RenderPipeline (prepasses): " + exception.Message);
			}

			context.CommandBuffer.SetRenderTarget(null, RenderSettings.BackgroundColor);
		}

		/// <summary>
		/// Runs the engine's frame-prepass hook while NO render pass is open, reporting a
		/// broken one instead of propagating it, and hands the frame back to the back
		/// buffer afterwards - so a hook that forgot to cannot send the frame's own
		/// passes into one of its targets.
		/// </summary>
		private static void InvokeFramePrepassHook(ScriptableRenderContext context, Camera? frameCamera)
		{
			Action<ScriptableRenderContext, Camera?>? framePrepassHook = FramePrepassHook;
			if (framePrepassHook == null)
			{
				return;
			}

			try
			{
				framePrepassHook(context, frameCamera);
			}
			catch (Exception exception)
			{
				// A tool's hook must not tear the frame down: report it and close the frame
				// with whatever the pipeline already recorded.
				Debug.LogError("FramePrepassHook: " + exception.Message);
			}

			context.CommandBuffer.SetRenderTarget(null, RenderSettings.BackgroundColor);
		}

		/// <summary>Runs the active pipeline's own passes, reporting a broken one instead of propagating it.</summary>
		private static void RenderPipelinePasses(RenderPipeline? pipeline, ScriptableRenderContext context)
		{
			if (pipeline == null)
			{
				return;
			}

			try
			{
				pipeline.Render(context);
			}
			catch (Exception exception)
			{
				// A broken pipeline must not tear the process down: report the
				// failure and close the frame with whatever was recorded.
				Debug.LogError("RenderPipeline: " + exception.Message);
			}
		}

		/// <summary>
		/// The target a post-processed frame's scene is rendered into: the size of
		/// the window, with a depth texture, re-created when the window's size
		/// changes. It is the engine's, not a pipeline's, because it is a property of
		/// the frame rather than of any effect.
		/// </summary>
		private static bool EnsureFrameTarget(int width, int height)
		{
			if (width <= 0 || height <= 0)
			{
				Debug.LogError("RenderPipelineManager: the frame is " + width + "x" + height
					+ "; there is nothing to render into.");
				return false;
			}

			if (frameTarget != null && frameTargetWidth == width && frameTargetHeight == height)
			{
				return frameTarget.IsValid;
			}

			frameTarget?.Dispose();
			frameTarget = RenderTarget.Create(width, height, true);
			frameTargetWidth = width;
			frameTargetHeight = height;

			if (frameTarget == null)
			{
				Debug.LogError("RenderPipelineManager: the frame's offscreen target could not be created at "
					+ width + "x" + height + "; the frame is drawn straight into the window.");
				return false;
			}

			Debug.Log("RenderPipelineManager: the frame renders into an offscreen "
				+ width + "x" + height + " target so post-processing can read it.");
			return true;
		}

		/// <summary>
		/// Releases the active pipeline and its graphics resources. The engine
		/// calls it while the graphics backend is still alive.
		/// </summary>
		public static void ReleaseActivePipeline()
		{
			s_pSceneOutput?.Dispose();
			s_pSceneOutput = null;
			s_iOutputWidth = s_iOutputHeight = 0;
			s_pPreviewView = null;
			activePipeline?.Dispose();
			activePipeline = null;
			SkyboxRenderer.ReleaseResources();

			// The interface is the engine's, so its device resources are released
			// with the frame that owns them rather than by the pipeline that was
			// drawing into it.
			UiFrameBridge.Release?.Invoke();
			frameDrawItems.Clear();

			// The frame's offscreen target belongs to the run, not to the pipeline: a
			// pipeline that had a chain is gone, and the target its chain read goes
			// with it.
			frameTarget?.Dispose();
			frameTarget = null;
			frameTargetWidth = 0;
			frameTargetHeight = 0;
		}

		/// <summary>
		/// Writes the light this frame is lit by: the scene's MAIN directional light,
		/// or no light at all when the scene has none.
		///
		/// WHY THE ENGINE DOES IT. The light belongs to the FRAME, like the camera and
		/// the sky: a shader reads it from the engine's own lighting block, and two
		/// draws of one frame cannot be lit differently. What a scene is lit BY is the
		/// scene's business - a <see cref="VspEngine.DirectionalLight"/> component -
		/// so the engine is the only place the two meet: the scene says which light,
		/// the frame says how a shader reads it.
		///
		/// A scene with no light resolves to zero intensity rather than to a default
		/// sun, and that transition is reported once, because "everything went dark"
		/// with nothing in the log is the one failure a person cannot diagnose.
		/// </summary>
		private static void ResolveFrameLight()
		{
			uint mainLightHandle = DirectionalLightImpl.VspScene_GetMainDirectionalLight();
			bool hasLight =
				mainLightHandle != 0 &&
				DirectionalLight.TryResolveFrameLight(mainLightHandle, frameLightDirectionIntensity, frameLightColorRgb) &&
				frameLightDirectionIntensity[3] > 0.0f;

			if (hasLight)
			{
				RenderSettings.ResolveFrameLight(
					new Vector4(
						frameLightDirectionIntensity[0],
						frameLightDirectionIntensity[1],
						frameLightDirectionIntensity[2],
						frameLightDirectionIntensity[3]),
					new Vector4(frameLightColorRgb[0], frameLightColorRgb[1], frameLightColorRgb[2], 1.0f));

				if (lastFrameLightHandle != mainLightHandle)
				{
					lastFrameLightHandle = mainLightHandle;
					hasReportedNoFrameLight = false;
					Debug.Log("RenderPipelineManager: the frame is lit by the scene's main directional light (handle "
						+ mainLightHandle + ", direction " + FormatFloat(frameLightDirectionIntensity[0]) + ", "
						+ FormatFloat(frameLightDirectionIntensity[1]) + ", " + FormatFloat(frameLightDirectionIntensity[2])
						+ ", intensity " + FormatFloat(frameLightDirectionIntensity[3]) + ").");
				}
				return;
			}

			RenderSettings.ResolveFrameLight(Vector4.Zero, Vector4.Zero);

			if (!hasReportedNoFrameLight)
			{
				hasReportedNoFrameLight = true;
				lastFrameLightHandle = 0;
				Debug.Log("RenderPipelineManager: the scene has no directional light, so the frame is drawn unlit "
					+ "(a VspEngine.DirectionalLight component is what lights a scene).");
			}
		}

		/// <summary>
		/// A number for a log line with a point as the decimal separator whatever
		/// locale the machine is set to: the acceptance run reads these lines.
		/// </summary>
		private static string FormatFloat(float value) =>
			value.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);

		/// <summary>
		/// Builds the frame's draw list from the native scene: every renderable
		/// component of an active game object contributes one entry.
		/// </summary>
		private static void GatherDrawItems()
		{
			frameDrawItems.Clear();

			uint renderableCount = SceneImpl.VspComponent_GetRenderableCount();
			for (uint renderableIndex = 0; renderableIndex < renderableCount; ++renderableIndex)
			{
				uint componentHandle = SceneImpl.VspComponent_GetRenderableHandle(renderableIndex);
				if (componentHandle == 0)
				{
					continue;
				}

				uint gameObjectHandle = SceneImpl.VspComponent_GetOwnerGameObject(componentHandle);
				uint transformHandle = SceneImpl.VspGameObject_GetTransform(gameObjectHandle);
				if (transformHandle == 0)
				{
					continue;
				}

				// The world matrix is what a vertex stage needs; the position is
				// the same information in the form a 2D-style pipeline reads.
				SceneImpl.VspTransform_GetWorldMatrix(transformHandle, worldMatrixScratch);
				SceneImpl.VspTransform_GetWorldPosition(transformHandle, positionXyzScratch);
				Vector3 position = new Vector3(positionXyzScratch[0], positionXyzScratch[1], positionXyzScratch[2]);

				uint materialHandle = SceneImpl.VspComponent_GetMaterial(componentHandle);
				frameDrawItems.Add(new RenderDrawItem(
					componentHandle, transformHandle, position, ToMatrix4x4(worldMatrixScratch), materialHandle));
			}
		}

		/// <summary>
		/// Turns the native column-major matrix into a <see cref="Matrix4x4"/>,
		/// which stores rows: element (row, column) sits at column * 4 + row.
		/// </summary>
		private static Matrix4x4 ToMatrix4x4(float[] columnMajorValues)
		{
			return new Matrix4x4(
				columnMajorValues[0], columnMajorValues[4], columnMajorValues[8], columnMajorValues[12],
				columnMajorValues[1], columnMajorValues[5], columnMajorValues[9], columnMajorValues[13],
				columnMajorValues[2], columnMajorValues[6], columnMajorValues[10], columnMajorValues[14],
				columnMajorValues[3], columnMajorValues[7], columnMajorValues[11], columnMajorValues[15]);
		}
	}
}
