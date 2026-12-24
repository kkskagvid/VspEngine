namespace Vsp.Shared;

/// <summary>What a YAML node IS.</summary>
internal enum YamlKind
{
	Scalar = 0,
	Mapping = 1,
	Sequence = 2,
}
