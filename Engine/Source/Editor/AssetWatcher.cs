using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;

using VspEngine;
using VspEngine.Assets;

namespace VspEditor;

/// <summary>Callbacks only enqueue changes. The editor thread owns the database and UI.</summary>
internal sealed class AssetWatcher(string root) : IDisposable
{
	private FileSystemWatcher? watcher;
	private readonly ConcurrentQueue<(string From, string To)> renames = new();
	private long changedAt;
	private long nextCheck;
	private int restart;
	private bool exists;

	public bool Pending => Interlocked.Read(ref changedAt) != 0;

	public bool Tick()
	{
		long now = Environment.TickCount64;
		if (now >= nextCheck || Volatile.Read(ref restart) != 0)
		{
			bool first = nextCheck == 0;
			nextCheck = now + 1000;
			bool present = Directory.Exists(root);
			if (Interlocked.Exchange(ref restart, 0) != 0 || !present || watcher == null)
			{
				watcher?.Dispose();
				watcher = null;
				if (present) Start();
				if (!first && (exists || present)) Changed();
			}
			exists = present;
		}

		long at = Interlocked.Read(ref changedAt);
		if (at == 0 || now - at < 200 || Interlocked.CompareExchange(ref changedAt, 0, at) != at) return false;
		var moves = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		while (renames.TryDequeue(out var move))
		{
			// Several renames may have happened before this tick.
			moves[move.To] = moves.Remove(move.From, out string? original) ? original : move.From;
		}
		foreach (var (destination, source) in moves)
		{
			// A paired move needs no help. Never overwrite an existing identity.
			string from = AssetMetaDataFile.GetSidecarPath(source);
			string to = AssetMetaDataFile.GetSidecarPath(destination);
			if (File.Exists(source) || !File.Exists(destination) || !File.Exists(from) || File.Exists(to)) continue;
			try { File.Move(from, to); }
			catch (Exception error) when (error is IOException or UnauthorizedAccessException)
			{
				Debug.LogWarning($"Could not move {from}. {error.Message}");
			}
		}
		return true;
	}

	private void Start()
	{
		try
		{
			watcher = new FileSystemWatcher(root)
			{
				IncludeSubdirectories = true,
				NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
			};
			watcher.Created += OnChange;
			watcher.Changed += OnChange;
			watcher.Deleted += OnChange;
			watcher.Renamed += OnRename;
			watcher.Error += (_, _) => Interlocked.Exchange(ref restart, 1);
			watcher.EnableRaisingEvents = true;
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or PlatformNotSupportedException)
		{
			watcher?.Dispose();
			watcher = null;
			Debug.LogWarning($"Cannot watch {root}. {error.Message}");
		}
	}

	private void Changed() => Interlocked.Exchange(ref changedAt, Environment.TickCount64);
	private void OnChange(object sender, FileSystemEventArgs e) => Changed();

	private void OnRename(object sender, RenamedEventArgs e)
	{
		if (e.OldName != null && e.Name != null &&
			!e.OldFullPath.EndsWith(AssetMetaDataFile.FileExtension, StringComparison.OrdinalIgnoreCase) &&
			!e.FullPath.EndsWith(AssetMetaDataFile.FileExtension, StringComparison.OrdinalIgnoreCase))
			renames.Enqueue((e.OldFullPath, e.FullPath));
		Changed();
	}

	public void Dispose() => watcher?.Dispose();
}
