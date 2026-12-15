namespace BuildTool;

internal interface IProcessRunner
{
	ProcessResult Run(ProcessRequest request);
}
