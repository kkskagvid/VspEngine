namespace BuildTool;

internal interface IBuildCommand
{
	string Name { get; }
	void Execute(BuildContext context);
}
