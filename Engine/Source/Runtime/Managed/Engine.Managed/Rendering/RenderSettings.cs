namespace VspEngine.Rendering
{
	/// <summary>
	/// The settings a frame is rendered with, as a game reaches them. They describe
	/// the FRAME rather than a draw: what it clears to and which sky is painted
	/// behind everything - which is why they live on the engine's frame driver and
	/// not on any pipeline.
	///
	/// The engine paints the sky of every frame itself (see <see cref="Skybox"/>);
	/// a pipeline records its own passes into the frame it is given and never has to
	/// know the sky exists.
	/// </summary>
	public static class RenderSettings
	{
		private static Material? skyboxMaterial;

		// What the frame is BEING lit by, as the engine resolved it from the scene's
		// main directional light: xyz the direction the light travels and w its
		// intensity, plus the linear RGB colour it is lit with. Zero - no light at
		// all - until a frame resolves one, which is the honest answer: a scene with
		// no directional light is drawn unlit.
		private static System.Numerics.Vector4 frameLight = System.Numerics.Vector4.Zero;
		private static System.Numerics.Vector4 frameLightColor = System.Numerics.Vector4.Zero;

		// The camera's far plane, until a pipeline says how far it wants shadows. The
		// STARTING value is the engine's configuration (Resource/engine.yaml,
		// "render.shadowDistance"); a pipeline that cares sets its own.
		private static float shadowDistance =
			EngineConfiguration.GetFloat(EngineConfiguration.EngineFileName, "render.shadowDistance");

		/// <summary>
		/// The material every frame's sky is drawn with, or null for the engine's own
		/// default sky (see <see cref="SkyboxRenderer.DefaultMaterial"/>).
		///
		/// This is the whole of the skybox's configuration: the material names the
		/// shader that draws the sky and carries the values it is drawn with, so
		/// replacing the material replaces the sky - a differently TINTED sky is a
		/// different material of the engine's shader, and a completely different sky
		/// is a material of a shader that declares the same properties (see
		/// <see cref="SkyboxRenderer.PropertyNames"/>).
		/// </summary>
		public static Material? Skybox
		{
			get => skyboxMaterial;
			set => skyboxMaterial = value;
		}

		/// <summary>
		/// Whether the engine paints a sky at all. True by default; a game that wants
		/// to see its own clear colour (an editor viewport, a loading screen) turns it
		/// off for a frame.
		/// </summary>
		public static bool SkyboxEnabled { get; set; } = true;

		/// <summary>
		/// The light every draw of the frame is being lit by: xyz is the direction
		/// the light TRAVELS and w its intensity; <see cref="FrameLightColor"/> is the
		/// colour it is lit with.
		///
		/// It is the FRAME's light, not a draw's: the engine writes it into the
		/// shader's <c>CONSTANT_BUFFER(Lighting)</c> block, so two draws of one frame
		/// cannot be lit differently and a pipeline never hands a light to a draw.
		///
		/// IT IS A READOUT, NOT A SETTING. What a scene is lit by is the scene's own
		/// <see cref="VspEngine.DirectionalLight"/> component - that is what "the
		/// scene has a sun" means - and the engine resolves the scene's main light
		/// into these two once per frame (see RenderPipelineManager). A scene with no
		/// directional light reports a zero intensity here, and its frames are drawn
		/// unlit rather than being handed a default light nobody asked for.
		/// </summary>
		public static System.Numerics.Vector4 FrameLight => frameLight;

		/// <summary>The linear RGB colour the frame's light is (see <see cref="FrameLight"/>).</summary>
		public static System.Numerics.Vector4 FrameLightColor => frameLightColor;

		/// <summary>
		/// Records what the frame is lit by and hands it to the backend, which is
		/// what writes it into the block a shader reads. Called by the ENGINE once
		/// per frame, from the scene's main directional light; a pipeline reads
		/// <see cref="FrameLight"/> rather than writing it.
		/// </summary>
		internal static void ResolveFrameLight(System.Numerics.Vector4 directionIntensity, System.Numerics.Vector4 color)
		{
			frameLight = directionIntensity;
			frameLightColor = color;

			RhiApi.VspRhi_SetFrameLight(directionIntensity.X, directionIntensity.Y, directionIntensity.Z, directionIntensity.W);
			RhiApi.VspRhi_SetFrameLightColor(color.X, color.Y, color.Z);
		}

		/// <summary>
		/// How far from the camera a shadow is still drawn, in world units. 0 keeps
		/// the camera's far plane, which is the widest box the light can be fitted to
		/// and therefore the blurriest map: a shadow map spends its texels on the box
		/// it covers, so a pipeline that wants a readable shadow sets the distance it
		/// cares about.
		///
		/// It belongs to the FRAME like the light does: the engine fits the light's
		/// box to it and writes the matrices into the block a shader reads.
		/// </summary>
		public static float ShadowDistance
		{
			get => shadowDistance;
			set
			{
				shadowDistance = value;
				RhiApi.VspRhi_SetFrameShadowDistance(value);
			}
		}

		// The colour the frame is cleared to before anything is drawn. It is the
		// ENGINE's configured clear colour (Resource/engine.yaml, "render.clearColor"),
		// not a second copy of it: the native EngineSettings validates the same key,
		// and a game that wants another background assigns <see cref="BackgroundColor"/>.
		private static Color backgroundColor =
			EngineConfiguration.GetColor(EngineConfiguration.EngineFileName, "render.clearColor");

		/// <summary>
		/// The colour the frame is cleared to before anything is drawn. The sky -
		/// when there is one - covers it, so this is what shows through where the
		/// sky does not reach. It starts at the configured engine clear colour and a
		/// game may assign its own for the frames it owns.
		/// </summary>
		public static Color BackgroundColor
		{
			get => backgroundColor;
			set => backgroundColor = value;
		}

		/// <summary>The material the next frame will actually be drawn with: the game's, or the engine's default.</summary>
		public static Material? ResolvedSkybox =>
			SkyboxEnabled ? (skyboxMaterial ?? SkyboxRenderer.GetOrCreateDefaultMaterial()) : null;

		/// <summary>
		/// Creates a material of the engine's sky shader: the starting point of a sky
		/// of a game's own. Tint it, then put it in <see cref="Skybox"/>.
		///
		/// A game that wants a completely different sky writes its own shader instead
		/// and hands the engine a material of that: the engine reads the same
		/// properties by name (see <see cref="SkyboxRenderer.PropertyNames"/>) and
		/// fills the same push-constant block, so any shader that declares them draws
		/// the engine's sky.
		/// </summary>
		public static Material? CreateSkyboxMaterial() => SkyboxRenderer.CreateMaterialFromDefaultShader();
	}
}