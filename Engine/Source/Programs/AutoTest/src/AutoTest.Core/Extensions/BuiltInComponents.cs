using AutoTest.Core.Reporting;
using AutoTest.Core.Steps;

namespace AutoTest.Core.Extensions;

/// <summary>Registers the built-in step kinds and report writers in one place for the CLI and embedders.</summary>
public static class BuiltInComponents
{
    public static ExtensionRegistry CreateRegistry()
    {
        var registry = new ExtensionRegistry();
        registry.RegisterStepHandler(new ProcessStepHandler());
        registry.RegisterStepHandler(new ReadFileStepHandler());
        registry.RegisterStepHandler(new WriteFileStepHandler());
        registry.RegisterStepHandler(new CopyFileStepHandler());
        registry.RegisterStepHandler(new DeletePathStepHandler());
        registry.RegisterStepHandler(new MakeDirectoryStepHandler());
        registry.RegisterStepHandler(new FindFileStepHandler());
        registry.RegisterStepHandler(new AssertStepHandler());
        registry.RegisterStepHandler(new HttpStepHandler());
        registry.RegisterStepHandler(new HashFileStepHandler());
        registry.RegisterStepHandler(new WaitForFileStepHandler());
        registry.RegisterStepHandler(new SleepStepHandler());
        registry.RegisterStepHandler(new AssertNumberStepHandler());
        registry.RegisterStepHandler(new LogBlockAssertStepHandler());
        registry.RegisterStepHandler(new StartProcessStepHandler());
        registry.RegisterStepHandler(new WaitProcessStepHandler());
        registry.RegisterStepHandler(new StopProcessStepHandler());
        registry.RegisterStepHandler(new AssertFileStepHandler());
        registry.RegisterReportWriter("json", () => new JsonReportWriter());
        registry.RegisterReportWriter("junit", () => new JUnitReportWriter());
        registry.RegisterReportWriter("markdown", () => new MarkdownReportWriter());
        return registry;
    }
}
