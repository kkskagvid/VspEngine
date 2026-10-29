namespace VspEngine.Rendering
{
	/// <summary>
	/// WHAT THE DEVICE THE ENGINE IS RUNNING ON CAN HOLD, measured rather than
	/// assumed.
	///
	/// The one number here is the bindless texture capacity: the number of
	/// sampled-image slots every descriptor set of the frame was ALLOCATED with.
	/// The engine's descriptor set layout declares one variable-count binding whose
	/// ceiling is 65535, and the size a set actually gets is the largest of the
	/// engine's three capacities (4096, 8192, 65535) the device's own limits can
	/// hold - so a run on a small device pays for 4096 descriptors and a run on a
	/// large one gets the whole array, from the same layout.
	///
	/// It is what a caller needs in order to know how many textures, render-target
	/// attachments and bindless slots can be alive at once: a slot is only as real
	/// as the set that has it.
	/// </summary>
	public static class RhiCapabilities
	{
		/// <summary>The smallest bindless capacity the engine ever allocates.</summary>
		public const int MinimumBindlessTextureCapacity = 4096;

		/// <summary>
		/// Sampled-image slots one bindless descriptor set has. Every texture and
		/// every published render-target attachment of the run consumes one of
		/// them.
		/// </summary>
		public static int BindlessTextureCapacity => (int)RhiApi.VspRhi_GetBindlessTextureCapacity();

		/// <summary>
		/// Views one MULTIVIEW render pass of the device the engine is running on
		/// may address. It is measured from the device
		/// (VkPhysicalDeviceMultiviewProperties::maxMultiviewViewCount) rather than
		/// assumed, and it is 1 on a device that has no multiview at all.
		///
		/// It is the DEVICE's answer, not the engine's: the engine refuses a target
		/// of more than <see cref="RenderTarget.MaxViewCount"/> views whatever the
		/// device offers, so the number of views a target can really have is the
		/// smaller of the two.
		/// </summary>
		public static int MaxMultiviewViewCount => (int)RhiApi.VspRhi_GetMaxMultiviewViewCount();
	}
}
