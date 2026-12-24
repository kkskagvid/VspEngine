using AutoTest.Core.Abstractions;
using AutoTest.Core.Extensions;

namespace AutoTest.SampleExtension;

/// <summary>Entry point discovered by AutoTest when this assembly is listed in settings.plugins.</summary>
public sealed class SampleExtension : IAutoTestExtension
{
    public string Name => "sample";

    public void Register(ExtensionRegistry registry)
    {
        registry.RegisterStepHandler(new JsonAssertStepHandler());
        registry.RegisterStepHandler(new Sha256StepHandler());
        registry.RegisterReportWriter("html", () => new HtmlReportWriter());
    }
}
