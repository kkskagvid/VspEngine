namespace Vsp.Shared;

/// <summary>What a scalar's text MEANS when it is not quoted.</summary>
internal enum YamlScalarType
{
	Null = 0,
	String = 1,
	Boolean = 2,
	Number = 3,
}
