using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

using Assembly.UI;

using VspEngine;
using VspEngine.Rendering;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace Assembly.Rendering
{
    /// <summary>
    /// The game's frame, assembled as a RENDER GRAPH.
    ///
    /// This is GAME code: the engine ships no pipeline of its own, so rendering -
    /// and with it every shader load - starts here. The flow is
    ///
    ///     Camera                       the camera the engine opens the frame with
    ///     EnsureResources()            shader, meshes, camera rig, UI renderer
    ///     graph.Compile() + Execute()   the passes, in dependency order
    ///     submit
    ///
    /// The FRAME around those passes is the engine's, not this pipeline's: the
    /// engine hands it the camera, opens its render pass, clears it and paints the
    /// sky into it before the first pass below runs - see RenderPipelineManager. A
    /// pipeline records passes INSIDE a frame; it neither opens nor closes one.
    ///
    /// and the graph is what decides WHICH passes run and in which order:
    ///
    ///     Ground     draws the ground plate the cube moves over
    ///     Cube       draws every drawable the engine gathered, as the lit cube
    ///     Interface  draws the flat HUD on top, reading the font atlas
    ///     Debug      a pass that exists but is switched off - the graph culls it
    ///
    /// Everything the frame needs beyond the engine's clear and sky is a pass,
    /// which is what makes the frame readable and what lets a pass be switched off
    /// without touching the code around it.
    /// </summary>
    public sealed class LitCubeRenderPipeline : RenderPipeline
    {
        private const uint WhiteTextureSize = 8;

        // THE SHADER CONTENT NAMES ARE THE PROJECT'S (Config/DemoProject.yaml,
        // "shading"): the keyword the lit shader's shadow branch is built on, the
        // engine shadow-caster container the pipeline loads and the LightMode of the
        // pass a lit draw is recorded with. A project that ships its own shaders
        // names its own here; changing them is a content change, and it is data.
        private static string ShadowKeyword => DemoProjectConfig.Current.ShadowKeyword;

        /// <summary>Container name of the engine's shadow-caster shader.</summary>
        private static string EngineShadowShaderName => DemoProjectConfig.Current.EngineShadowShaderName;

        /// <summary>The LightMode of the pass a lit draw is rendered with.</summary>
        private static string ForwardLightMode => DemoProjectConfig.Current.ForwardLightMode;

        // -------- Project parameters --------
        // Every value this pipeline draws with - the shader, the light, the
        // ambient fill, the clear colour, the ground, the camera and when the sky
        // is replaced - comes from Config/DemoProject.yaml, read once here. The
        // file is the project; this class is only what reads it.
        private readonly DemoProjectConfig project = DemoProjectConfig.Current;

        // -------- Resources the pipeline owns --------
        private Shader? shader;
        private Material? cubeMaterial;
        private Texture2D? whiteTexture;

        private DemoMesh? cubeMesh;
        private DemoMesh? groundMesh;
        private VertexBuffer? cubeVertexBuffer;
        private IndexBuffer? cubeIndexBuffer;
        private VertexBuffer? groundVertexBuffer;
        private IndexBuffer? groundIndexBuffer;

        // -------- Scene the pipeline owns --------
        private GameObject? groundObject;
        private MeshCollider? groundCollider;

        // The scene's sun: the object that carries the DirectionalLight component.
        // It belongs to the SCENE rather than to this pipeline's own bookkeeping,
        // because the engine is what resolves the scene's main light into a frame.
        private GameObject? sunObject;
        private DirectionalLight? sunLight;

        private GameObject? cameraObject;
        private Camera? camera;
        private ThirdPersonCameraRig? cameraRig;

        // -------- Interface --------
        // The demo owns its HUD and the live canvas in it; the RENDERER of the
        // interface - its shader, its pipeline, its buffers - and the frame it is
        // drawn in belong to the engine (VspEngine.UI.UiSystem).
        private DemoHud? hud;

        // -------- Shadows --------
        // The shadow map is a render target of the ENGINE's shadow shader, drawn in
        // a pass of its own before the frame's pass opens. The pipeline owns what a
        // shadow map is FOR - the casters - and the engine owns the map, the pass
        // brackets and the hand-off to every lit draw of the frame.
        private ShadowMapRenderer? shadowRenderer;
        private Shader? shadowCasterShader;
        private GraphicsPipeline? shadowCasterPipeline;

        // -------- Post-processing --------
        // The chain the engine runs after this pipeline's own passes. When there is
        // one, the engine renders the scene into an offscreen target and hands it
        // to the chain, which is what lets an effect sample the finished picture.
        private BloomEffect? bloomEffect;
        private PostProcessStack? postProcessStack;

        // -------- Frame assembly --------
        private readonly RenderGraph frameGraph = new RenderGraph("LitCubeFrame");
        private readonly Dictionary<int, GraphicsPipeline> pipelinesByVariant = new Dictionary<int, GraphicsPipeline>();

        private bool resourcesReady;
        private bool resourceCreationFailed;
        private bool hasLoggedGraphSummary;
        private bool hasReplacedSky;

        /// <summary>The shader the pipeline loaded, once it has one.</summary>
        public Shader? Shader => shader;

        /// <summary>The third-person rig that places the camera.</summary>
        public ThirdPersonCameraRig? CameraRig => cameraRig;

        /// <summary>
        /// The post-processing chain of this frame: bloom, when the project asked for
        /// it. Returning null is how a pipeline says "draw straight into the frame",
        /// and it is what the engine does when the effect could not be created.
        /// </summary>
        public override PostProcessStack? PostProcess => postProcessStack;

        /// <summary>The shadow map this pipeline's frame is drawn with, or null.</summary>
        public RenderTarget? ShadowMap => shadowRenderer?.ShadowMap;

        /// <summary>The interface the pipeline draws.</summary>
        public DemoHud? Hud => hud;

        /// <summary>
        /// The frame's OFF-SCREEN prepass: the shadow map. It runs before the engine
        /// opens the frame's render pass, because a render pass may only be opened
        /// while no other one is - and it ends by handing the map to the frame, which
        /// is what makes every lit draw of the frame read it.
        ///
        /// The matrices the caster transforms by come from the frame's camera, which
        /// the engine has already been given by the time this runs, so the light's
        /// box fits the view the frame is about to be drawn from.
        /// </summary>
        public override void RenderPrepasses(ScriptableRenderContext context)
        {
            EnsureResources();

            if (!resourcesReady || shadowRenderer == null || !shadowRenderer.IsValid)
            {
                return;
            }

            if (shadowCasterPipeline == null)
            {
                shadowCasterPipeline = shadowRenderer.GetOrCreateCasterPipeline(
                    shadowCasterShader, DemoVertex.Stride);
                if (shadowCasterPipeline == null)
                {
                    // The reason is in the log; the frame is drawn unshadowed rather
                    // than not drawn at all.
                    return;
                }

                Debug.Log("LitCubeRenderPipeline: the shadow pass draws with the engine's '"
                    + ShadowMapRenderer.ShadowCasterLightMode + "' pass of shader '"
                    + (shadowCasterShader?.ShaderName ?? "-") + "'.");
            }

            CommandBuffer commandBuffer = context.CommandBuffer;
            if (!shadowRenderer.BeginShadowPass(commandBuffer))
            {
                return;
            }

            int mapSize = shadowRenderer.Resolution;
            commandBuffer.SetViewport(0.0f, 0.0f, mapSize, mapSize);
            commandBuffer.SetScissor(0, 0, (uint)mapSize, (uint)mapSize);
            commandBuffer.BindPipeline(shadowCasterPipeline);
            commandBuffer.BindVertexBuffer(cubeVertexBuffer!);
            commandBuffer.BindIndexBuffer(cubeIndexBuffer!);

            // Every drawable of the scene casts: the same list the frame's own passes
            // draw, transformed into the light's space by the shader.
            foreach (RenderDrawItem drawItem in context.DrawItems)
            {
                LitCubeDrawConstants drawConstants = BuildDrawConstants(drawItem.WorldMatrix);
                commandBuffer.SetDrawConstants(in drawConstants);
                commandBuffer.DrawIndexed((uint)cubeMesh!.Indices.Length);
            }

            // Hands the map to the frame and returns to it, so the passes that follow
            // draw into the window and read the shadow just rendered.
            shadowRenderer.EndShadowPass(commandBuffer);
        }

        public override void Render(ScriptableRenderContext context)
        {
            EnsureResources();

            if (!resourcesReady)
            {
                // Without resources the frame is still the engine's - it was opened,
                // cleared and given a sky before this ran - so there is nothing to do
                // but let it end.
                context.Submit();
                return;
            }

            // The draw list the engine gathered for this frame: what the Cube
            // pass draws, and where the status line reads the cube's position.
            frameDrawItems = context.DrawItems;

            int backbufferWidth = context.BackbufferWidth;
            int backbufferHeight = context.BackbufferHeight;

            // The camera follows where the cube IS in the frame being built, which
            // is where the physics step left it - not where the script saw it
            // before that step ran. The draw list is the scene as the frame will
            // draw it, so the camera can never be one step behind the object it
            // follows.
            cameraRig?.SetTarget(FindCubePosition());
            cameraRig?.Update(Time.DeltaTime);

            // The interface reacts to the pointer, before a single command is
            // recorded.
            UpdateInterface(backbufferWidth, backbufferHeight);

            // The render pass, its clear colour and its sky are the ENGINE's: this
            // pipeline records passes INSIDE the frame it was handed, and the engine
            // closes it when this method returns. The camera is the one the frame was
            // given (see Camera), so a shader reads the same view the sky was drawn
            // with.
            CommandBuffer commandBuffer = context.CommandBuffer;

            ReplaceSkyMaterialWhenDue();

            BuildFrameGraph(backbufferWidth, backbufferHeight);

            if (frameGraph.Compile())
            {
                frameGraph.Execute(context);

                if (!hasLoggedGraphSummary)
                {
                    hasLoggedGraphSummary = true;
                    Debug.LogInfo(frameGraph.GetDebugSummary());
                }
            }

            context.Submit();
        }

        /// <summary>
        /// Replaces the engine's sky with a sky of the game's, once, at the frame
        /// the project parameters name.
        ///
        /// Nothing here touches a pass, a shader or a pipeline: a sky IS a material,
        /// and putting a different one in RenderSettings.Skybox is the whole of
        /// replacing it. This one is another material of the ENGINE's sky shader with
        /// the values the parameters give; a game wanting a wholly different sky
        /// would write its own shader and hand over a material of that instead.
        /// </summary>
        private void ReplaceSkyMaterialWhenDue()
        {
            if (hasReplacedSky || project.SkyReplaceFrame <= 0 || Time.FrameCount < project.SkyReplaceFrame)
            {
                return;
            }

            hasReplacedSky = true;

            Material? duskSky = RenderSettings.CreateSkyboxMaterial();
            if (duskSky == null)
            {
                Debug.LogError("LitCubeRenderPipeline: the replacing sky material could not be created.");
                return;
            }

            duskSky.SetVector(project.SkyZenithColorProperty, project.ReplacedSkyZenithColor);
            duskSky.SetVector(project.SkyHorizonColorProperty, project.ReplacedSkyHorizonColor);
            duskSky.SetVector(project.SkyGroundColorProperty, project.ReplacedSkyGroundColor);
            duskSky.SetVector(project.SkySunColorProperty, project.ReplacedSkySunColor);

            RenderSettings.Skybox = duskSky;

            Debug.Log("LitCubeRenderPipeline: the sky was replaced at frame " + Time.FrameCount
                + " by putting a material of the game's in RenderSettings.Skybox.");
        }

        /// <summary>
        /// The camera the frame is rendered from. The engine asks for it before it
        /// opens the frame, which is where a pipeline that builds its resources on
        /// demand builds them - so the first frame already has a camera and a sky.
        /// </summary>
        public override Camera? Camera
        {
            get
            {
                EnsureResources();
                return camera;
            }
        }

        public override void Dispose()
        {
            foreach (GraphicsPipeline pipeline in pipelinesByVariant.Values)
            {
                pipeline.Dispose();
            }
            pipelinesByVariant.Clear();

            // The shadow map and its caster pipeline, then the post-processing chain:
            // the map is a render target the engine owns and the chain owns its own
            // targets and pipelines, so each releases what it created.
            shadowCasterPipeline?.Dispose();
            shadowCasterPipeline = null;
            // A Shader is a handle into the engine's shader library, which owns the
            // loaded container: the pipeline drops the reference and nothing more.
            shadowCasterShader = null;
            shadowRenderer?.Dispose();
            shadowRenderer = null;

            postProcessStack?.Dispose();
            postProcessStack = null;
            bloomEffect = null;

            cubeVertexBuffer?.Dispose();
            cubeVertexBuffer = null;
            cubeIndexBuffer?.Dispose();
            cubeIndexBuffer = null;
            groundVertexBuffer?.Dispose();
            groundVertexBuffer = null;
            groundIndexBuffer?.Dispose();
            groundIndexBuffer = null;

            // Destroying the ground object releases its collider with it.
            groundCollider = null;
            groundObject?.Destroy();
            groundObject = null;

            // The scene's sun goes with the scene this pipeline built: destroying its
            // object releases the DirectionalLight component with it.
            sunLight = null;
            sunObject?.Destroy();
            sunObject = null;

            whiteTexture?.Dispose();
            whiteTexture = null;

            hud?.Dispose();
            hud = null;

            // The engine draws the canvas this HUD published; the canvas is the
            // demo's, so all the demo has to do is stop offering it.
            UiSystem.ImmediateCanvas = null;

            ThirdPersonCameraRig.Detach();
            cameraRig = null;
            cameraObject?.Destroy();
            cameraObject = null;
            camera = null;

            shader = null;
            cubeMaterial = null;

            resourcesReady = false;
            resourceCreationFailed = false;
            hasLoggedGraphSummary = false;
        }

        // -----------------------------------------------------------------
        // Resource creation
        // -----------------------------------------------------------------

        private void EnsureResources()
        {
            if (resourcesReady || resourceCreationFailed)
            {
                return;
            }

            shader = Shader.Load(project.SceneShaderName);
            if (shader == null || !shader.IsValid)
            {
                FailResourceCreation("the compiled shader '" + project.SceneShaderName + "' could not be loaded");
                return;
            }

            cubeMaterial = Material.Create(shader);
            if (cubeMaterial == null)
            {
                FailResourceCreation("the cube material could not be created");
                return;
            }
            cubeMaterial.SetVector(project.SceneBaseColorProperty, project.SceneBaseColor);

            // A material that RECEIVES a shadow says so with a keyword, exactly like
            // the shader's shadow branch does: the variant the material resolves to
            // contains the shadow code, and the variant every draw of this pipeline
            // uses is that one - the cube AND the plate it lands on.
            bool hasShadowKeyword = cubeMaterial.SetKeywordEnabled(ShadowKeyword, project.ShadowsEnabled);
            if (project.ShadowsEnabled && !hasShadowKeyword)
            {
                Debug.LogWarning("LitCubeRenderPipeline: shader '" + project.SceneShaderName
                    + "' declares no '" + ShadowKeyword + "' keyword, so the scene is lit without shadows.");
            }

            // The demo textures nothing, but the bindless array is still exercised:
            // a white texture keeps the sampled value exact.
            whiteTexture = Texture2D.CreateWhite(WhiteTextureSize, WhiteTextureSize);
            if (whiteTexture == null || !whiteTexture.IsValid)
            {
                FailResourceCreation("the white texture could not be created");
                return;
            }

            if (!CreateMeshes() || !CreateCamera() || !CreateInterface())
            {
                return;
            }

            // The collision code is asked a few questions whose answers are
            // arithmetic before the demo relies on it for anything.
            PhysicsSelfTest.Run();

            // The engine's OTHER two simulation paths are asked the same way: the
            // Verlet/XPBD solver that carries cloth, hair, rope and soft bodies, and
            // the particle system that steps with semi-implicit Euler. Both report a
            // rope that hangs to its analytic length, a cloth that does not stretch
            // without bound and a pool that never exceeds its capacity - answers that
            // arithmetic decides, not a picture.
            // The engine's mesh interface is asked a question arithmetic answers: a
            // cube generated by the ENGINE has twenty-four vertices, twelve
            // triangles and the bounds its size says - which is what a pipeline
            // that draws a MeshRenderer's mesh relies on.
            Mesh? generatedCube = Mesh.CreateCube(2.0f);
            if (generatedCube == null || !generatedCube.IsValid)
            {
                Debug.LogError("LitCubeRenderPipeline: the engine's mesh generator returned no mesh.");
            }
            else
            {
                generatedCube.GetBounds(out Vector3 meshMinimum, out Vector3 meshMaximum);
                bool meshIsCorrect = generatedCube.VertexCount == 24
                    && generatedCube.TriangleCount == 12
                    && MathF.Abs(meshMinimum.X + 1.0f) < 0.001f
                    && MathF.Abs(meshMaximum.Y - 1.0f) < 0.001f;
                string meshReport = "MeshSelfTest: cube of size 2 has " + generatedCube.VertexCount
                    + " vertices, " + generatedCube.TriangleCount + " triangles, bounds ("
                    + FormatVector(meshMinimum) + ")..(" + FormatVector(meshMaximum) + ").";
                if (meshIsCorrect)
                {
                    Debug.Log(meshReport);
                }
                else
                {
                    Debug.LogError("LitCubeRenderPipeline: the generated cube is not what the mesh interface promises. " + meshReport);
                }
            }

            int softBodyFailedCheckCount = SoftBody.RunSelfTest(out string softBodyReportText);
            if (softBodyFailedCheckCount == 0 && softBodyReportText.Length > 0)
            {
                Debug.Log(softBodyReportText);
            }
            else
            {
                // 0 means every check passed; anything else - including a negative
                // result, which says the report itself could not be produced - is a
                // failure of the module and is reported as one.
                Debug.LogError("LitCubeRenderPipeline: the soft-body and particle self-test reported "
                    + softBodyFailedCheckCount + " failed check(s). " + softBodyReportText);
            }

            // The engine's FILE layer is asked the same way: it writes a JSON
            // document, reads it back and compares the two, quoting and escaping
            // included. That is the half of serialization the engine did not have -
            // a document could be read but never written - so it is worth an answer
            // from the code itself rather than from a picture of a saved file.
            int resourceFailedCheckCount = Resource.RunSelfTest(out string resourceReportText);
            if (resourceFailedCheckCount == 0 && resourceReportText.Length > 0)
            {
                Debug.Log(resourceReportText);
            }
            else
            {
                Debug.LogError("LitCubeRenderPipeline: the resource self-test reported "
                    + resourceFailedCheckCount + " failed check(s). " + resourceReportText);
            }

            // The run itself is asked what it is. Application is the facade a game
            // reaches the window through, and the engine published the window it
            // opened, so this line reports the window the run was configured with
            // rather than a number the demo guessed.
            Debug.Log("LitCubeRenderPipeline: the application window is "
                + Application.WindowWidth + "x" + Application.WindowHeight
                + ", title '" + Application.WindowTitle + "'.");

            // The two WAYS TO BUILD AN INTERFACE are asked the same way. The
            // retained-mode tree is what the demo's own HUD uses; the immediate-mode
            // layer has no tree at all, so its self-test draws a frame's worth of
            // widgets into a scratch list and reads the list back - how many quads
            // each widget is made of, and which of the presses it was given become
            // clicks.
            int immediateUiFailedCheckCount = VspEngine.UI.IMGUI.IMGUIUtility.RunSelfTest(out string immediateUiReportText);
            if (immediateUiFailedCheckCount == 0 && immediateUiReportText.Length > 0)
            {
                Debug.Log(immediateUiReportText);
            }
            else
            {
                Debug.LogError("LitCubeRenderPipeline: the immediate-mode UI self-test reported "
                    + immediateUiFailedCheckCount + " failed check(s). " + immediateUiReportText);
            }

            // The frame clears to the colour the project parameters ask for; the
            // engine's frame driver reads it. Setting it once is enough - it is a
            // setting, not a command.
            RenderSettings.BackgroundColor = new Color(
                project.BackgroundColor.X, project.BackgroundColor.Y,
                project.BackgroundColor.Z, project.BackgroundColor.W);

            // THE SCENE'S SUN: a DirectionalLight component, which is what a scene
            // has to carry for its frames to be lit at all. The engine resolves the
            // scene's MAIN directional light into the frame's VspLighting block
            // (CONSTANT_BUFFER(Lighting)) once per frame, so each draw of the frame
            // is lit by the same light and this pipeline never hands one to a shader.
            if (!CreateSceneLight())
            {
                FailResourceCreation("the scene's directional light could not be created");
                return;
            }

            // How far from the camera shadows are drawn. It is the frame's, like the
            // light: the engine fits the light's box to it, so this is what decides
            // how much of the map's resolution reaches the geometry near the camera.
            RenderSettings.ShadowDistance = project.ShadowsEnabled ? project.ShadowDistance : 0.0f;

            CreateShadowsAndPostProcess();

            resourcesReady = true;
            Debug.LogInfo("LitCubeRenderPipeline: shader '" + shader.ShaderName + "' ready ("
                + shader.VariantCount + " variant(s), queue " + shader.RenderQueue + ").");
            Debug.LogInfo("LitCubeRenderPipeline: 3D scene ready (cube spins "
                + project.CubeSpinDegreesPerSecond + " deg/s; its DirectionalLight component shines along ("
                + project.LightDirection.X + ", " + project.LightDirection.Y + ", " + project.LightDirection.Z
                + ") at intensity " + FormatFloat(project.LightIntensity) + ").");
            Debug.LogInfo("LitCubeRenderPipeline: the frame's sky is the engine's (RenderSettings.Skybox is "
                + (RenderSettings.Skybox == null ? "the engine's default" : "a material the game replaced") + ").");
        }

        /// <summary>
        /// Builds the two things the frame runs BESIDE its own passes: the shadow map
        /// (an off-screen pass before the frame's) and the post-processing chain (a
        /// set of passes after it). Both are optional by construction - a failure in
        /// either is reported and the frame is drawn without it, because a shadow or
        /// a glow is not worth losing the picture over.
        /// </summary>
        private void CreateShadowsAndPostProcess()
        {
            if (project.ShadowsEnabled)
            {
                shadowRenderer = ShadowMapRenderer.Create(project.ShadowResolution);
                if (shadowRenderer == null)
                {
                    Debug.LogError("LitCubeRenderPipeline: the shadow map could not be created; "
                        + "the scene is drawn unshadowed.");
                }
                else
                {
                    // The CASTER is the engine's own shadow shader: its pass says
                    // LightMode = "ShadowCaster", so the renderer finds it by what it is
                    // FOR rather than by its index. The demo's shader has a caster pass
                    // too; using the engine's is what "the engine provides the shadow-map
                    // shader" means.
                    shadowCasterShader = Shader.Load(EngineShadowShaderName);
                    if (shadowCasterShader == null || !shadowCasterShader.IsValid)
                    {
                        Debug.LogError("LitCubeRenderPipeline: the engine's shadow shader '"
                            + EngineShadowShaderName + "' could not be loaded; the scene is drawn unshadowed.");
                        shadowRenderer.Dispose();
                        shadowRenderer = null;
                    }
                    else
                    {
                        Debug.Log("LitCubeRenderPipeline: shadows are on (map "
                            + project.ShadowResolution + "x" + project.ShadowResolution + ", distance "
                            + project.ShadowDistance + " world unit(s)).");
                    }
                }
            }

            if (!project.BloomEnabled)
            {
                return;
            }

            bloomEffect = BloomEffect.Create();
            if (bloomEffect == null)
            {
                // The reason is in the log from the effect itself.
                return;
            }

            bloomEffect.Threshold = project.BloomThreshold;
            bloomEffect.Knee = project.BloomKnee;
            bloomEffect.Intensity = project.BloomIntensity;

            postProcessStack = new PostProcessStack();
            postProcessStack.Add(bloomEffect);

            Debug.Log("LitCubeRenderPipeline: post-processing is on (bloom threshold "
                + project.BloomThreshold + ", knee " + project.BloomKnee
                + ", intensity " + project.BloomIntensity + ").");
        }

        private bool CreateMeshes()
        {
            cubeMesh = DemoMesh.CreateUnitCube(project.CubeColor);
            groundMesh = DemoMesh.CreateGroundPlane(project.GroundHalfExtent, project.GroundColor);

            cubeVertexBuffer = new VertexBuffer((uint)(cubeMesh.Vertices.Length * DemoVertex.Stride));
            cubeIndexBuffer = new IndexBuffer((uint)cubeMesh.Indices.Length);
            groundVertexBuffer = new VertexBuffer((uint)(groundMesh.Vertices.Length * DemoVertex.Stride));
            groundIndexBuffer = new IndexBuffer((uint)groundMesh.Indices.Length);

            if (!cubeVertexBuffer.IsValid || !cubeIndexBuffer.IsValid ||
                !groundVertexBuffer.IsValid || !groundIndexBuffer.IsValid)
            {
                FailResourceCreation("the demo mesh buffers could not be allocated");
                return false;
            }

            if (!cubeVertexBuffer.Update<DemoVertex>(cubeMesh.Vertices) ||
                !cubeIndexBuffer.Update(cubeMesh.Indices) ||
                !groundVertexBuffer.Update<DemoVertex>(groundMesh.Vertices) ||
                !groundIndexBuffer.Update(groundMesh.Indices))
            {
                FailResourceCreation("the demo mesh buffers could not be filled");
                return false;
            }

            return CreateGround();
        }

        /// <summary>
        /// Gives the ground plate a game object and a MESH COLLIDER.
        ///
        /// The collider is built from the very vertices and indices the plate is
        /// drawn with, so what the simulation collides with IS the surface on
        /// screen - there is no second, hand-written description of the same
        /// shape that could drift away from the first one. The object sits at
        /// GroundSurfaceHeight, which is where the plate's surface therefore is
        /// and where a body that lands on it comes to rest.
        /// </summary>
        private bool CreateGround()
        {
            if (groundMesh == null)
            {
                return true;
            }

            groundObject = GameObject.Create("DemoGround");
            if (groundObject == null)
            {
                FailResourceCreation("the ground object could not be created");
                return false;
            }
            groundObject.Transform.Position = new Vector3(0.0f, project.GroundSurfaceHeight, 0.0f);

            groundCollider = MeshCollider.Create(groundObject);
            if (groundCollider == null)
            {
                FailResourceCreation("the ground mesh collider could not be created");
                return false;
            }

            Vector3[] meshVertices = new Vector3[groundMesh.Vertices.Length];
            for (int vertexIndex = 0; vertexIndex < groundMesh.Vertices.Length; ++vertexIndex)
            {
                meshVertices[vertexIndex] = groundMesh.Vertices[vertexIndex].Position;
            }

            if (!groundCollider.SetMesh(meshVertices, groundMesh.Indices))
            {
                FailResourceCreation("the ground mesh collider refused its mesh");
                return false;
            }

            // A floor does not store energy: a body that lands on it keeps the
            // bounce its own collider asks for and no more.
            groundCollider.Restitution = project.GroundRestitution;
            groundCollider.Friction = project.GroundFriction;

            // THE GROUND'S GEOMETRY, IN THE ENGINE'S OWN TERMS, for the same reason the
            // cube carries its own: the frame's DRAW LIST is built from components, and a
            // plate whose shape nothing can read is a plate only this demo can draw.
            MeshFilter? meshFilter = MeshFilter.Create(groundObject);
            if (meshFilter == null)
            {
                Debug.LogError("LitCubeRenderPipeline: the ground's mesh filter could not be created, so the "
                    + "object's geometry is not readable from the scene.");
            }
            else
            {
                meshFilter.Mesh = Mesh.CreatePlane(
                    project.GroundHalfExtent * 2.0f, project.GroundHalfExtent * 2.0f, 1u, 1u);
            }

            if (MeshRenderer.Create(groundObject) == null)
            {
                Debug.LogError("LitCubeRenderPipeline: the ground's mesh renderer could not be created, so "
                    + "nothing that draws the scene's components can draw the ground.");
            }

            Debug.LogInfo("LitCubeRenderPipeline: ground ready (mesh collider with "
                + groundCollider.TriangleCount + " triangle(s) at y "
                + FormatFloat(project.GroundSurfaceHeight) + ").");
            return true;
        }

        /// <summary>
        /// Creates the camera the frame renders from and hands it to the
        /// third-person rig, which is what makes it FOLLOW the cube: the script
        /// reports where the cube is and how the pointer moved, the rig turns that
        /// into a place and an orientation that always keeps the cube centred.
        /// </summary>
        private bool CreateCamera()
        {
            cameraObject = GameObject.Create("DemoCamera");
            if (cameraObject == null)
            {
                FailResourceCreation("the demo camera object could not be created");
                return false;
            }

            camera = Camera.Create(cameraObject);
            if (camera == null)
            {
                FailResourceCreation("the demo camera could not be created");
                return false;
            }

            camera.ProjectionMode = CameraProjectionMode.Perspective;
            camera.FieldOfView = project.CameraFieldOfView;
            camera.NearClipPlane = project.CameraNearClipPlane;
            camera.FarClipPlane = project.CameraFarClipPlane;

            cameraRig = ThirdPersonCameraRig.Attach(cameraObject, camera);
            ThirdPersonCameraRig.ApplyProjectParameters(project);
            cameraRig.Update(0.0f);
            return true;
        }

        /// <summary>
        /// Gives the scene its SUN: an object with a <see cref="DirectionalLight"/>
        /// component, aimed along the direction the project parameters name and made
        /// the scene's main light.
        ///
        /// WHY IT IS THE SCENE'S AND NOT THE PIPELINE'S. A frame's light is resolved
        /// by the engine from the scene's main directional light, so the light is a
        /// COMPONENT of the scene like a camera is - it survives a pipeline change, a
        /// saved scene keeps it, and a scene that has none is drawn unlit. The demo
        /// creates it once, here, and the engine does the rest every frame.
        /// </summary>
        private bool CreateSceneLight()
        {
            if (sunLight != null)
            {
                return true;
            }

            sunObject = GameObject.Create("Sun");
            if (sunObject == null)
            {
                FailResourceCreation("the sun object could not be created");
                return false;
            }

            sunLight = DirectionalLight.Create(sunObject);
            if (sunLight == null)
            {
                FailResourceCreation("the DirectionalLight component could not be created");
                return false;
            }

            // The light TRAVELS along the direction the project names and is not
            // aimed by the object's rotation, so the parameters are the whole of
            // where the sun points.
            sunLight.UseTransformRotation = false;
            sunLight.Direction = project.LightDirection;
            sunLight.Intensity = project.LightIntensity;
            sunLight.Color = new VspEngine.Rendering.Color(1.0f, 1.0f, 1.0f);

            // ONE SUN: the scene's main light is the one the engine resolves every
            // frame. The first light of a scene becomes the main one by itself; this
            // says so as well, so the line is true even in a scene that already had
            // another light.
            sunLight.IsMain = true;

            Vector3 worldDirection = sunLight.Direction;
            Debug.Log("LitCubeRenderPipeline: the scene's DirectionalLight is ready on '" + sunObject.Name
                + "' (it travels along (" + FormatVector(worldDirection) + "), is not aimed by the object's rotation"
                + " and is the scene's main light, so every draw of the frame is lit by it without distance"
                + " attenuation).");
            return true;
        }

        private bool CreateInterface()
        {
            hud = new DemoHud();
            hud.SpinToggleRequested += OnSpinToggleRequested;
            hud.ResetRequested += OnResetRequested;
            hud.CameraResetRequested += OnCameraResetRequested;

            // The ENGINE draws the interface of every frame (it is a property of the
            // frame, like the sky), so all the demo publishes is the canvas its own
            // live widgets live in. Nothing here creates a renderer, a pipeline or a
            // buffer: the engine's UiSystem owns them.
            UiSystem.ImmediateCanvas = hud.LiveCanvas;

            // The panel, its buttons and its title are not built in code: they are
            // the JSON layout Assembly/Assets/Resource/Ui/DemoHud.yaml, which the engine reads and
            // lays out. This HUD only binds its live values - and its button
            // reactions - onto the elements that layout names.
            if (!hud.LoadLayout())
            {
                // Not fatal to the frame: the live readout is still drawn, the
                // layout is not, and the reason is already in the log.
                Debug.LogError("LitCubeRenderPipeline: the demo's UI layout could not be loaded.");
            }
            return true;
        }

        // -----------------------------------------------------------------
        // Interface
        // -----------------------------------------------------------------

        private void UpdateInterface(int backbufferWidth, int backbufferHeight)
        {
            if (hud == null)
            {
                return;
            }

            // Where the live widgets sit in THIS frame's size. The engine updates
            // the canvases itself - with the pointer state of the frame - right
            // before it draws them.
            hud.UpdateFrame(backbufferWidth, backbufferHeight);

            // The status line is fed from the scene, not from the script: the
            // cube's world position is what the frame actually drew.
            Vector3 cubePosition = FindCubePosition();
            hud.ReportCubeState(cubePosition, CubeController.IsSpinningCounterClockwise);

            if (cameraRig != null)
            {
                hud.ReportCameraState(cameraRig.YawDegrees, cameraRig.PitchDegrees);
            }
        }

        /// <summary>World position of the first drawable the engine gathered, or the origin.</summary>
        private Vector3 FindCubePosition()
        {
            foreach (RenderDrawItem drawItem in frameDrawItems)
            {
                return drawItem.Position;
            }
            return Vector3.Zero;
        }

        private void OnSpinToggleRequested()
        {
            CubeController.ToggleSpinDirection();
        }

        private void OnResetRequested()
        {
            CubeController.RequestReset();
        }

        private void OnCameraResetRequested()
        {
            cameraRig?.ResetView();
        }

        // -----------------------------------------------------------------
        // Frame assembly (the render graph)
        // -----------------------------------------------------------------

        // The draw list of the frame being assembled; the graph's passes read it.
        private IReadOnlyList<RenderDrawItem> frameDrawItems = Array.Empty<RenderDrawItem>();

        private void BuildFrameGraph(int backbufferWidth, int backbufferHeight)
        {
            frameGraph.Reset();

            // The interface is NOT a pass of this graph: the engine draws it into
            // every frame it opens, on top of whatever the graph recorded (see
            // VspEngine.UI.UiSystem), which is why a game's graph describes the
            // scene and nothing else.

            frameGraph.AddPass("Ground")
                .SetKind(RenderGraphPassKind.Raster)
                .WriteBackBuffer()
                .SetExecute(DrawGroundPass)
                .Done();

            frameGraph.AddPass("Cube")
                .SetKind(RenderGraphPassKind.Raster)
                .WriteBackBuffer()
                .SetExecute(DrawCubePass)
                .Done();

            // A pass that exists but is switched off: the graph culls it, and
            // nothing about the frame changes. Switching it on is one line.
            frameGraph.AddPass("DiagnosticsOverlay")
                .SetKind(RenderGraphPassKind.Custom)
                .WriteBackBuffer()
                .SetEnabled(false)
                .SetExecute(DrawDiagnosticsOverlayPass)
                .Done();
        }

        private void DrawGroundPass(RenderGraphContext graphContext)
        {
            CommandBuffer commandBuffer = graphContext.CommandBuffer;
            commandBuffer.SetViewport(0.0f, 0.0f, graphContext.BackbufferWidth, graphContext.BackbufferHeight);
            commandBuffer.SetScissor(0, 0, (uint)graphContext.BackbufferWidth, (uint)graphContext.BackbufferHeight);

            // The plate is drawn with the SAME material variant the cube is, so it
            // RECEIVES the shadow the caster pass wrote: a plate that used the
            // unshadowed variant would be lit as if nothing were above it.
            int groundVariantIndex = (cubeMaterial != null) ? cubeMaterial.ResolveVariantIndex() : 0;

            GraphicsPipeline? pipeline = GetOrCreatePipeline(groundVariantIndex);
            if (pipeline == null || groundMesh == null)
            {
                return;
            }

            commandBuffer.BindPipeline(pipeline);
            commandBuffer.BindVertexBuffer(groundVertexBuffer!);
            commandBuffer.BindIndexBuffer(groundIndexBuffer!);

            // The plate is drawn from the transform of the object that carries its
            // mesh collider, so the surface on screen and the surface a body lands
            // on are the same surface by construction.
            Matrix4x4 groundMatrix = (groundObject != null)
                ? groundObject.Transform.LocalToWorldMatrix
                : Matrix4x4.CreateTranslation(0.0f, project.GroundSurfaceHeight, 0.0f);
            LitCubeDrawConstants drawConstants = BuildDrawConstants(groundMatrix);
            LitCubeMaterialConstants materialConstants = BuildMaterialConstants(new Vector4(1.0f, 1.0f, 1.0f, 1.0f));
            commandBuffer.SetDrawConstants(in drawConstants);
            commandBuffer.SetMaterialConstants(in materialConstants);
            commandBuffer.DrawIndexed((uint)groundMesh.Indices.Length);
        }

        private void DrawCubePass(RenderGraphContext graphContext)
        {
            CommandBuffer commandBuffer = graphContext.CommandBuffer;

            Material material = cubeMaterial!;
            GraphicsPipeline? pipeline = GetOrCreatePipeline(material.ResolveVariantIndex());
            if (pipeline == null || cubeMesh == null)
            {
                return;
            }

            commandBuffer.BindPipeline(pipeline);
            commandBuffer.BindVertexBuffer(cubeVertexBuffer!);
            commandBuffer.BindIndexBuffer(cubeIndexBuffer!);

            // Every drawable the engine gathered is one lit cube at its own world
            // matrix - the whole scene is one mesh and one pipeline.
            foreach (RenderDrawItem drawItem in frameDrawItems)
            {
                LitCubeDrawConstants drawConstants = BuildDrawConstants(drawItem.WorldMatrix);
                LitCubeMaterialConstants materialConstants = BuildMaterialConstants(Vector4.One);
                commandBuffer.SetDrawConstants(in drawConstants);
                commandBuffer.SetMaterialConstants(in materialConstants);
                commandBuffer.DrawIndexed((uint)cubeMesh.Indices.Length);
            }
        }

        /// <summary>
        /// A pass that is switched off. Its body is real code - it would draw a
        /// wireframe box around every drawable - and the graph removes it from the
        /// frame before anything is recorded, which is the point of a render
        /// graph: a pass costs nothing while it is off.
        /// </summary>
        private void DrawDiagnosticsOverlayPass(RenderGraphContext graphContext)
        {
            CommandBuffer commandBuffer = graphContext.CommandBuffer;
            GraphicsPipeline? pipeline = GetOrCreatePipeline(0);
            if (pipeline == null || cubeMesh == null)
            {
                return;
            }

            commandBuffer.BindPipeline(pipeline);
            commandBuffer.BindVertexBuffer(cubeVertexBuffer!);
            commandBuffer.BindIndexBuffer(cubeIndexBuffer!);
            foreach (RenderDrawItem drawItem in frameDrawItems)
            {
                LitCubeDrawConstants drawConstants = BuildDrawConstants(drawItem.WorldMatrix);
                LitCubeMaterialConstants materialConstants = BuildMaterialConstants(new Vector4(1.0f, 0.0f, 0.0f, 1.0f));
                commandBuffer.SetDrawConstants(in drawConstants);
                commandBuffer.SetMaterialConstants(in materialConstants);
                commandBuffer.DrawIndexed((uint)cubeMesh.Indices.Length);
            }
        }

        /// <summary>
        /// The per-draw constant block of one draw: where the mesh is and the colour
        /// the material says. The LIGHT is not here - it is the frame's, and the
        /// engine supplies it in the VspLighting block.
        /// </summary>
        private LitCubeDrawConstants BuildDrawConstants(Matrix4x4 worldMatrix)
        {
            LitCubeDrawConstants drawConstants = default;
            drawConstants.WorldMatrix = worldMatrix;
            drawConstants.AmbientColor = new Vector4(project.AmbientColor, 0.0f);
            return drawConstants;
        }

        /// <summary>
        /// The material block of one draw: what it is made of. It goes to the engine
        /// through SetMaterialConstants, which is what puts it in the draw's own slot
        /// of the frame's material buffer (the VspPerMaterial block).
        /// </summary>
        private static LitCubeMaterialConstants BuildMaterialConstants(Vector4 baseColor)
        {
            LitCubeMaterialConstants materialConstants = default;
            materialConstants.BaseColor = baseColor;
            return materialConstants;
        }

        // -----------------------------------------------------------------
        // Pipelines
        // -----------------------------------------------------------------

        /// <summary>
        /// The index of the pass a light mode names, and -1 when the variant has
        /// no such pass. A variant that cannot say which pass it draws with
        /// cannot be drawn: guessing one would bind a pipeline built from
        /// another pass's modules, which is exactly the kind of mismatch that
        /// looks like a shader bug from a distance.
        /// </summary>
        private int ResolvePassIndex(int variantIndex, string lightMode)
        {
            if (shader == null)
            {
                return -1;
            }

            int passIndex = shader.FindPassByLightMode(variantIndex, lightMode);
            if (passIndex >= 0)
            {
                return passIndex;
            }

            Debug.LogError("LitCubeRenderPipeline: shader '" + shader.ShaderName + "' variant "
                + variantIndex + " has no pass with LightMode = \"" + lightMode + "\".");
            return -1;
        }

        private GraphicsPipeline? GetOrCreatePipeline(int variantIndex)
        {
            if (shader == null)
            {
                return null;
            }
            if (pipelinesByVariant.TryGetValue(variantIndex, out GraphicsPipeline? cachedPipeline))
            {
                return cachedPipeline;
            }

            if (variantIndex < 0 || variantIndex >= shader.VariantCount)
            {
                variantIndex = 0;
            }

            // THE PASS IS CHOSEN BY WHAT IT IS FOR, not by its position: the
            // renderer draws the Forward pass of the variant the material
            // resolved to, so the module has to come from THAT pass. Reading
            // "the first pass" instead is how a draw ends up with a pipeline that
            // does not match the variant it asked for.
            int passIndex = ResolvePassIndex(variantIndex, ForwardLightMode);
            if (passIndex < 0)
            {
                return null;
            }

            ShaderModule? vertexShader = CreateStageShader(shader, variantIndex, passIndex, ShaderStage.Vertex);
            ShaderModule? fragmentShader = CreateStageShader(shader, variantIndex, passIndex, ShaderStage.Fragment);
            if (vertexShader == null || fragmentShader == null)
            {
                vertexShader?.Dispose();
                fragmentShader?.Dispose();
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
                    .SetVertexLayout(
                        DemoVertex.Stride,
                        new VertexAttribute(0, 3, 0),     // position
                        new VertexAttribute(1, 3, 12),    // normal
                        new VertexAttribute(2, 4, 24))    // vertex colour
                    .SetTopology(PrimitiveTopology.TriangleList)
                    .SetCullMode(CullMode.Back)          // a closed 3D shape culls its back faces
                    .SetDepthTest(true, true, CompareOperation.LessOrEqual)
                    .SetBlendEnabled(true);

                pipeline = builder.Build();
            }

            // The shader modules are baked into the pipeline, so they can go.
            vertexShader.Dispose();
            fragmentShader.Dispose();

            if (pipeline == null || !pipeline.IsValid)
            {
                Debug.LogError("LitCubeRenderPipeline: the pipeline of shader variant " + variantIndex + " could not be created.");
                return null;
            }

            pipelinesByVariant[variantIndex] = pipeline;
            return pipeline;
        }

        /// <summary>
        /// Reads one stage of one variant out of a loaded shader and hands it to
        /// the backend as a module. Every pipeline the demo builds - the cube's,
        /// the sky's - goes through here, so a module can only ever come from a
        /// compiled shader.
        /// </summary>
        private static ShaderModule? CreateStageShader(
            Shader sourceShader, int variantIndex, int passIndex, ShaderStage stage)
        {
            // The PASS-AWARE accessors: the variant picks the keyword states and
            // the pass picks the entry point, and a module only means anything
            // when both are named.
            int byteCount = sourceShader.GetPassStageSpirvSize(variantIndex, passIndex, stage);
            if (byteCount <= 0)
            {
                Debug.LogError("LitCubeRenderPipeline: shader '" + sourceShader.ShaderName
                    + "' variant " + variantIndex + " pass " + passIndex + " has no " + stage + " module.");
                return null;
            }

            byte[] spirvCode = new byte[byteCount];
            if (!sourceShader.CopyPassStageSpirv(variantIndex, passIndex, stage, spirvCode))
            {
                Debug.LogError("LitCubeRenderPipeline: the " + stage + " module of shader '" + sourceShader.ShaderName
                    + "' variant " + variantIndex + " pass " + passIndex + " could not be read.");
                return null;
            }

            ShaderModule compiledStageShader = new ShaderModule(
                stage, sourceShader.GetPassEntryPointName(variantIndex, passIndex, stage), spirvCode);
            if (!compiledStageShader.IsValid)
            {
                Debug.LogError("LitCubeRenderPipeline: the backend rejected the " + stage
                    + " module of shader '" + sourceShader.ShaderName + "' variant " + variantIndex
                    + " pass " + passIndex + ".");
                return null;
            }
            return compiledStageShader;
        }

        /// <summary>
        /// Formats a number for a log line with a fixed number of decimals and a
        /// point as the decimal separator, whatever locale the machine is set to:
        /// the acceptance run reads these lines.
        /// </summary>
        private static string FormatFloat(float value) =>
            value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Three numbers of a vector, as one log-friendly text.</summary>
        private static string FormatVector(Vector3 value) =>
            FormatFloat(value.X) + ", " + FormatFloat(value.Y) + ", " + FormatFloat(value.Z);

        private void FailResourceCreation(string reason)
        {
            if (!resourceCreationFailed)
            {
                resourceCreationFailed = true;
                Debug.LogError("LitCubeRenderPipeline: " + reason + "; frames fall back to a plain clear.");
            }
        }
    }
}
