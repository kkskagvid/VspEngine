using AutoTest.Core.Abstractions;
using AutoTest.Core.Extensions;

namespace AutoTest.VspChecks;

/// <summary>VspEngine-specific black-box checks ported from the removed legacy verification scripts under Engine/Tools/Build and Engine/Tools/Acceptance.</summary>
public sealed class VspChecksExtension : IAutoTestExtension
{
    public string Name => "vsp-checks";

    public void Register(ExtensionRegistry registry)
    {
        registry.RegisterStepHandler(new ShotAssertStepHandler());
        registry.RegisterStepHandler(new GameBehaviourStepHandler());
        registry.RegisterStepHandler(new ShaderVerifyStepHandler());
        registry.RegisterStepHandler(new ContainerPatchStepHandler());
        registry.RegisterStepHandler(new VulkanValidationStepHandler());
        registry.RegisterStepHandler(new BuildToolStepHandler());
        registry.RegisterStepHandler(new StagedRunDirAssertStepHandler());
        registry.RegisterStepHandler(new InteropSurfaceAssertStepHandler());
    }
}
