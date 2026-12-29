using System;
using System.IO;
using System.Text;
using System.Diagnostics;

namespace VspEngine.Assets;

public static class AssetCompiler
{
	public static bool Import(string path, out string error) => Import(path, out error, null, null);

	internal static bool Import(string path, out string error, string? option, string? data)
	{
		error = string.Empty;
		try
		{
			string directory = Application.ExecutableDirectory;
			var start = new ProcessStartInfo("dotnet")
			{
				WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
				RedirectStandardInput = true, StandardInputEncoding = new UTF8Encoding(false),
				RedirectStandardOutput = true, RedirectStandardError = true
			};
			start.ArgumentList.Add(Path.Combine(directory, "BuildTool.dll"));
			start.ArgumentList.Add("import");
			start.ArgumentList.Add("--assets");
			start.ArgumentList.Add(Path.GetFullPath(path));
			if (option != null) start.ArgumentList.Add(option);
			using var process = Process.Start(start) ?? throw new IOException("BuildTool failed to start.");
			var output = process.StandardOutput.ReadToEndAsync();
			var diagnostics = process.StandardError.ReadToEndAsync();
			using (var input = process.StandardInput) input.Write(data);
			if (!process.WaitForExit(120000))
			{
				process.Kill(true);
				throw new IOException("BuildTool import timed out.");
			}
			if (process.ExitCode != 0) throw new IOException(diagnostics.GetAwaiter().GetResult().Trim());
			Debug.Log(output.GetAwaiter().GetResult().Trim());
			return true;
		}
		catch (Exception exception)
		{
			error = "BuildTool import failed. " + exception.Message;
			Debug.LogError(error);
			return false;
		}
	}
}
