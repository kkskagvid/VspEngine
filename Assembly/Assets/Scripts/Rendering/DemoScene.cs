using System;
using System.Collections.Generic;
using System.Numerics;
using Assembly.UI;
using VspEngine;
using VspEngine.Rendering;
using VspEngine.UI;

namespace Assembly.Rendering
{
    internal sealed class DemoScene : IDisposable
    {
        private readonly DemoProjectConfig project = DemoProjectConfig.Current;
        private DemoMesh? groundMesh;
        private GameObject? groundObject;
        private Material? groundSurface;

        internal static Material? CreateSurface(Vector4 color)
        {
            var shader = Shader.Load("Surface3D");
            if (shader == null) return null;
            var material = Material.Create(shader);
            material?.SetVector("_BaseColor", color);
            return material;
        }

        private MeshCollider? groundCollider;
        private GameObject? sunObject;
        private DirectionalLight? sunLight;
        private GameObject? cameraObject;
        private Camera? camera;
        private ThirdPersonCameraRig? cameraRig;
        private DemoHud? hud;
        private bool resourcesReady;
        private bool resourceCreationFailed;
        private bool hasReplacedSky;
        private IReadOnlyList<RenderDrawItem> frameDrawItems = Array.Empty<RenderDrawItem>();

        public void Update(ScriptableRenderContext context)
        {
            if (!resourcesReady && !resourceCreationFailed) Initialize();
            if (!resourcesReady) return;
            frameDrawItems = context.DrawItems;
            cameraRig?.SetTarget(FindCubePosition());
            cameraRig?.Update(Time.DeltaTime);
            UpdateInterface(context.BackbufferWidth, context.BackbufferHeight);
            ReplaceSkyMaterialWhenDue();
        }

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
                Debug.LogError("DemoScene: the replacing sky material could not be created.");
                return;
            }

            duskSky.SetVector(project.SkyZenithColorProperty, project.ReplacedSkyZenithColor);
            duskSky.SetVector(project.SkyHorizonColorProperty, project.ReplacedSkyHorizonColor);
            duskSky.SetVector(project.SkyGroundColorProperty, project.ReplacedSkyGroundColor);
            duskSky.SetVector(project.SkySunColorProperty, project.ReplacedSkySunColor);

            RenderSettings.Skybox = duskSky;

            Debug.Log("DemoScene: the sky was replaced at frame " + Time.FrameCount
                + " by putting a material of the game's in RenderSettings.Skybox.");
        }

        public void Dispose()
        {
            groundObject?.Destroy();
            groundSurface?.Destroy();
            sunObject?.Destroy();
            hud?.Dispose();
            UiSystem.ImmediateCanvas = null;
            ThirdPersonCameraRig.Detach();
            cameraObject?.Destroy();
        }

        private void Initialize()
        {
            groundMesh = DemoMesh.CreateGroundPlane(project.GroundHalfExtent, project.GroundColor);
            if (!CreateGround() || !CreateCamera() || !CreateInterface()) return;
            PhysicsSelfTest.Run();

            Mesh? generatedCube = Mesh.CreateCube(2.0f);
            if (generatedCube == null || !generatedCube.IsValid)
            {
                Debug.LogError("DemoScene: the engine's mesh generator returned no mesh.");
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
                    Debug.LogError("DemoScene: the generated cube is not what the mesh interface promises. " + meshReport);
                }
            }

            Debug.Log("DemoScene: the application window is "
                + Application.WindowWidth + "x" + Application.WindowHeight
                + ", title '" + Application.WindowTitle + "'.");

            RenderSettings.BackgroundColor = new Color(
                project.BackgroundColor.X, project.BackgroundColor.Y,
                project.BackgroundColor.Z, project.BackgroundColor.W);

            if (!CreateSceneLight())
            {
                FailResourceCreation("the scene's directional light could not be created");
                return;
            }

            resourcesReady = true;
            Debug.LogInfo("DemoScene: 3D scene ready (cube spins "
                + project.CubeSpinDegreesPerSecond + " deg/s; its DirectionalLight component shines along ("
                + project.LightDirection.X + ", " + project.LightDirection.Y + ", " + project.LightDirection.Z
                + ") at intensity " + FormatFloat(project.LightIntensity) + ").");
            Debug.LogInfo("DemoScene: the frame's sky is the engine's (RenderSettings.Skybox is "
                + (RenderSettings.Skybox == null ? "the engine's default" : "a material the game replaced") + ").");
        }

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

            groundCollider.Restitution = project.GroundRestitution;
            groundCollider.Friction = project.GroundFriction;

            MeshFilter? meshFilter = MeshFilter.Create(groundObject);
            if (meshFilter == null)
            {
                Debug.LogError("DemoScene: the ground's mesh filter could not be created, so the "
                    + "object's geometry is not readable from the scene.");
            }
            else
            {
                meshFilter.Mesh = Mesh.CreatePlane(
                    project.GroundHalfExtent * 2.0f, project.GroundHalfExtent * 2.0f, 1u, 1u);
            }

            var renderer = MeshRenderer.Create(groundObject);
            if (renderer == null)
            {
                Debug.LogError("DemoScene: the ground's mesh renderer could not be created, so "
                    + "nothing that draws the scene's components can draw the ground.");
            }

            else
            {
                groundSurface = CreateSurface(project.GroundColor);
                groundSurface?.SetFloat("_Metallic", 0);
                groundSurface?.SetFloat("_Roughness", 0.92f);
                renderer.Material = groundSurface;
            }
            Debug.LogInfo("DemoScene: ground ready (mesh collider with "
                + groundCollider.TriangleCount + " triangle(s) at y "
                + FormatFloat(project.GroundSurfaceHeight) + ").");
            return true;
        }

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

            camera.IsMain = true;
            camera.ProjectionMode = CameraProjectionMode.Perspective;
            camera.FieldOfView = project.CameraFieldOfView;
            camera.NearClipPlane = project.CameraNearClipPlane;
            camera.FarClipPlane = project.CameraFarClipPlane;

            cameraRig = ThirdPersonCameraRig.Attach(cameraObject, camera);
            ThirdPersonCameraRig.ApplyProjectParameters(project);
            cameraRig.Update(0.0f);
            return true;
        }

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

            sunLight.UseTransformRotation = false;
            sunLight.Direction = project.LightDirection;
            sunLight.Intensity = project.LightIntensity;
            sunLight.Color = new VspEngine.Rendering.Color(1.0f, 1.0f, 1.0f);

            sunLight.IsMain = true;

            Vector3 worldDirection = sunLight.Direction;
            Debug.Log("DemoScene: the scene's DirectionalLight is ready on '" + sunObject.Name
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

            UiSystem.ImmediateCanvas = hud.LiveCanvas;

            if (!hud.LoadLayout())
            {
                Debug.LogError("DemoScene: the demo's UI layout could not be loaded.");
            }
            return true;
        }

        private void UpdateInterface(int backbufferWidth, int backbufferHeight)
        {
            if (hud == null)
            {
                return;
            }

            hud.UpdateFrame(backbufferWidth, backbufferHeight);

            Vector3 cubePosition = FindCubePosition();
            hud.ReportCubeState(cubePosition, CubeController.IsSpinningCounterClockwise);

            if (cameraRig != null)
            {
                hud.ReportCameraState(cameraRig.YawDegrees, cameraRig.PitchDegrees);
            }
        }

        private Vector3 FindCubePosition()
        {
            foreach (RenderDrawItem drawItem in frameDrawItems)
            {
                if (drawItem.TransformHandle != groundObject?.Transform.NativeHandle) return drawItem.Position;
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
        private static string FormatFloat(float value) =>
            value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

        private static string FormatVector(Vector3 value) =>
            FormatFloat(value.X) + ", " + FormatFloat(value.Y) + ", " + FormatFloat(value.Z);

        private void FailResourceCreation(string reason)
        {
            if (!resourceCreationFailed)
            {
                resourceCreationFailed = true;
                Debug.LogError("DemoScene: " + reason + "; frames fall back to a plain clear.");
            }
        }
    }
}
