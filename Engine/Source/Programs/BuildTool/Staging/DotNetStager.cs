namespace BuildTool;

internal sealed class DotNetStager : IStagingStep
{
	public void Stage(BuildContext context)
	{
		string? runtime = context.Options.RuntimeSource;
		if (runtime == null && PathUtilities.IsSamePath(context.Binaries, context.RunDirectory)) return;
		DirectoryCopier.CopyTree(runtime ?? Path.GetFullPath("../dotnet/runtime/10.0.10", context.Binaries),
			Path.Combine(context.RunDirectory, "dotnet/runtime10.0.10"), context.Log);
	}
}
