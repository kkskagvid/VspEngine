namespace VspEngine.Rendering
{
	/// <summary>
	/// Reflection summary of one compiled shader stage: what a pipeline has to
	/// match when it builds its state. HLSLCC reports these counters next to the
	/// SPIR-V modules it writes, and <see cref="VspEngine.Shader"/> reads them back
	/// when the engine loads that shader.
	/// </summary>
	public readonly struct ShaderStageReflectionSummary
	{
		/// <summary>Number of interface variables the stage reads.</summary>
		public readonly uint InputCount;

		/// <summary>Number of interface variables the stage writes.</summary>
		public readonly uint OutputCount;

		/// <summary>Number of descriptor bindings the stage declares.</summary>
		public readonly uint ResourceCount;

		/// <summary>Number of uniform blocks the stage declares.</summary>
		public readonly uint ConstantBufferCount;

		/// <summary>
		/// Size in bytes of the largest uniform block the stage declares: the block
		/// a draw fills and the engine binds.
		/// </summary>
		public readonly uint LargestConstantBufferByteSize;

		/// <summary>
		/// Builds a summary from the values VspShaderAsset_GetStageReflectionSummary
		/// wrote: input count, output count, resource count, uniform-block count,
		/// largest uniform-block byte size.
		/// </summary>
		public ShaderStageReflectionSummary(uint[] values)
		{
			InputCount = values.Length > 0 ? values[0] : 0;
			OutputCount = values.Length > 1 ? values[1] : 0;
			ResourceCount = values.Length > 2 ? values[2] : 0;
			ConstantBufferCount = values.Length > 3 ? values[3] : 0;
			LargestConstantBufferByteSize = values.Length > 4 ? values[4] : 0;
		}
	}
}
