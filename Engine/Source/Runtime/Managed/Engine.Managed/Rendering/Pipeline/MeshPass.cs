namespace VspEngine.Rendering;

public sealed record MeshPass(string Name, string Shader, string PassName,
	int Variant = 0, CullMode Cull = CullMode.Back, CompareOperation Depth = CompareOperation.LessOrEqual,
	bool WriteDepth = true, bool Blend = false, float Metallic = 0, float Roughness = 0.5f,
	float Ambient = 0.25f, int Bands = 3, float Extrusion = 0, float Rim = 0,
	float Red = 1, float Green = 1, float Blue = 1, float Alpha = 1, int Layer = -1,
	bool UseMaterialShader = true);
