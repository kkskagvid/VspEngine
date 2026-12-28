using System;

namespace VspEngine;

public enum LogSeverity { Debug, Information, Warning, Error }

/// <summary>Managed logging forwarded to the native log and optional diagnostic subscribers.</summary>
public static class Debug
{
	[ThreadStatic] private static bool s_bPublishing;
	public static event Action<LogSeverity, string>? MessageLogged;

	public static void Log(string sMessage) => Write(LogSeverity.Information, sMessage);
	public static void Log(string sFormat, params object?[] vArguments) => Log(string.Format(sFormat, vArguments));
	public static void LogDebug(string sMessage) => Write(LogSeverity.Debug, sMessage);
	public static void LogDebug(string sFormat, params object?[] vArguments) => LogDebug(string.Format(sFormat, vArguments));
	public static void LogInfo(string sMessage) => Write(LogSeverity.Information, sMessage);
	public static void LogInfo(string sFormat, params object?[] vArguments) => LogInfo(string.Format(sFormat, vArguments));
	public static void LogWarning(string sMessage) => Write(LogSeverity.Warning, sMessage);
	public static void LogWarning(string sFormat, params object?[] vArguments) => LogWarning(string.Format(sFormat, vArguments));
	public static void LogError(string sMessage) => Write(LogSeverity.Error, sMessage);
	public static void LogError(string sFormat, params object?[] vArguments) => LogError(string.Format(sFormat, vArguments));

	private static void Write(LogSeverity eSeverity, string sMessage)
	{
		sMessage ??= string.Empty;
		switch (eSeverity)
		{
			case LogSeverity.Debug: LogImpl.VspLog_Debug(sMessage); break;
			case LogSeverity.Warning: LogImpl.VspLog_Warning(sMessage); break;
			case LogSeverity.Error: LogImpl.VspLog_Error(sMessage); break;
			default: LogImpl.VspLog_Info(sMessage); break;
		}
		Action<LogSeverity, string>? fnListeners = MessageLogged;
		if (s_bPublishing || fnListeners == null) return;
		s_bPublishing = true;
		try
		{
			foreach (Action<LogSeverity, string> fnListener in fnListeners.GetInvocationList())
			{
				try { fnListener(eSeverity, sMessage); }
				catch { /* A diagnostic subscriber cannot interrupt engine execution. */ }
			}
		}
		finally { s_bPublishing = false; }
	}
}
