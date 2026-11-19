using System;
using System.Numerics;

using VspEngine;
using VspEngine.Serialization;

namespace Assembly
{
    /// <summary>
    /// The demo's PROJECT PARAMETERS, read from a YAML file.
    ///
    /// Nothing about the project is hardcoded: which shader it draws with, the
    /// material it starts from, the light, the ambient fill, the clear colour, the
    /// sky it replaces and when, the camera's opening view, the ground plate and
    /// the cube the script drives - every one of them is a value in
    /// <c>Config/DemoProject.yaml</c>, read through the ENGINE's own managed YAML
    /// reader (<see cref="VspEngine.Serialization.YamlReader"/>), so a project parameter is data a person can
    /// change without recompiling anything.
    ///
    /// A member that is missing or wrong keeps the built-in default and is
    /// reported, exactly like a UI layout: a half-written configuration file
    /// produces a running demo and a log line, never a crash and never a silent
    /// zero.
    ///
    /// The file is loaded ONCE, by <see cref="Load"/>, and the result is published
    /// as <see cref="Current"/>. A run that cannot read the file at all keeps the
    /// defaults and says so.
    /// </summary>
    public sealed class DemoProjectConfig
    {
        /// <summary>Where the parameters live, relative to the run directory.</summary>
        public const string DefaultFilePath = "Config\\DemoProject.yaml";

        /// <summary>What every parameter falls back to.</summary>
        public static readonly DemoProjectConfig Defaults = new DemoProjectConfig();

        /// <summary>The parameters of this run; the defaults until <see cref="Load"/> ran.</summary>
        public static DemoProjectConfig Current { get; private set; } = Defaults;

        // -------- Shading and the frame --------

        /// <summary>Name of the compiled 3D shader the scene is drawn with.</summary>
        public string SceneShaderName { get; private set; } = "LitCube";

        /// <summary>Material property that colours the scene.</summary>
        public string SceneBaseColorProperty { get; private set; } = "_BaseColor";

        /// <summary>Colour the scene is drawn with.</summary>
        public Vector4 SceneBaseColor { get; private set; } = Vector4.One;

        /// <summary>Material property the ambient fill is read from.</summary>
        public string SceneAmbientProperty { get; private set; } = "_Ambient";

        /// <summary>Ambient fill of the scene light.</summary>
        public Vector3 AmbientColor { get; private set; } = new Vector3(0.34f, 0.35f, 0.40f);

        /// <summary>Direction the directional light TRAVELS.</summary>
        public Vector3 LightDirection { get; private set; } = new Vector3(0.0f, -1.0f, 0.0f);

        /// <summary>Strength of that light.</summary>
        public float LightIntensity { get; private set; } = 1.0f;

        /// <summary>Background the frame clears to before the sky is painted over it.</summary>
        public Vector4 BackgroundColor { get; private set; } = new Vector4(0.05f, 0.06f, 0.09f, 1.0f);

        /// <summary>Colour every face of the demo cube is drawn with.</summary>
        public Vector4 CubeColor { get; private set; } = new Vector4(0.62f, 0.62f, 0.62f, 1.0f);

        /// <summary>Colour the demo's ground plate is drawn with.</summary>
        public Vector4 GroundColor { get; private set; } = new Vector4(0.30f, 0.33f, 0.38f, 1.0f);

        /// <summary>Frame at which the demo replaces the engine's sky, or 0 to never replace it.</summary>
        public long SkyReplaceFrame { get; private set; } = 400;

        /// <summary>Sky material property: the colour overhead.</summary>
        public string SkyZenithColorProperty { get; private set; } = "_ZenithColor";

        /// <summary>Sky material property: the colour at eye level.</summary>
        public string SkyHorizonColorProperty { get; private set; } = "_HorizonColor";

        /// <summary>Sky material property: the colour below the horizon.</summary>
        public string SkyGroundColorProperty { get; private set; } = "_GroundColor";

        /// <summary>Sky material property: the colour of the sun.</summary>
        public string SkySunColorProperty { get; private set; } = "_SunColor";

        /// <summary>The dusk the demo replaces the engine's sky with: colour overhead.</summary>
        public Vector4 ReplacedSkyZenithColor { get; private set; } = new Vector4(0.24f, 0.16f, 0.38f, 1.0f);

        /// <summary>The dusk: colour at eye level.</summary>
        public Vector4 ReplacedSkyHorizonColor { get; private set; } = new Vector4(0.95f, 0.52f, 0.28f, 1.0f);

        /// <summary>The dusk: colour below the horizon.</summary>
        public Vector4 ReplacedSkyGroundColor { get; private set; } = new Vector4(0.30f, 0.19f, 0.22f, 1.0f);

        /// <summary>The dusk: colour of the sun.</summary>
        public Vector4 ReplacedSkySunColor { get; private set; } = new Vector4(1.0f, 0.78f, 0.45f, 1.0f);

        /// <summary>Container name of the engine's shadow-caster shader the pipeline loads.</summary>
        public string EngineShadowShaderName { get; private set; } = "ShadowMap";

        /// <summary>LightMode of the pass a lit draw is rendered with.</summary>
        public string ForwardLightMode { get; private set; } = "Forward";

        /// <summary>Shader keyword the game's lit shader uses for its shadow branch.</summary>
        public string ShadowKeyword { get; private set; } = "_SHADOWS_ENABLED";

        // -------- The world --------

        /// <summary>Half extent of the ground plate, in world units.</summary>
        public float GroundHalfExtent { get; private set; } = 8.0f;

        /// <summary>Height of the plate's TOP surface, where a body comes to rest.</summary>
        public float GroundSurfaceHeight { get; private set; } = -0.5f;

        /// <summary>How strongly the plate resists sliding.</summary>
        public float GroundFriction { get; private set; } = 0.5f;

        /// <summary>How much of a landing speed the plate gives back (a floor stores nothing).</summary>
        public float GroundRestitution { get; private set; } = 0.0f;

        /// <summary>Field of view of the demo camera, in degrees.</summary>
        public float CameraFieldOfView { get; private set; } = 55.0f;

        /// <summary>Near clip plane of the demo camera.</summary>
        public float CameraNearClipPlane { get; private set; } = 0.1f;

        /// <summary>Far clip plane of the demo camera.</summary>
        public float CameraFarClipPlane { get; private set; } = 200.0f;

        // -------- Shadows --------

        /// <summary>True when the demo casts and receives a shadow.</summary>
        public bool ShadowsEnabled { get; private set; } = true;

        /// <summary>Edge of the shadow map, in pixels.</summary>
        public int ShadowResolution { get; private set; } = 1024;

        /// <summary>
        /// How far from the camera a shadow is drawn, in world units. It is what the
        /// light's box is fitted to, so it is what decides how sharp the shadow is:
        /// a 1024-texel map fitted to a 48-unit box spends one texel on 0.047 units.
        /// </summary>
        public float ShadowDistance { get; private set; } = 24.0f;

        // -------- Post-processing --------

        /// <summary>True when the demo runs the bloom effect.</summary>
        public bool BloomEnabled { get; private set; } = true;

        /// <summary>How bright a pixel has to be before it glows.</summary>
        public float BloomThreshold { get; private set; } = 0.62f;

        /// <summary>How softly that threshold is crossed.</summary>
        public float BloomKnee { get; private set; } = 0.30f;

        /// <summary>How much of the glow is added back.</summary>
        public float BloomIntensity { get; private set; } = 0.75f;

        // -------- The camera rig --------

        /// <summary>Pitch the orbit opens with, in degrees (negative looks down).</summary>
        public float CameraRigStartPitchDegrees { get; private set; } = -45.0f;

        /// <summary>Distance the orbit opens with, in world units.</summary>
        public float CameraRigStartDistance { get; private set; } = 6.5f;

        /// <summary>Degrees one pixel of mouse movement turns.</summary>
        public float CameraRigMouseSensitivityDegreesPerPixel { get; private set; } = 0.15f;

        /// <summary>Closest the wheel can bring the camera.</summary>
        public float CameraRigMinimumDistance { get; private set; } = 2.5f;

        /// <summary>Furthest the wheel can take the camera.</summary>
        public float CameraRigMaximumDistance { get; private set; } = 20.0f;

        /// <summary>How far in front of a surface the camera is kept.</summary>
        public float CameraRigCollisionPadding { get; private set; } = 0.35f;

        /// <summary>Closest the camera comes to its target when something is in the way.</summary>
        public float CameraRigMinimumCollisionDistance { get; private set; } = 1.2f;

        /// <summary>How far the orbit may look down, in degrees.</summary>
        public float CameraRigMinimumPitchDegrees { get; private set; } = -89.0f;

        /// <summary>How far the orbit may look up, in degrees.</summary>
        public float CameraRigMaximumPitchDegrees { get; private set; } = 89.0f;

        // -------- The cube the script drives --------

        /// <summary>How fast the cube moves over the ground, in world units per second.</summary>
        public float CubeMoveSpeed { get; private set; } = 2.4f;

        /// <summary>Degrees the cube turns about Y per second.</summary>
        public float CubeSpinDegreesPerSecond { get; private set; } = 65.0f;

        /// <summary>Height the cube is dropped from.</summary>
        public float CubeDropHeight { get; private set; } = 3.0f;

        /// <summary>Edge of the cube and of its box collider.</summary>
        public float CubeSize { get; private set; } = 1.0f;

        /// <summary>Mass of the cube.</summary>
        public float CubeMass { get; private set; } = 1.0f;

        /// <summary>How much of the landing speed the cube gives back.</summary>
        public float CubeRestitution { get; private set; } = 0.4f;

        /// <summary>How strongly the cube resists sliding.</summary>
        public float CubeFriction { get; private set; } = 0.35f;

        /// <summary>True when the cube opens spinning counter-clockwise about +Y.</summary>
        public bool CubeSpinsCounterClockwise { get; private set; }

        /// <summary>Seconds of engine time between two state lines.</summary>
        public float CubeStateLineIntervalSeconds { get; private set; } = 0.5f;

        /// <summary>Vertical speed that counts as an impact and as a bounce.</summary>
        public float CubeBounceDetectionSpeed { get; private set; } = 0.75f;

        // -------- The HUD --------
        // The demo's interface is DATA: the layout document's file name and the
        // live canvas' panel/font sizes are the project's, not literals in
        // DemoHud.cs.

        /// <summary>Layout document the demo ships (resolved against the engine's Ui directory).</summary>
        public string HudLayoutFileName { get; private set; } = "DemoHud.yaml";

        /// <summary>Width of the panel the YAML layout draws.</summary>
        public float HudPanelWidth { get; private set; } = 330.0f;

        /// <summary>Air between the panel and the window edge.</summary>
        public float HudPanelMargin { get; private set; } = 18.0f;

        /// <summary>Default type size of the live canvas.</summary>
        public float HudDefaultTextPixelSize { get; private set; } = 18.0f;

        /// <summary>Type size of the status line.</summary>
        public float HudStatusPixelSize { get; private set; } = 16.0f;

        /// <summary>Inner inset of the status line inside the panel.</summary>
        public float HudStatusInset { get; private set; } = 16.0f;

        /// <summary>Vertical offset of the status line from the panel's top edge.</summary>
        public float HudStatusTopOffset { get; private set; } = 46.0f;

        /// <summary>Height of the status line.</summary>
        public float HudStatusHeight { get; private set; } = 22.0f;

        /// <summary>Type size of the camera hint line.</summary>
        public float HudHintPixelSize { get; private set; } = 15.0f;

        /// <summary>Horizontal inset of the camera hint.</summary>
        public float HudHintInset { get; private set; } = 20.0f;

        /// <summary>Distance of the hint's bottom edge from the window bottom.</summary>
        public float HudHintBottomOffset { get; private set; } = 40.0f;

        /// <summary>Height of the hint line.</summary>
        public float HudHintHeight { get; private set; } = 24.0f;

        /// <summary>Side of the square pointer marker.</summary>
        public float HudPointerMarkerSize { get; private set; } = 12.0f;

        // -------- Input bindings --------
        // The KEYS are the project's input map, not literals in the script: a
        // project re-binds them by naming another KeyCode in this file.

        /// <summary>Key that moves the cube away from the camera.</summary>
        public string InputForwardKey { get; private set; } = "W";

        /// <summary>Key that moves the cube towards the camera.</summary>
        public string InputBackKey { get; private set; } = "S";

        /// <summary>Key that strafes the cube left.</summary>
        public string InputLeftKey { get; private set; } = "A";

        /// <summary>Key that strafes the cube right.</summary>
        public string InputRightKey { get; private set; } = "D";

        /// <summary>Key that flips the spin direction.</summary>
        public string InputSpinKey { get; private set; } = "T";

        /// <summary>Key that drops the cube again.</summary>
        public string InputResetKey { get; private set; } = "R";

        /// <summary>Key that shows/hides the pointer.</summary>
        public string InputCursorToggleKey { get; private set; } = "LeftAlt";

        /// <summary>
        /// Reads the project parameters. A file that cannot be read leaves
        /// <see cref="Current"/> at the defaults and the reason is in the log, so a
        /// missing configuration is a reported fallback rather than a broken run.
        /// </summary>
        public static void Load(string filePath)
        {
            // THE DOCUMENT IS THE REPOSITORY'S YAML SUBSET, parsed by the managed
            // reader so a malformed parameter is reported with its LINE NUMBER.
            string documentText;
            try
            {
                documentText = System.IO.File.ReadAllText(filePath);
            }
            catch (Exception exception)
            {
                Debug.LogError("DemoProjectConfig: the project parameters '" + filePath
                    + "' could not be read (" + exception.Message
                    + "); every value falls back to its built-in default.");
                Current = Defaults;
                return;
            }

            if (!YamlReader.TryParse(documentText, out YamlValue root, out string yamlError) || !root.IsMapping)
            {
                Debug.LogError("DemoProjectConfig: the project parameters '" + filePath
                    + "' are not valid YAML (" + yamlError
                    + "); every value falls back to its built-in default.");
                Current = Defaults;
                return;
            }

            DemoProjectConfig config = new DemoProjectConfig();
            int mismatchedMemberCount = 0;

            // -------- Shading and the frame --------
            YamlValue? shading = root.GetMember("shading");
            config.SceneShaderName = ReadString(shading, "sceneShader", config.SceneShaderName, ref mismatchedMemberCount);
            config.SceneBaseColorProperty = ReadString(shading, "sceneBaseColorProperty", config.SceneBaseColorProperty, ref mismatchedMemberCount);
            config.SceneBaseColor = ReadVector(shading, "sceneBaseColor", config.SceneBaseColor, ref mismatchedMemberCount);
            config.SceneAmbientProperty = ReadString(shading, "sceneAmbientProperty", config.SceneAmbientProperty, ref mismatchedMemberCount);
            config.AmbientColor = ReadVector3(shading, "ambientColor", config.AmbientColor, ref mismatchedMemberCount);
            config.LightDirection = ReadVector3(shading, "lightDirection", config.LightDirection, ref mismatchedMemberCount);
            config.LightIntensity = ReadFloat(shading, "lightIntensity", config.LightIntensity, ref mismatchedMemberCount);
            config.BackgroundColor = ReadVector(shading, "backgroundColor", config.BackgroundColor, ref mismatchedMemberCount);
            config.CubeColor = ReadVector(shading, "cubeColor", config.CubeColor, ref mismatchedMemberCount);
            config.GroundColor = ReadVector(shading, "groundColor", config.GroundColor, ref mismatchedMemberCount);
            config.EngineShadowShaderName = ReadString(shading, "engineShadowShader", config.EngineShadowShaderName, ref mismatchedMemberCount);
            config.ForwardLightMode = ReadString(shading, "forwardLightMode", config.ForwardLightMode, ref mismatchedMemberCount);
            config.ShadowKeyword = ReadString(shading, "shadowKeyword", config.ShadowKeyword, ref mismatchedMemberCount);

            YamlValue? sky = root.GetMember("sky");
            config.SkyReplaceFrame = ReadLong(sky, "replaceAtFrame", config.SkyReplaceFrame, ref mismatchedMemberCount);
            config.SkyZenithColorProperty = ReadString(sky, "zenithColorProperty", config.SkyZenithColorProperty, ref mismatchedMemberCount);
            config.SkyHorizonColorProperty = ReadString(sky, "horizonColorProperty", config.SkyHorizonColorProperty, ref mismatchedMemberCount);
            config.SkyGroundColorProperty = ReadString(sky, "groundColorProperty", config.SkyGroundColorProperty, ref mismatchedMemberCount);
            config.SkySunColorProperty = ReadString(sky, "sunColorProperty", config.SkySunColorProperty, ref mismatchedMemberCount);
            config.ReplacedSkyZenithColor = ReadVector(sky, "replacementZenithColor", config.ReplacedSkyZenithColor, ref mismatchedMemberCount);
            config.ReplacedSkyHorizonColor = ReadVector(sky, "replacementHorizonColor", config.ReplacedSkyHorizonColor, ref mismatchedMemberCount);
            config.ReplacedSkyGroundColor = ReadVector(sky, "replacementGroundColor", config.ReplacedSkyGroundColor, ref mismatchedMemberCount);
            config.ReplacedSkySunColor = ReadVector(sky, "replacementSunColor", config.ReplacedSkySunColor, ref mismatchedMemberCount);

            // -------- The world --------
            YamlValue? world = root.GetMember("world");
            config.GroundHalfExtent = ReadFloat(world, "groundHalfExtent", config.GroundHalfExtent, ref mismatchedMemberCount);
            config.GroundSurfaceHeight = ReadFloat(world, "groundSurfaceHeight", config.GroundSurfaceHeight, ref mismatchedMemberCount);
            config.GroundFriction = ReadFloat(world, "groundFriction", config.GroundFriction, ref mismatchedMemberCount);
            config.GroundRestitution = ReadFloat(world, "groundRestitution", config.GroundRestitution, ref mismatchedMemberCount);
            config.CameraFieldOfView = ReadFloat(world, "cameraFieldOfView", config.CameraFieldOfView, ref mismatchedMemberCount);
            config.CameraNearClipPlane = ReadFloat(world, "cameraNearClipPlane", config.CameraNearClipPlane, ref mismatchedMemberCount);
            config.CameraFarClipPlane = ReadFloat(world, "cameraFarClipPlane", config.CameraFarClipPlane, ref mismatchedMemberCount);

            // -------- Shadows and post-processing --------
            YamlValue? shadows = root.GetMember("shadows");
            config.ShadowsEnabled = ReadBool(shadows, "enabled", config.ShadowsEnabled, ref mismatchedMemberCount);
            config.ShadowResolution = ReadIntMember(shadows, "resolution", config.ShadowResolution, ref mismatchedMemberCount);
            config.ShadowDistance = ReadFloat(shadows, "distance", config.ShadowDistance, ref mismatchedMemberCount);

            YamlValue? postProcess = root.GetMember("postProcess");
            config.BloomEnabled = ReadBool(postProcess, "bloom", config.BloomEnabled, ref mismatchedMemberCount);
            config.BloomThreshold = ReadFloat(postProcess, "bloomThreshold", config.BloomThreshold, ref mismatchedMemberCount);
            config.BloomKnee = ReadFloat(postProcess, "bloomKnee", config.BloomKnee, ref mismatchedMemberCount);
            config.BloomIntensity = ReadFloat(postProcess, "bloomIntensity", config.BloomIntensity, ref mismatchedMemberCount);

            YamlValue? cameraRig = root.GetMember("cameraRig");
            config.CameraRigStartPitchDegrees = ReadFloat(cameraRig, "startPitchDegrees", config.CameraRigStartPitchDegrees, ref mismatchedMemberCount);
            config.CameraRigStartDistance = ReadFloat(cameraRig, "startDistance", config.CameraRigStartDistance, ref mismatchedMemberCount);
            config.CameraRigMouseSensitivityDegreesPerPixel = ReadFloat(cameraRig, "mouseSensitivityDegreesPerPixel", config.CameraRigMouseSensitivityDegreesPerPixel, ref mismatchedMemberCount);
            config.CameraRigMinimumDistance = ReadFloat(cameraRig, "minimumDistance", config.CameraRigMinimumDistance, ref mismatchedMemberCount);
            config.CameraRigMaximumDistance = ReadFloat(cameraRig, "maximumDistance", config.CameraRigMaximumDistance, ref mismatchedMemberCount);
            config.CameraRigCollisionPadding = ReadFloat(cameraRig, "collisionPadding", config.CameraRigCollisionPadding, ref mismatchedMemberCount);
            config.CameraRigMinimumCollisionDistance = ReadFloat(cameraRig, "minimumCollisionDistance", config.CameraRigMinimumCollisionDistance, ref mismatchedMemberCount);
            config.CameraRigMinimumPitchDegrees = ReadFloat(cameraRig, "minimumPitchDegrees", config.CameraRigMinimumPitchDegrees, ref mismatchedMemberCount);
            config.CameraRigMaximumPitchDegrees = ReadFloat(cameraRig, "maximumPitchDegrees", config.CameraRigMaximumPitchDegrees, ref mismatchedMemberCount);

            // -------- The cube --------
            YamlValue? cube = root.GetMember("cube");
            config.CubeMoveSpeed = ReadFloat(cube, "moveSpeed", config.CubeMoveSpeed, ref mismatchedMemberCount);
            config.CubeSpinDegreesPerSecond = ReadFloat(cube, "spinDegreesPerSecond", config.CubeSpinDegreesPerSecond, ref mismatchedMemberCount);
            config.CubeDropHeight = ReadFloat(cube, "dropHeight", config.CubeDropHeight, ref mismatchedMemberCount);
            config.CubeSize = ReadFloat(cube, "size", config.CubeSize, ref mismatchedMemberCount);
            config.CubeMass = ReadFloat(cube, "mass", config.CubeMass, ref mismatchedMemberCount);
            config.CubeRestitution = ReadFloat(cube, "restitution", config.CubeRestitution, ref mismatchedMemberCount);
            config.CubeFriction = ReadFloat(cube, "friction", config.CubeFriction, ref mismatchedMemberCount);
            config.CubeSpinsCounterClockwise = ReadBool(cube, "spinsCounterClockwise", config.CubeSpinsCounterClockwise, ref mismatchedMemberCount);
            config.CubeStateLineIntervalSeconds = ReadFloat(cube, "stateLineIntervalSeconds", config.CubeStateLineIntervalSeconds, ref mismatchedMemberCount);
            config.CubeBounceDetectionSpeed = ReadFloat(cube, "bounceDetectionSpeed", config.CubeBounceDetectionSpeed, ref mismatchedMemberCount);

            // -------- The interface --------
            YamlValue? input = root.GetMember("input");
            config.InputForwardKey = ReadString(input, "forwardKey", config.InputForwardKey, ref mismatchedMemberCount);
            config.InputBackKey = ReadString(input, "backKey", config.InputBackKey, ref mismatchedMemberCount);
            config.InputLeftKey = ReadString(input, "leftKey", config.InputLeftKey, ref mismatchedMemberCount);
            config.InputRightKey = ReadString(input, "rightKey", config.InputRightKey, ref mismatchedMemberCount);
            config.InputSpinKey = ReadString(input, "spinKey", config.InputSpinKey, ref mismatchedMemberCount);
            config.InputResetKey = ReadString(input, "resetKey", config.InputResetKey, ref mismatchedMemberCount);
            config.InputCursorToggleKey = ReadString(input, "cursorToggleKey", config.InputCursorToggleKey, ref mismatchedMemberCount);

            // -------- The interface --------
            YamlValue? hud = root.GetMember("hud");
            config.HudLayoutFileName = ReadString(hud, "layoutFileName", config.HudLayoutFileName, ref mismatchedMemberCount);
            config.HudPanelWidth = ReadFloat(hud, "panelWidth", config.HudPanelWidth, ref mismatchedMemberCount);
            config.HudPanelMargin = ReadFloat(hud, "panelMargin", config.HudPanelMargin, ref mismatchedMemberCount);
            config.HudDefaultTextPixelSize = ReadFloat(hud, "defaultTextPixelSize", config.HudDefaultTextPixelSize, ref mismatchedMemberCount);
            config.HudStatusPixelSize = ReadFloat(hud, "statusPixelSize", config.HudStatusPixelSize, ref mismatchedMemberCount);
            config.HudStatusInset = ReadFloat(hud, "statusInset", config.HudStatusInset, ref mismatchedMemberCount);
            config.HudStatusTopOffset = ReadFloat(hud, "statusTopOffset", config.HudStatusTopOffset, ref mismatchedMemberCount);
            config.HudStatusHeight = ReadFloat(hud, "statusHeight", config.HudStatusHeight, ref mismatchedMemberCount);
            config.HudHintPixelSize = ReadFloat(hud, "hintPixelSize", config.HudHintPixelSize, ref mismatchedMemberCount);
            config.HudHintInset = ReadFloat(hud, "hintInset", config.HudHintInset, ref mismatchedMemberCount);
            config.HudHintBottomOffset = ReadFloat(hud, "hintBottomOffset", config.HudHintBottomOffset, ref mismatchedMemberCount);
            config.HudHintHeight = ReadFloat(hud, "hintHeight", config.HudHintHeight, ref mismatchedMemberCount);
            config.HudPointerMarkerSize = ReadFloat(hud, "pointerMarkerSize", config.HudPointerMarkerSize, ref mismatchedMemberCount);

            Current = config;

            if (mismatchedMemberCount > 0)
            {
                Debug.LogWarning("DemoProjectConfig: " + mismatchedMemberCount + " member(s) of '" + filePath
                    + "' are missing or are not of the type they should be; those keep their built-in default.");
            }

            Debug.Log("DemoProjectConfig: project parameters loaded from '" + filePath
                + "' (shader '" + config.SceneShaderName + "', ground " + Format(config.GroundHalfExtent)
                + " half extent at y " + Format(config.GroundSurfaceHeight)
                + ", cube dropped from " + Format(config.CubeDropHeight) + " at "
                + Format(config.CubeSpinDegreesPerSecond) + " deg/s).");
        }

        // -----------------------------------------------------------------
        // Reading one member, with the fallback the caller keeps
        // -----------------------------------------------------------------
        // A member that is missing, that is not of the type the parameter needs,
        // or that sits under a group that is not an object at all, keeps the
        // built-in default and is counted - so one line of the log says how much of
        // the file was usable.

        private static float ReadFloat(YamlValue? parent, string memberName, float fallback, ref int mismatchedMemberCount)
        {
            YamlValue? member = GetMember(parent, memberName);
            if (member == null || !member.TryGetNumber(out float value))
            {
                ++mismatchedMemberCount;
                return fallback;
            }
            return value;
        }

        private static int ReadIntMember(YamlValue? parent, string memberName, int fallback, ref int mismatchedMemberCount)
        {
            YamlValue? member = GetMember(parent, memberName);
            if (member == null || !member.TryGetInteger(out int value))
            {
                ++mismatchedMemberCount;
                return fallback;
            }
            return value;
        }

        private static long ReadLong(YamlValue? parent, string memberName, long fallback, ref int mismatchedMemberCount)
        {
            YamlValue? member = GetMember(parent, memberName);
            if (member == null || !member.TryGetInteger(out int value))
            {
                ++mismatchedMemberCount;
                return fallback;
            }
            return value;
        }

        private static bool ReadBool(YamlValue? parent, string memberName, bool fallback, ref int mismatchedMemberCount)
        {
            YamlValue? member = GetMember(parent, memberName);
            if (member == null || !member.TryGetBoolean(out bool value))
            {
                ++mismatchedMemberCount;
                return fallback;
            }
            return value;
        }

        private static string ReadString(YamlValue? parent, string memberName, string fallback, ref int mismatchedMemberCount)
        {
            YamlValue? member = GetMember(parent, memberName);
            if (member == null || !member.IsScalar)
            {
                ++mismatchedMemberCount;
                return fallback;
            }
            return member.GetString(fallback);
        }

        private static Vector4 ReadVector(YamlValue? parent, string memberName, Vector4 fallback, ref int mismatchedMemberCount)
        {
            YamlValue? member = GetMember(parent, memberName);
            if (member == null || !member.IsSequence)
            {
                ++mismatchedMemberCount;
                return fallback;
            }

            // A vector written with fewer than four numbers keeps the fallback of
            // the components it does not state.
            float[] values = { fallback.X, fallback.Y, fallback.Z, fallback.W };
            ReadNumbers(member, values);
            return new Vector4(values[0], values[1], values[2], values[3]);
        }

        private static Vector3 ReadVector3(YamlValue? parent, string memberName, Vector3 fallback, ref int mismatchedMemberCount)
        {
            YamlValue? member = GetMember(parent, memberName);
            if (member == null || !member.IsSequence)
            {
                ++mismatchedMemberCount;
                return fallback;
            }

            float[] values = { fallback.X, fallback.Y, fallback.Z };
            ReadNumbers(member, values);
            return new Vector3(values[0], values[1], values[2]);
        }

        private static YamlValue? GetMember(YamlValue? parent, string memberName) =>
            parent != null && parent.IsMapping ? parent.GetMember(memberName) : null;

        private static void ReadNumbers(YamlValue sequence, float[] values)
        {
            for (int valueIndex = 0; valueIndex < values.Length && valueIndex < sequence.ItemCount; ++valueIndex)
            {
                YamlValue? item = sequence.GetItem(valueIndex);
                if (item != null && item.TryGetNumber(out float value))
                {
                    values[valueIndex] = value;
                }
            }
        }

        private static string Format(float value) =>
            value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
    }
}