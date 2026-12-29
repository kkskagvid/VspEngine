using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using VspEngine.Assets;

namespace BuildTool;

internal static class MediaImporter
{
	public static (ResourceType, object, byte[]) Decode(string path, string kind, Dictionary<string, string> settings)
	{
		bool audio = kind == "Audio";
		string stream = audio ? "a:0" : "v:0";
		var probe = new List<string> { "-v", "error", "-select_streams", stream, "-show_streams", "-of", "json" };
		if (kind == "Video") probe.Add("-show_frames");
		probe.Add(path);
		using var info = JsonDocument.Parse(Run("ffprobe", probe));
		var streams = info.RootElement.GetProperty("streams");
		if (streams.GetArrayLength() == 0) throw new InvalidDataException($"Missing {kind} stream.");
		var track = streams[0];
		var args = new List<string> { "-v", "error", "-nostdin", "-xerror", "-noautorotate", "-i", path, "-map", "0:" + stream };
		if (audio)
		{
			int channels = track.GetProperty("channels").GetInt32();
			int sampleRate = int.Parse(track.GetProperty("sample_rate").GetString()!, CultureInfo.InvariantCulture);
			string channelLayout = track.TryGetProperty("channel_layout", out var layout) ? layout.GetString()!
				: channels switch { 1 => "mono", 2 => "stereo", _ => $"{channels} channels" };
			args.AddRange(["-c:a", "pcm_s16le", "-f", "s16le", "pipe:1"]);
			byte[] pcm = Run("ffmpeg", args);
			int stride = checked(channels * 2);
			if (sampleRate <= 0 || channels <= 0 || pcm.Length == 0 || pcm.Length % stride != 0)
				throw new InvalidDataException("Invalid PCM stream.");
			return (ResourceType.Audio, new
			{
				sampleRate, channels, channelLayout, bitDepth = 16, sampleFormat = "s16le", interleaved = true,
				sampleFrameCount = pcm.Length / stride, timestamp = Seconds(track, "start_time") ?? 0
			}, pcm);
		}

		int width = track.GetProperty("width").GetInt32(), height = track.GetProperty("height").GetInt32();
		int size = checked(width * height * 4);
		if (kind == "Texture") args.AddRange(["-frames:v", "1"]);
		args.AddRange(["-fps_mode", "passthrough", "-pix_fmt", "rgba", "-f", "rawvideo", "pipe:1"]);
		byte[] pixels = Run("ffmpeg", args);
		if (size <= 0 || pixels.Length == 0 || pixels.Length % size != 0)
			throw new InvalidDataException("Invalid RGBA frame.");
		if (kind == "Texture")
		{
			return (ResourceType.Texture, new
			{
				width, height, pixelFormat = "RGBA8", channelOrder = "RGBA", bitDepth = 8,
				colorSpace = bool.Parse(settings.GetValueOrDefault("sRGB", "true")) ? "sRGB" : "linear",
				alphaMode = "straight", premultipliedAlpha = false, mipLevels = 1
			}, pixels);
		}

		var frames = info.RootElement.GetProperty("frames");
		int frameCount = pixels.Length / size;
		if (frames.GetArrayLength() != frameCount) throw new InvalidDataException("Frame timing count mismatch.");
		double fps = Rate(track, "avg_frame_rate");
		if (fps <= 0) fps = Rate(track, "r_frame_rate");
		if (fps <= 0) throw new InvalidDataException("Missing video frame rate.");
		var entries = new List<object>(frameCount);
		double start = Seconds(frames[0], "best_effort_timestamp_time") ?? 0;
		double end = start;
		for (int i = 0; i < frameCount; i++)
		{
			var frame = frames[i];
			double pts = Seconds(frame, "best_effort_timestamp_time") ?? start + i / fps;
			double dts = Seconds(frame, "pkt_dts_time") ?? pts;
			double duration = Seconds(frame, "duration_time") ?? Seconds(frame, "pkt_duration_time") ?? 1 / fps;
			end = Math.Max(end, pts + duration);
			entries.Add(new { frameIndex = i, offset = i * size, length = size, pts, dts, duration });
		}
		return (ResourceType.Video, new
		{
			width, height, fps, pixelFormat = "RGBA8", frameCount, duration = end - start, frames = entries
		}, pixels);
	}

	private static double? Seconds(JsonElement frame, string name) =>
		frame.TryGetProperty(name, out var value) && double.TryParse(value.GetString(), NumberStyles.Float,
			CultureInfo.InvariantCulture, out double seconds) ? seconds : null;

	private static double Rate(JsonElement track, string key)
	{
		string[] parts = track.GetProperty(key).GetString()!.Split('/');
		double denominator = double.Parse(parts[1], CultureInfo.InvariantCulture);
		return denominator == 0 ? 0 : double.Parse(parts[0], CultureInfo.InvariantCulture) / denominator;
	}

	private static byte[] Run(string tool, IEnumerable<string> arguments)
	{
		var start = new ProcessStartInfo(tool)
		{
			UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
		};
		foreach (string arg in arguments) start.ArgumentList.Add(arg);
		using var process = Process.Start(start) ?? throw new IOException($"Cannot start {tool}.");
		var errors = process.StandardError.ReadToEndAsync();
		using var output = new MemoryStream();
		try
		{
			process.StandardOutput.BaseStream.CopyTo(output);
			process.WaitForExit();
			if (process.ExitCode != 0) throw new InvalidDataException($"{tool} failed. {errors.GetAwaiter().GetResult()}");
			return output.ToArray();
		}
		finally
		{
			if (!process.HasExited) process.Kill(true);
		}
	}
}
