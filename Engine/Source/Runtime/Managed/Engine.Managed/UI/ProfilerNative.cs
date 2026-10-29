using System;
using System.Runtime.InteropServices;

namespace VspEngine
{
	/// <summary>
	/// The managed reader of the native CPU profiler. The export lives in
	/// EngineHost; like every other native call this declaration is part of the
	/// single P/Invoke exit, so Engine.Managed.Profiler (the optional plugin)
	/// reads profiler data WITHOUT declaring a DllImport of its own.
	/// </summary>
	public static class ProfilerNative
	{
		private const string LibraryName = "EngineHost";

		public readonly struct ZoneStat
		{
			internal ZoneStat(string name, uint callCount, double totalMs, double minMs, double maxMs, double averageMs)
			{
				Name = name;
				CallCount = callCount;
				TotalMilliseconds = totalMs;
				MinMilliseconds = minMs;
				MaxMilliseconds = maxMs;
				AverageMilliseconds = averageMs;
			}

			public string Name { get; }
			public uint CallCount { get; }
			public double TotalMilliseconds { get; }
			public double MinMilliseconds { get; }
			public double MaxMilliseconds { get; }
			public double AverageMilliseconds { get; }
		}

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		private static extern int VspProfiler_IsEnabled();

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		private static extern int VspProfiler_TryCapture(
			out double outFrameMilliseconds,
			out double outTotalProfiledMilliseconds,
			out ulong outFrameIndex,
			out int outZoneCount);

		[DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
		private static extern int VspProfiler_GetZone(
			int zoneIndex,
			byte[] outNameUtf8,
			int nameCapacity,
			out ulong outCallCount,
			out double outTotalMilliseconds,
			out double outMinimumMilliseconds,
			out double outMaximumMilliseconds,
			out double outAverageMilliseconds);

		public static bool IsEnabled => VspProfiler_IsEnabled() != 0;

		public static bool TryCaptureFrame(
			out double frameMilliseconds,
			out double totalProfiledMilliseconds,
			out ulong frameIndex,
			out int zoneCount)
		{
			return VspProfiler_TryCapture(
				out frameMilliseconds,
				out totalProfiledMilliseconds,
				out frameIndex,
				out zoneCount) != 0;
		}

		public static ZoneStat GetZone(int zoneIndex)
		{
			byte[] nameBytes = new byte[64];
			if (VspProfiler_GetZone(zoneIndex, nameBytes, nameBytes.Length,
				out ulong callCount,
				out double totalMilliseconds,
				out double minimumMilliseconds,
				out double maximumMilliseconds,
				out double averageMilliseconds) == 0)
			{
				return default;
			}

			int length = Array.IndexOf(nameBytes, (byte)0);
			if (length < 0)
			{
				length = nameBytes.Length;
			}
			string name = System.Text.Encoding.UTF8.GetString(nameBytes, 0, length);
			return new ZoneStat(name, (uint)callCount, totalMilliseconds, minimumMilliseconds, maximumMilliseconds, averageMilliseconds);
		}
	}
}
