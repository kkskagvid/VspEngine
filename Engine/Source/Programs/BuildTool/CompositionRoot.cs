namespace BuildTool;

internal static class CompositionRoot
{
	public static BuildApplication Create(IProcessRunner runner, TextWriter output, TextWriter errors)
	{
		var compile = new CompileCommand(new MSBuildLocator(runner), runner);
		var stage = new StageCommand([new RuntimeStager(runner), new BinaryStager(), new DotNetStager()]);
		var shaders = new ShaderCommand(new HlslCompiler(runner), new VsfoValidator(), new ShaderPublisher());
		var import = new ImportCommand();
		var pack = new PackCommand();
		var build = new BuildCommand(import, compile, stage, shaders);
		var all = new AllCommand(import, build, pack);
		var registry = new CommandRegistry([compile, stage, shaders, import, pack, build, all, new ListCommand()]);
		return new BuildApplication(registry, output, errors);
	}
}
