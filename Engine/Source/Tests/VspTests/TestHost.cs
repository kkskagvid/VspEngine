using System;
using System.Collections.Generic;
using System.Text;

namespace VspTests
{
	/// <summary>
	/// THE TEST IMAGE'S entry point. The runtime no longer carries a test registry or
	/// a start-up self-test hook; a harness that wants the managed suites asks this
	/// assembly to run them and reads the exit code (0 = every check passed).
	/// </summary>
	public static class TestHost
	{
		/// <summary>Registers every suite and runs it, printing each report.</summary>
		public static int RunAll()
		{
			RegisteredTests.RegisterAll();

			int failedCheckCount = 0;
			IReadOnlyList<VspEngine.SelfTestSuite> suites = VspEngine.SelfTestRegistry.GetSuites();
			for (int suiteIndex = 0; suiteIndex < suites.Count; ++suiteIndex)
			{
				VspEngine.SelfTestSuite suite = suites[suiteIndex];
				StringBuilder report = new StringBuilder();
				failedCheckCount += suite.Run(reportText => report.Append(reportText));
				Console.WriteLine("=== " + suite.Name);
				Console.WriteLine(report.ToString());
			}

			Console.WriteLine("TOTAL FAILED CHECKS: " + failedCheckCount);
			return failedCheckCount == 0 ? 0 : 1;
		}
	}
}
