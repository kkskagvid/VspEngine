using VspEngine;

namespace Assembly;

public sealed class DemoProjectConfig
{
	private const string FileName = "DemoProject.yaml";
	public static DemoProjectConfig Current { get; } = new();
	private DemoProjectConfig() { }

	public float CameraRigStartPitchDegrees { get; } = EngineConfiguration.GetFloat(FileName, "cameraRig.startPitchDegrees");
	public float CameraRigStartDistance { get; } = EngineConfiguration.GetFloat(FileName, "cameraRig.startDistance");
	public float CameraRigMouseSensitivityDegreesPerPixel { get; } = EngineConfiguration.GetFloat(FileName, "cameraRig.mouseSensitivityDegreesPerPixel");
	public float CameraRigMinimumDistance { get; } = EngineConfiguration.GetFloat(FileName, "cameraRig.minimumDistance");
	public float CameraRigMaximumDistance { get; } = EngineConfiguration.GetFloat(FileName, "cameraRig.maximumDistance");
	public float CameraRigCollisionPadding { get; } = EngineConfiguration.GetFloat(FileName, "cameraRig.collisionPadding");
	public float CameraRigMinimumCollisionDistance { get; } = EngineConfiguration.GetFloat(FileName, "cameraRig.minimumCollisionDistance");
	public float CameraRigMinimumPitchDegrees { get; } = EngineConfiguration.GetFloat(FileName, "cameraRig.minimumPitchDegrees");
	public float CameraRigMaximumPitchDegrees { get; } = EngineConfiguration.GetFloat(FileName, "cameraRig.maximumPitchDegrees");
	public float MoveSpeed { get; } = EngineConfiguration.GetFloat(FileName, "player.moveSpeed");
	public float SpinDegreesPerSecond { get; } = EngineConfiguration.GetFloat(FileName, "player.spinDegreesPerSecond");
	public bool SpinsCounterClockwise { get; } = EngineConfiguration.GetBool(FileName, "player.spinsCounterClockwise");
	public float StateLineIntervalSeconds { get; } = EngineConfiguration.GetFloat(FileName, "player.stateLineIntervalSeconds");
	public string InputForwardKey { get; } = EngineConfiguration.GetString(FileName, "input.forwardKey");
	public string InputBackKey { get; } = EngineConfiguration.GetString(FileName, "input.backKey");
	public string InputLeftKey { get; } = EngineConfiguration.GetString(FileName, "input.leftKey");
	public string InputRightKey { get; } = EngineConfiguration.GetString(FileName, "input.rightKey");
	public string InputSpinKey { get; } = EngineConfiguration.GetString(FileName, "input.spinKey");
	public string InputResetKey { get; } = EngineConfiguration.GetString(FileName, "input.resetKey");
	public string InputCursorToggleKey { get; } = EngineConfiguration.GetString(FileName, "input.cursorToggleKey");
	public string HudLayoutFileName { get; } = EngineConfiguration.GetString(FileName, "hud.layoutFileName");
	public float HudPanelWidth { get; } = EngineConfiguration.GetFloat(FileName, "hud.panelWidth");
	public float HudPanelMargin { get; } = EngineConfiguration.GetFloat(FileName, "hud.panelMargin");
	public float HudDefaultTextPixelSize { get; } = EngineConfiguration.GetFloat(FileName, "hud.defaultTextPixelSize");
	public float HudStatusPixelSize { get; } = EngineConfiguration.GetFloat(FileName, "hud.statusPixelSize");
	public float HudStatusInset { get; } = EngineConfiguration.GetFloat(FileName, "hud.statusInset");
	public float HudStatusTopOffset { get; } = EngineConfiguration.GetFloat(FileName, "hud.statusTopOffset");
	public float HudStatusHeight { get; } = EngineConfiguration.GetFloat(FileName, "hud.statusHeight");
	public float HudHintPixelSize { get; } = EngineConfiguration.GetFloat(FileName, "hud.hintPixelSize");
	public float HudHintInset { get; } = EngineConfiguration.GetFloat(FileName, "hud.hintInset");
	public float HudHintBottomOffset { get; } = EngineConfiguration.GetFloat(FileName, "hud.hintBottomOffset");
	public float HudHintHeight { get; } = EngineConfiguration.GetFloat(FileName, "hud.hintHeight");
	public float HudPointerMarkerSize { get; } = EngineConfiguration.GetFloat(FileName, "hud.pointerMarkerSize");
}
