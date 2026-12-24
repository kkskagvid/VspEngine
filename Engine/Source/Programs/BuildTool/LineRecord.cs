namespace Vsp.Shared;

internal sealed class LineRecord
{
	public int Indent { get; init; }

	public string Text { get; init; } = string.Empty;

	public int LineNumber { get; init; }
}
