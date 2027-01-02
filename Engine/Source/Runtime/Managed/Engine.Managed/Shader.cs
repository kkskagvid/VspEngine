using System;
using System.Text;

using VspEngine.Rendering;

namespace VspEngine
{
	/// <summary>What a shader property holds.</summary>
	public enum ShaderPropertyType
	{
		Float = 0,
		Vector = 1,
		Color = 2,
		Texture = 3,
	}

	/// <summary>How a shader keyword group treats the variants nobody uses.</summary>
	public enum ShaderKeywordKind
	{
		/// <summary>Strippable, global keyword (#pragma variant).</summary>
		Variant = 0,

		/// <summary>Strippable, local keyword (#pragma variant_local).</summary>
		VariantLocal = 1,

		/// <summary>Always kept, global keyword (#pragma multi_variant).</summary>
		MultiVariant = 2,

		/// <summary>Always kept, local keyword (#pragma multi_variant_local).</summary>
		MultiVariantLocal = 3,
	}

	/// <summary>One value a material can set on a shader.</summary>
	public readonly struct ShaderPropertyInfo
	{
		public readonly string Name;
		public readonly string DisplayName;
		public readonly ShaderPropertyType Type;
		public readonly float[] DefaultValues;

		internal ShaderPropertyInfo(string name, string displayName, ShaderPropertyType type, float[] defaultValues)
		{
			Name = name;
			DisplayName = displayName;
			Type = type;
			DefaultValues = defaultValues;
		}
	}

	/// <summary>One keyword group of a shader and the states it can be in.</summary>
	public readonly struct ShaderKeywordGroupInfo
	{
		public readonly string Name;
		public readonly ShaderKeywordKind Kind;
		public readonly bool IsStrippable;
		public readonly string[] KeywordStates;

		internal ShaderKeywordGroupInfo(string name, ShaderKeywordKind kind, bool isStrippable, string[] keywordStates)
		{
			Name = name;
			Kind = kind;
			IsStrippable = isStrippable;
			KeywordStates = keywordStates;
		}
	}

	/// <summary>
	/// Reference handle for a native shader asset.
	///
	/// A shader is what HLSLCC produced from a .vsf file: one SPIR-V module per
	/// stage, for every variant the build kept. <see cref="Load"/> reads the
	/// manifest and the modules the compiler wrote next to the executable, so the
	/// engine never compiles HLSL at runtime unless a game asks it to.
	/// </summary>
	public sealed class Shader : Object, IDisposable
	{
		internal Shader(uint nativeHandle)
		{
			NativeHandle = nativeHandle;
		}

		/// <summary>
		/// Releases the native shader. Every material that named it stops resolving,
		/// exactly like any other destroyed scene handle; calling it twice is safe
		/// and the second call does nothing.
		/// </summary>
		public void Destroy()
		{
			if (NativeHandle != 0)
			{
				ShaderImpl.VspShaderAsset_Destroy(NativeHandle);
				NativeHandle = 0;
			}
		}

		/// <summary>Same as <see cref="Destroy"/>, so a shader can be owned by a <c>using</c> block.</summary>
		public void Dispose() => Destroy();

		/// <summary>Number of live shader objects in the scene. Diagnostics and tests.</summary>
		public static int LiveCount => (int)ShaderImpl.VspShaderLibrary_GetLiveShaderCount();

		/// <summary>
		/// Forgets one cached shader: the scene shader is destroyed and the next load
		/// of that name reads the file again. False when nothing was cached under it.
		/// </summary>
		public static bool Invalidate(string shaderName) =>
			!string.IsNullOrEmpty(shaderName) && ShaderImpl.VspShaderLibrary_InvalidateShader(shaderName) != 0;

		/// <summary>
		/// Re-reads one shader from disk: the old scene shader and cache entry are
		/// destroyed first, so a changed .vsfo yields NEW metadata instead of the
		/// stale cached shader. Null with the reason logged when the load fails.
		/// </summary>
		public static Shader? Reload(string shaderName)
		{
			if (string.IsNullOrEmpty(shaderName))
			{
				Debug.LogError("Shader.Reload: the shader name is empty.");
				return null;
			}

			byte[] errorBuffer = new byte[1024];
			uint nativeHandle = ShaderImpl.VspShaderLibrary_ReloadShader(shaderName, errorBuffer, errorBuffer.Length);
			if (nativeHandle == 0)
			{
				Debug.LogError("Shader.Reload('" + shaderName + "'): " + ReadText(errorBuffer));
				return null;
			}
			return new Shader(nativeHandle);
		}

		/// <summary>
		/// Destroys every shader the shader library cached. The handles callers still
		/// hold stop resolving; this is the unload path a scene reset or an editor
		/// session uses.
		/// </summary>
		public static void ClearCache() => ShaderImpl.VspShaderLibrary_ClearCache();

		public string FileName =>
			ReadText((buffer, capacity) => ShaderImpl.VspShaderAsset_GetFileName(NativeHandle, buffer, capacity));

		/// <summary>Name of the shader inside its .vsf file ("Vsp/Triangle2D").</summary>
		public string ShaderName =>
			ReadText((buffer, capacity) => ShaderImpl.VspShaderAsset_GetShaderName(NativeHandle, buffer, capacity));

		/// <summary>Render queue the shader belongs to.</summary>
		public int RenderQueue => ShaderImpl.VspShaderAsset_GetRenderQueue(NativeHandle);

		/// <summary>Mesh materials use the forward pass and the scene's vertex layout.</summary>
		public bool SupportsMesh
		{
			get
			{
				if (RenderQueue != 2000) return false;
				int pass = FindPassByLightMode(0, DefaultLightMode);
				return pass >= 0 && GetPassStageReflection(0, pass, ShaderStage.Vertex).InputCount is 2 or 3;
			}
		}

		/// <summary>The sky renderer supplies a full-screen triangle without vertex buffers.</summary>
		public bool SupportsSkybox
		{
			get
			{
				if (RenderQueue != 1000 || GetPassCount(0) == 0) return false;
				int pass = ResolvePassIndex(0, DefaultLightMode);
				return GetPassStageReflection(0, pass, ShaderStage.Vertex).InputCount <= 1 &&
					GetPassStageSpirvSize(0, pass, ShaderStage.Vertex) > 0 &&
					GetPassStageSpirvSize(0, pass, ShaderStage.Fragment) > 0;
			}
		}

		/// <summary>Number of variants the build kept for this shader.</summary>
		public int VariantCount => ShaderImpl.VspShaderAsset_GetVariantCount(NativeHandle);

		/// <summary>Number of values a material can set on this shader.</summary>
		public int PropertyCount => ShaderImpl.VspShaderAsset_GetPropertyCount(NativeHandle);

		/// <summary>Number of keyword groups that select one of its variants.</summary>
		public int KeywordGroupCount => ShaderImpl.VspShaderAsset_GetKeywordGroupCount(NativeHandle);

		/// <summary>
		/// Loads a compiled shader by name: the "&lt;name&gt;.vsfo" container from the
		/// engine's shader directory. The compiler's ".shader.json" and
		/// ".reflection.json" files are debug sidecars; the runtime does not read them.
		/// A name that is already loaded returns the same native shader.
		/// </summary>
		public static Shader? Load(string shaderName)
		{
			if (string.IsNullOrEmpty(shaderName))
			{
				Debug.LogError("Shader.Load: the shader name is empty.");
				return null;
			}

			byte[] errorBuffer = new byte[1024];
			uint nativeHandle = ShaderImpl.VspShaderAsset_Load(shaderName, errorBuffer, errorBuffer.Length);
			if (nativeHandle == 0)
			{
				Debug.LogError("Shader.Load('" + shaderName + "'): " + ReadText(errorBuffer));
				return null;
			}
			return new Shader(nativeHandle);
		}

		/// <summary>Overrides the directory compiled shaders are loaded from.</summary>
		public static void SetShaderDirectory(string? directory) =>
			ShaderImpl.VspShaderLibrary_SetShaderDirectory(directory);

		/// <summary>Keyword names of one variant, joined by '+' (empty for the default variant).</summary>
		public string GetVariantKey(int variantIndex) =>
			ReadText((buffer, capacity) => ShaderImpl.VspShaderAsset_GetVariantKey(NativeHandle, (uint)variantIndex, buffer, capacity));

		/// <summary>
		/// The light mode a Pass has when it declares none, which is what the
		/// compiler's default is and therefore what a single-pass shader's pass is.
		/// A caller that wants "the pass this shader draws with" asks for this.
		/// </summary>
		public const string DefaultLightMode = "Forward";

		/// <summary>
		/// Number of Pass blocks the shader compiled for a variant. A .vsf shader
		/// may hold several - a lit pass and a shadow-caster pass of one shader are
		/// the usual reason - and each of them is a complete pair of stages, so a
		/// pipeline is built PER PASS.
		/// </summary>
		public int GetPassCount(int variantIndex) =>
			ShaderImpl.VspShaderAsset_GetPassCount(NativeHandle, (uint)variantIndex);

		/// <summary>Name of one Pass, as the shader file writes it.</summary>
		public string GetPassName(int variantIndex, int passIndex) =>
			ReadText((buffer, capacity) => ShaderImpl.VspShaderAsset_GetPassName(
				NativeHandle, (uint)variantIndex, (uint)passIndex, buffer, capacity));

		/// <summary>
		/// What one Pass is FOR, as its <c>LightMode</c> setting states:
		/// "Forward", "ShadowCaster", "DepthOnly" or "Unlit" (Forward is the
		/// default). A pipeline reads it to find the pass that renders a shadow map
		/// or a depth texture instead of assuming that pass 0 is the lit one.
		/// </summary>
		public string GetPassLightMode(int variantIndex, int passIndex) =>
			ReadText((buffer, capacity) => ShaderImpl.VspShaderAsset_GetPassLightMode(
				NativeHandle, (uint)variantIndex, (uint)passIndex, buffer, capacity));

		/// <summary>
		/// Index of the first Pass with the given light mode, or -1 when the shader
		/// has none. It is the lookup a shadow pass is found with.
		/// </summary>
		public int FindPassByLightMode(int variantIndex, string lightMode)
		{
			if (string.IsNullOrEmpty(lightMode))
			{
				return -1;
			}

			int passCount = GetPassCount(variantIndex);
			for (int passIndex = 0; passIndex < passCount; ++passIndex)
			{
				if (string.Equals(GetPassLightMode(variantIndex, passIndex), lightMode,
					StringComparison.OrdinalIgnoreCase))
				{
					return passIndex;
				}
			}
			return -1;
		}

		/// <summary>
		/// The pass a light mode names, falling back to the FIRST pass when the
		/// shader declares none: a single-pass shader usually states no mode at all,
		/// and "the only pass it has" is what such a caller means. A shader that
		/// draws more than one way states the modes and gets the pass it asked for.
		/// </summary>
		public int ResolvePassIndex(int variantIndex, string lightMode)
		{
			int passIndex = FindPassByLightMode(variantIndex, lightMode);
			return (passIndex >= 0) ? passIndex : 0;
		}

		/// <summary>Entry point the given stage of ONE PASS was compiled from.</summary>
		public string GetPassEntryPointName(int variantIndex, int passIndex, Rendering.ShaderStage stage) =>
			ReadText((buffer, capacity) => ShaderImpl.VspShaderAsset_GetPassEntryPointName(
				NativeHandle, (uint)variantIndex, (uint)passIndex, (int)stage, buffer, capacity));

		/// <summary>Size of the SPIR-V module of one stage of one pass, in bytes.</summary>
		public int GetPassStageSpirvSize(int variantIndex, int passIndex, Rendering.ShaderStage stage) =>
			ShaderImpl.VspShaderAsset_GetPassStageSpirvByteCount(
				NativeHandle, (uint)variantIndex, (uint)passIndex, (int)stage);

		/// <summary>Copies the SPIR-V module of one stage of one pass into a buffer.</summary>
		public bool CopyPassStageSpirv(int variantIndex, int passIndex, Rendering.ShaderStage stage, byte[] buffer)
		{
			if (buffer == null)
			{
				throw new ArgumentNullException(nameof(buffer));
			}
			return ShaderImpl.VspShaderAsset_CopyPassStageSpirv(
				NativeHandle, (uint)variantIndex, (uint)passIndex, (int)stage, buffer, (uint)buffer.Length) > 0;
		}

		/// <summary>Reflection counters of one stage of one pass, as HLSLCC reported them.</summary>
		public ShaderStageReflectionSummary GetPassStageReflection(
			int variantIndex,
			int passIndex,
			Rendering.ShaderStage stage)
		{
			uint[] values = new uint[5];
			ShaderImpl.VspShaderAsset_GetPassStageReflectionSummary(
				NativeHandle, (uint)variantIndex, (uint)passIndex, (int)stage, values);
			return new ShaderStageReflectionSummary(values);
		}

		/// <summary>Reflection counters of one stage, as HLSLCC reported them.</summary>
		public ShaderStageReflectionSummary GetStageReflection(int variantIndex, Rendering.ShaderStage stage)
		{
			uint[] values = new uint[5];
			ShaderImpl.VspShaderAsset_GetStageReflectionSummary(NativeHandle, (uint)variantIndex, (int)stage, values);
			return new ShaderStageReflectionSummary(values);
		}

		/// <summary>Describes one of the shader's properties.</summary>
		public ShaderPropertyInfo? GetProperty(int propertyIndex)
		{
			byte[] nameBuffer = new byte[128];
			byte[] displayNameBuffer = new byte[256];
			int[] typeValue = new int[1];
			float[] defaultValues = new float[4];

			int found = ShaderImpl.VspShaderAsset_GetProperty(
				NativeHandle, (uint)propertyIndex, nameBuffer, nameBuffer.Length,
				displayNameBuffer, displayNameBuffer.Length, typeValue, defaultValues);
			if (found == 0)
			{
				return null;
			}

			return new ShaderPropertyInfo(
				ReadText(nameBuffer), ReadText(displayNameBuffer), (ShaderPropertyType)typeValue[0], defaultValues);
		}

		/// <summary>Describes one of the shader's keyword groups.</summary>
		public ShaderKeywordGroupInfo? GetKeywordGroup(int groupIndex)
		{
			byte[] nameBuffer = new byte[128];
			int[] kindValue = new int[1];
			int[] strippableValue = new int[1];

			int stateCount = ShaderImpl.VspShaderAsset_GetKeywordGroup(
				NativeHandle, (uint)groupIndex, nameBuffer, nameBuffer.Length, kindValue, strippableValue);
			if (stateCount <= 0)
			{
				return null;
			}

			string[] keywordStates = new string[stateCount];
			for (int stateIndex = 0; stateIndex < stateCount; ++stateIndex)
			{
				byte[] stateBuffer = new byte[128];
				ShaderImpl.VspShaderAsset_GetKeywordGroupState(
					NativeHandle, (uint)groupIndex, (uint)stateIndex, stateBuffer, stateBuffer.Length);
				keywordStates[stateIndex] = ReadText(stateBuffer);
			}

			return new ShaderKeywordGroupInfo(
				ReadText(nameBuffer), (ShaderKeywordKind)kindValue[0], strippableValue[0] != 0, keywordStates);
		}

		internal delegate int TextReader(byte[] buffer, int capacity);

		internal static string ReadText(TextReader reader)
		{
			byte[] buffer = new byte[512];
			int byteCount = reader(buffer, buffer.Length);
			return ReadText(buffer, byteCount);
		}

		internal static string ReadText(byte[] utf8Buffer)
		{
			return ReadText(utf8Buffer, -1);
		}

		internal static string ReadText(byte[] utf8Buffer, int byteCount)
		{
			if (byteCount < 0)
			{
				byteCount = Array.IndexOf(utf8Buffer, (byte)0);
				if (byteCount < 0)
				{
					byteCount = utf8Buffer.Length;
				}
			}
			return byteCount > 0 ? Encoding.UTF8.GetString(utf8Buffer, 0, byteCount) : string.Empty;
		}
	}
}