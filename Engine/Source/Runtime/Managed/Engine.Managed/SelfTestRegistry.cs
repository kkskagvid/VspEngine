using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Loader;

namespace VspEngine
{
	/// <summary>
	/// ONE SUITE that asks a module to answer for itself: the name a report is
	/// logged under, and the call that runs it and returns the number of checks
	/// that FAILED.
	///
	/// A suite's report is handed to a SINK rather than an out-parameter, because a
	/// caller that runs several suites wants every report and an out-parameter could
	/// only carry the last one.
	/// </summary>
	public readonly struct SelfTestSuite
	{
		/// <summary>What the suite covers, as a reader reads it ("the YAML layer").</summary>
		public readonly string Name;

		/// <summary>Runs the suite; the report is one PASS/FAIL line per check plus a summary.</summary>
		public readonly Func<Action<string>, int> Run;

		public SelfTestSuite(string name, Func<Action<string>, int> run)
		{
			Name = name;
			Run = run;
		}
	}

	/// <summary>
	/// THE SUITE REGISTRY: where a TEST ASSEMBLY says what it can answer for.
	///
	/// The suites live in their own assembly (<c>VspTests.dll</c>, see
	/// Engine/Source/Runtime/Tests) so the editor, the engine and the game are not
	/// compiled with their own tests. That direction is one way - tests reference the
	/// modules, never the other way round - so a module cannot NAME a suite. It does
	/// not have to: <see cref="LoadSuitesFromTestAssembly"/> loads the test assembly
	/// and lets it register itself, and the module then runs everything that
	/// registered.
	///
	/// A run that stages no test assembly still works: the load fails, that is
	/// REPORTED once, the registry is empty, and the module reports nothing.
	///
	/// Nothing throws: every failure is reported through the log and the run
	/// continues.
	/// </summary>
	public static class SelfTestRegistry
	{
		/// <summary>The assembly a build stages the suites into, beside the executable.</summary>
		public const string TestsAssemblyName = "VspTests";

		/// <summary>The type the test assembly registers its suites from.</summary>
		private const string RegistrationTypeName = "VspTests.RegisteredSelfTests";

		/// <summary>The one call that type exposes to register them.</summary>
		private const string RegistrationMethodName = "RegisterAll";

		private static readonly List<SelfTestSuite> registeredSuites = new List<SelfTestSuite>();
		private static bool hasAttemptedToLoadSuites;

		/// <summary>Adds a suite; a name that is already there replaces it.</summary>
		public static void Register(string name, Func<Action<string>, int> run)
		{
			if (string.IsNullOrEmpty(name) || run == null)
			{
				Debug.LogWarning("SelfTestRegistry: a suite without a name or without a call was not registered.");
				return;
			}

			for (int index = 0; index < registeredSuites.Count; ++index)
			{
				if (registeredSuites[index].Name == name)
				{
					registeredSuites[index] = new SelfTestSuite(name, run);
					return;
				}
			}

			registeredSuites.Add(new SelfTestSuite(name, run));
		}

		/// <summary>
		/// Asks the test assembly beside the executable to register its suites. The
		/// FIRST call does the work; a second is a no-op, so a caller may ask per
		/// frame without loading anything twice.
		///
		/// Returns true when the assembly was loaded and its registration ran.
		/// </summary>
		public static bool LoadSuitesFromTestAssembly()
		{
			if (hasAttemptedToLoadSuites)
			{
				return registeredSuites.Count > 0;
			}

			hasAttemptedToLoadSuites = true;

			// THE ASSEMBLY IS LOADED BY PATH, from the directory the executable lives
			// in, and not by short name: a short name makes the runtime probe the
			// APPLICATION BASE directory, which is not where an engine run keeps its
			// assemblies (the managed side is staged next to Launch.exe and resolved
			// through the same probe the test assembly uses). Assembly.Load("VspTests")
			// therefore fails with FileNotFoundException even though the file is right
			// there.
			string testsAssemblyPath = ResolveTestsAssemblyPath();
			if (string.IsNullOrEmpty(testsAssemblyPath))
			{
				Debug.Log("SelfTestRegistry: no '" + TestsAssemblyName + ".dll' was found next to the executable, "
					+ "so no test suite was registered.");
				return false;
			}

			// THE CONTEXT MATTERS: the engine is loaded by the native bridge into a
			// context of its own, and an assembly must be loaded into the SAME one to see
			// it. Loading this into the default context made it fail with
			// "Could not load file or assembly VspEngine" - the file is right there, the
			// context simply had no way to reach it. The engine own context is asked for
			// through its own type, and it is the context that knows how to resolve the
			// engine dependencies.
			AssemblyLoadContext testsLoadContext = AssemblyLoadContext.GetLoadContext(typeof(SelfTestRegistry).Assembly)
				?? AssemblyLoadContext.Default;

			Assembly testsAssembly;
			try
			{
				testsAssembly = testsLoadContext.LoadFromAssemblyPath(testsAssemblyPath);
			}
			catch (Exception loadFailure)
			{
				// NOT an error: a shipping run carries no tests, and a run that
				// carries none reporting nothing is the honest answer. It is said
				// once, in the log, rather than failing the run.
				Debug.Log("SelfTestRegistry: '" + testsAssemblyPath + "' could not be loaded, "
					+ "so no test suite was registered (" + loadFailure.GetType().Name + ").");
				return false;
			}

			// The registration is one static call the test assembly exposes. A missing
			// type or method is a BUILD mistake rather than a run-time condition, so it
			// is reported as an error - and only that one thing fails; the run goes on.
			Type? registrationType = testsAssembly.GetType(RegistrationTypeName);
			MethodInfo? registrationMethod = registrationType?.GetMethod(
				RegistrationMethodName, BindingFlags.Public | BindingFlags.Static);
			if (registrationMethod == null)
			{
				Debug.LogError("SelfTestRegistry: '" + TestsAssemblyName + "' has no public static "
					+ RegistrationTypeName + "." + RegistrationMethodName + "(); no suite was registered.");
				return false;
			}

			try
			{
				registrationMethod.Invoke(null, null);
			}
			catch (Exception registrationFailure)
			{
				// A reflection INVOKE wraps what the method threw, so the reason is one
				// level down: reporting the wrapper alone would say "an exception" and
				// nothing a reader could act on.
				Exception reportedFailure = registrationFailure.InnerException ?? registrationFailure;
				Debug.LogError("SelfTestRegistry: '" + RegistrationTypeName + "." + RegistrationMethodName
					+ "()' failed, so the suites it registers did not run ("
					+ reportedFailure.GetType().Name + ": " + reportedFailure.Message + ").");
				return false;
			}

			return true;
		}

		/// <summary>The suites a run has, in registration order.</summary>
		public static IReadOnlyList<SelfTestSuite> GetSuites() => registeredSuites;

		/// <summary>
		/// Where the test assembly would be: the directory the executable lives in,
		/// which is where every staged assembly of a run sits (Engine.Managed.dll, the game
		/// assembly and this one). Returns an empty string when there is no such file,
		/// which is the ordinary state of a shipping run.
		/// </summary>
		private static string ResolveTestsAssemblyPath()
		{
			string executablePath = Environment.ProcessPath ?? string.Empty;
			if (executablePath.Length == 0)
			{
				return string.Empty;
			}

			string? executableDirectory = System.IO.Path.GetDirectoryName(executablePath);
			if (string.IsNullOrEmpty(executableDirectory))
			{
				return string.Empty;
			}

			string candidatePath = System.IO.Path.Combine(executableDirectory, TestsAssemblyName + ".dll");
			return System.IO.File.Exists(candidatePath) ? candidatePath : string.Empty;
		}
	}
}
