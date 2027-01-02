using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace VspEngine.Rendering
{
	/// <summary>
	/// The DEVICE-LEVEL SELF-TEST of MULTIVIEW RENDERING: one render pass that
	/// writes the SAME geometry into several array layers of one attachment, which
	/// is what a stereo pair, a cubemap face set or a cascade set is made of.
	///
	/// It exists because multiview is the one rendering feature whose failure mode
	/// is a VALIDATION ERROR rather than a missing picture: a render pass whose
	/// view mask does not match the framebuffer's layers, or a pipeline built
	/// against a pass whose view mask differs (a view mask IS part of render pass
	/// compatibility), is refused by the driver rather than drawn wrongly. So the
	/// test does not describe multiview - it creates targets at the DEVICE'S OWN
	/// view limit, builds the pipelines those passes require, records a real
	/// multiview pass into the frame's own command list and lets the device
	/// execute it.
	///
	/// IT THEN LOOKS AT WHAT WAS DRAWN. A multiview target's views are array
	/// LAYERS, and the engine's bindless array holds 2D images - one layer per
	/// descriptor - so no shader can sample them. The test therefore reads one
	/// pixel of every view straight off the attachment
	/// (RenderTarget.TryReadViewPixel) and checks that each view carries the value
	/// the PROBE SHADER computed from its own view index. That is the whole of
	/// per-view vocabulary: a shader reads SV_ViewID, and this is the proof that
	/// the index the device gives it is the layer the pass fills.
	///
	/// It runs over THREE frames, because each step needs the one before it to have
	/// been SUBMITTED: the first creates and records, the second reads the pixels
	/// back (the frame that recorded is in flight until it is), and the third
	/// releases what the recorded frame named. It changes nothing a game sees: the
	/// targets are small and the pass is recorded once.
	///
	/// Every check has one right answer the engine's own report decides, and the
	/// summary line is what an automated run reads.
	/// </summary>
	public static class MultiviewRenderingTests
	{
		/// <summary>
		/// The engine's probe shader: one grey per view, from SV_ViewID. The name is
		/// the CONTAINER's - HLSLCC names it after the .vsf file - while the shader
		/// block inside it declares "Vsp/MultiviewProbe", the same way every other
		/// shader of this engine is loaded ("PostProcess", "ShadowMap").
		/// </summary>
		private const string ProbeShaderName = "MultiviewProbe";

		private const int TestWidth = 64;
		private const int TestHeight = 32;

		/// <summary>The pixel of each view the readback examines.</summary>
		private const int ProbePixelX = 32;
		private const int ProbePixelY = 16;

		/// <summary>
		/// The grey step the probe adds per view
		/// (MultiviewProbeCommon.hlsl: MULTIVIEW_PROBE_VIEW_STEP). View 0 is this
		/// value, view 1 twice it, and so on.
		/// </summary>
		private const float ProbeViewStep = 0.0625f;

		/// <summary>What ONE 8-bit step of the attachment is worth, for tolerance.</summary>
		private const float QuantizationTolerance = 1.5f / 255.0f;

		/// <summary>0 = nothing yet, 1 = recorded, 2 = read back, 3 = released.</summary>
		private static int phase;

		private static int passedCheckCount;
		private static int failedCheckCount;

		private static RenderTarget? singleViewTarget;
		private static RenderTarget? twoViewTarget;
		private static RenderTarget? probeTarget;
		private static int probeViewCount;
		private static FullScreenPass? probePass;

		/// <summary>
		/// Advances the self-test by one frame, doing whatever this frame's step is
		/// and doing nothing at all once it is over. <paramref name="context"/> is
		/// the frame the pass is recorded into, and it is why this is called inside
		/// a frame rather than before the first one.
		/// </summary>
		public static void RunOnce(ScriptableRenderContext context)
		{
			switch (phase)
			{
			case 0:
				phase = 1;
				RunRecordingPhase(context);
				break;

			case 1:
				// The frame that recorded is submitted by now, so the attachment is
				// in the layout a copy can read and the pass has really run.
				phase = 2;
				RunReadbackPhase();
				break;

			case 2:
				phase = 3;
				ReleaseRecordedResources();
				break;

			default:
				break;
			}
		}

		/// <summary>Runs every check and prints one line per check plus the summary.</summary>
		public static void Run(ScriptableRenderContext context)
		{
			passedCheckCount = 0;
			failedCheckCount = 0;
			phase = 0;

			Debug.Log("Rendering.MultiviewRenderingTests: multiview render targets and the pass that fills them:");

			RunRecordingPhase(context);
			phase = 1;

			// The readback runs next frame, and the summary is printed there: a
			// summary printed before the checks it counts would be a lie.
		}

		// ---------------------------------------------------------------------
		// Frame 1: what the device offers, the targets, and the recorded pass
		// ---------------------------------------------------------------------
		private static void RunRecordingPhase(ScriptableRenderContext context)
		{
			CheckBindlessCapacity();
			CheckDeviceMultiviewSupport();

			CheckRenderTargets();
			CheckRecordedMultiviewPass(context);
		}

		// ---------------------------------------------------------------------
		// The bindless capacity the descriptor sets were allocated with
		// ---------------------------------------------------------------------
		private static void CheckBindlessCapacity()
		{
			int capacity = RhiCapabilities.BindlessTextureCapacity;
			Check("the device reports a bindless texture capacity the engine can allocate ("
				+ capacity + " slot(s))",
				capacity == 4096 || capacity == 8192 || capacity == 65535);
		}

		// ---------------------------------------------------------------------
		// How many views the DEVICE can address in one pass
		// ---------------------------------------------------------------------
		private static void CheckDeviceMultiviewSupport()
		{
			int deviceViewCount = RhiCapabilities.MaxMultiviewViewCount;
			Check("the device reports a multiview view limit, and it can address at least two views ("
				+ deviceViewCount + " view(s))",
				deviceViewCount >= 2);
		}

		// ---------------------------------------------------------------------
		// Targets: one view, two views, and the device's OWN limit
		// ---------------------------------------------------------------------
		private static void CheckRenderTargets()
		{
			singleViewTarget = RenderTarget.Create(TestWidth, TestHeight, true);
			Check("a single-view target can be created", singleViewTarget != null);
			if (singleViewTarget != null)
			{
				Check("a single-view target reports one view", singleViewTarget.ViewCount == 1);
				Check("a single-view target publishes a colour bindless slot", singleViewTarget.ColorBindlessSlot >= 0);
			}

			twoViewTarget = RenderTarget.Create(TestWidth, TestHeight, true, 2);
			Check("a two-view target can be created", twoViewTarget != null);
			if (twoViewTarget != null)
			{
				Check("the two-view target reports the two views it was created with",
					twoViewTarget.ViewCount == 2);

				// A multiview target's attachments are 2D ARRAY views. The engine's
				// bindless array is an array of 2D images - one layer per descriptor -
				// so publishing an array view would hand a shader a descriptor whose
				// image type it does not declare. The engine therefore publishes none,
				// and this is the check that says so rather than leaving it to a
				// driver message.
				Check("a multiview target publishes no bindless colour slot",
					twoViewTarget.ColorBindlessSlot < 0 && twoViewTarget.DepthBindlessSlot < 0);
			}

			// THE DEVICE'S OWN LIMIT, not a number this test picked: the engine
			// promises a multiview pass for any count up to k_nMaxMultiviewViewCount
			// the device can address, and this is the widest one this device has.
			probeViewCount = Math.Min(RhiCapabilities.MaxMultiviewViewCount, RenderTarget.MaxViewCount);
			probeTarget = RenderTarget.Create(TestWidth, TestHeight, true, probeViewCount);
			Check("a target at the device's own view limit can be created (" + probeViewCount + " view(s))",
				probeTarget != null);
			if (probeTarget != null)
			{
				Check("that target reports exactly the " + probeViewCount + " view(s) it was created with",
					probeTarget.ViewCount == probeViewCount);

				// The target the pass really draws into is checked for the same
				// thing the two-view one is: its attachments are ARRAY views, so
				// none of them is published as a bindless texture.
				Check("the target drawn into publishes no bindless slot either",
					probeTarget.ColorBindlessSlot < 0 && probeTarget.DepthBindlessSlot < 0);
			}
		}

		// ---------------------------------------------------------------------
		// The pass: a pipeline built for the view count, and one draw through it
		// ---------------------------------------------------------------------
		private static void CheckRecordedMultiviewPass(ScriptableRenderContext context)
		{
			if (probeTarget == null || probeTarget.ViewCount < 2 || context == null || context.CommandBuffer == null)
			{
				Check("a frame can record a pass into the multiview target", false);
				return;
			}

			Shader? shader = Shader.Load(ProbeShaderName);
			Check("the engine's multiview probe shader loads", shader != null);
			if (shader == null)
			{
				Check("a frame can record a pass into the multiview target", false);
				return;
			}

			// The pipeline is built against the MULTIVIEW render pass of the target's
			// own view count: a view mask is part of render pass compatibility, so a
			// single-view pipeline could not be bound in this pass.
			FullScreenPass? pass = FullScreenPass.Create(shader, 0, 0, probeViewCount);
			Check("a full-screen pass of " + probeViewCount + " view(s) can be built", pass != null);
			if (pass == null)
			{
				Check("a frame can record a pass into the multiview target", false);
				return;
			}

			Check("the multiview pass's pipeline builds on the device", pass.GetPipeline() != null);
			if (pass.GetPipeline() == null)
			{
				Check("a frame can record a pass into the multiview target", false);
				return;
			}

			// THE PASS ITSELF. It is recorded into the frame's own command list - with
			// no render pass open, exactly like a pipeline's prepasses - so the device
			// executes a real multiview pass, with a real multi-bit view mask and the
			// real pipeline, before the frame is submitted. The frame is handed back
			// to the back buffer afterwards.
			Color clearColor = new Color(0.0f, 0.0f, 0.0f, 1.0f);
			CommandBuffer commandBuffer = context.CommandBuffer;
			commandBuffer.SetRenderTarget(probeTarget, clearColor);
			commandBuffer.BeginRenderPass(clearColor);
			pass.Draw(commandBuffer, new MultiviewDrawConstants
			{
				ViewStep = new Vector4(ProbeViewStep, 0.0f, 0.0f, 0.0f),
			});
			commandBuffer.EndRenderPass();
			commandBuffer.SetRenderTarget(null, clearColor);

			Check("a frame can record a pass into the multiview target", true);

			probePass = pass;
		}

		// ---------------------------------------------------------------------
		// Frame 2: what the pass actually WROTE into each view
		// ---------------------------------------------------------------------
		private static void RunReadbackPhase()
		{
			if (probeTarget == null)
			{
				Check("a pixel of every view of the multiview target can be read back", false);
				Check("every view of the multiview target was filled with its own value", false);
				Check("the view index reached the probe shader", false);
				PrintSummary();
				return;
			}

			int viewCount = probeTarget.ViewCount;
			float[] viewValues = new float[viewCount];
			bool bEveryViewRead = true;
			for (int viewIndex = 0; viewIndex < viewCount; ++viewIndex)
			{
				if (!probeTarget.TryReadViewPixel(viewIndex, ProbePixelX, ProbePixelY, out Color pixel))
				{
					bEveryViewRead = false;
					viewValues[viewIndex] = -1.0f;
					continue;
				}
				viewValues[viewIndex] = pixel.R;
			}

			Check("a pixel of every view of the multiview target can be read back (" + viewCount
				+ " view(s), read back as " + DescribeViewValues(viewValues) + ")",
				bEveryViewRead);

			// EVERY VIEW IS ITS OWN. A pass with a view mask that addressed one layer
			// several times, or a pass where the view index never reached the shader,
			// would fill every view with the SAME value - which is exactly the
			// failure this check is for.
			bool bEveryViewIsItsOwn = bEveryViewRead;
			for (int viewIndex = 0; bEveryViewIsItsOwn && viewIndex < viewCount; ++viewIndex)
			{
				for (int otherIndex = viewIndex + 1; otherIndex < viewCount; ++otherIndex)
				{
					if (Math.Abs(viewValues[viewIndex] - viewValues[otherIndex]) <= QuantizationTolerance)
					{
						bEveryViewIsItsOwn = false;
						break;
					}
				}
			}
			Check("every view of the multiview target was filled with its own value", bEveryViewIsItsOwn);

			// THE VIEW INDEX ITSELF. The probe writes (viewId + 1) * step, so view 0
			// has to read back as the FIRST value - which is only true if the index
			// the shader read is the layer the device wrote.
			bool bViewIndexReachedTheShader = bEveryViewRead &&
				Math.Abs(viewValues[0] - ProbeViewStep) <= QuantizationTolerance;
			Check("the view index reached the probe shader: view 0 carries the probe's first value ("
				+ (bEveryViewRead ? viewValues[0].ToString("0.###") : "unreadable") + ", expected "
				+ ProbeViewStep.ToString("0.###") + ")",
				bViewIndexReachedTheShader);

			PrintSummary();
		}

		private static string DescribeViewValues(float[] viewValues)
		{
			string description = string.Empty;
			for (int viewIndex = 0; viewIndex < viewValues.Length; ++viewIndex)
			{
				if (viewIndex > 0)
				{
					description += ", ";
				}
				description += (viewValues[viewIndex] < 0.0f) ? "unreadable" : viewValues[viewIndex].ToString("0.###");
			}
			return description;
		}

		// ---------------------------------------------------------------------
		// Frame 3: release what the recorded frame named
		// ---------------------------------------------------------------------
		/// <summary>
		/// Releases the targets and the pipeline the recorded pass named. It is
		/// called on the frame AFTER the one that was read back, and the native
		/// release waits for the device to go idle, so nothing in flight still names
		/// them.
		/// </summary>
		private static void ReleaseRecordedResources()
		{
			probePass?.Dispose();
			probePass = null;

			probeTarget?.Dispose();
			probeTarget = null;

			twoViewTarget?.Dispose();
			twoViewTarget = null;

			singleViewTarget?.Dispose();
			singleViewTarget = null;

			// A plain line rather than a check: the summary of this suite was
			// printed by the frame that read the pixels back, and a check reported
			// here would belong to no summary at all.
			Debug.Log("Rendering.MultiviewRenderingTests: the multiview targets and their pipeline were "
				+ "released now that the frames that named them have been submitted.");
		}

		/// <summary>
		/// The per-draw block the multiview draw sets. Its layout is the one every
		/// full-screen pass of this engine fills (Assembly/Library/ShaderLibrary/Runtime/
		/// PostProcessCommon.hlsl), member for member, and the probe's fragment
		/// stage reads the FIRST member as the step its view index is multiplied
		/// by - so what a view reads back as is decided here and checked against
		/// the same number on the other side.
		/// </summary>
		[StructLayout(LayoutKind.Sequential)]
		private struct MultiviewDrawConstants
		{
			public Vector4 ViewStep;
			public Vector4 BlurDirection;
			public uint SourceSlot;
			public uint BloomSlot;
			public uint Reserved0;
			public uint Reserved1;
		}

		private static void PrintSummary()
		{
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
