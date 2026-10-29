using System;
using System.Text;

using VspEngine.Serialization;

namespace VspTests
{
	/// <summary>
	/// ASKS THE YAML LAYER TO ANSWER FOR ITSELF.
	///
	/// The layer has no picture to look at, so it is tested the only way a codec
	/// can be: write a document, read it back, and compare. The interesting cases
	/// are the ones where a bare scalar would change meaning - a string that looks
	/// like a number, a string holding a ':' or a '#', an empty value - and the
	/// ones where a malformed document has to be REFUSED rather than guessed at.
	///
	/// Returns the number of checks that FAILED and fills <paramref name="reportText"/>
	/// with one line per check plus the summary, in the style the engine's other
	/// self-tests use.
	/// </summary>
	public static class YamlSelfTest
	{
		public static int Run(out string reportText)
		{
			StringBuilder report = new StringBuilder();
			int checkCount = 0;
			int failedCheckCount = 0;

			void Check(bool hasPassed, string description)
			{
				++checkCount;
				if (!hasPassed)
				{
					++failedCheckCount;
				}
				report.Append(hasPassed ? "  [PASS] " : "  [FAIL] ").Append(description).Append('\n');
			}

			// 1 - the three scalar types survive a round trip.
			YamlValue document = YamlValue.NewMapping()
				.Set("name", YamlValue.NewString("Assembly"))
				.Set("scale", YamlValue.NewNumber(1.5f))
				.Set("enabled", YamlValue.NewBoolean(true));
			YamlValue? reloaded = RoundTrip(document);
			Check(reloaded != null &&
				reloaded.GetMember("name")?.GetString() == "Assembly" &&
				reloaded.GetMember("scale") != null && reloaded.GetMember("scale")!.TryGetNumber(out float scaleValue) && scaleValue == 1.5f &&
				reloaded.GetMember("enabled") != null && reloaded.GetMember("enabled")!.TryGetBoolean(out bool enabledValue) && enabledValue,
				"a string, a number and a boolean survive a write/read round trip");

			// 2 - the member order a person wrote is the order that comes back.
			Check(reloaded != null &&
				reloaded.MemberCount == 3 &&
				string.Equals(reloaded.Members[0].Key, "name", StringComparison.Ordinal) &&
				string.Equals(reloaded.Members[1].Key, "scale", StringComparison.Ordinal) &&
				string.Equals(reloaded.Members[2].Key, "enabled", StringComparison.Ordinal),
				"a mapping keeps its member order through a round trip");

			// 3 - nested mappings keep their shape.
			YamlValue nested = YamlValue.NewMapping()
				.Set("project", YamlValue.NewMapping()
					.Set("name", YamlValue.NewString("Assembly"))
					.Set("generation", YamlValue.NewMapping().Set("platform", YamlValue.NewString("x64"))));
			YamlValue? nestedReloaded = RoundTrip(nested);
			Check(nestedReloaded != null &&
				nestedReloaded.GetMember("project")?.GetMember("generation")?.GetMember("platform")?.GetString() == "x64",
				"a nested mapping survives a round trip");

			// 4 - a block sequence of scalars.
			YamlValue sequence = YamlValue.NewMapping().Set("references",
				YamlValue.NewSequence().Add(YamlValue.NewString("a")).Add(YamlValue.NewString("b")).Add(YamlValue.NewString("c")));
			YamlValue? sequenceReloaded = RoundTrip(sequence);
			Check(sequenceReloaded != null &&
				sequenceReloaded.GetMember("references")?.ItemCount == 3 &&
				sequenceReloaded.GetMember("references")?.GetItem(1)?.GetString() == "b",
				"a block sequence of scalars survives a round trip");

			// 5 - a block sequence of mappings, which is the shape every record list
			//     in the editor uses.
			YamlValue records = YamlValue.NewMapping().Set("records", YamlValue.NewSequence()
				.Add(YamlValue.NewMapping().Set("type", YamlValue.NewString("GameObject")).Set("layer", YamlValue.NewInteger(0)))
				.Add(YamlValue.NewMapping().Set("type", YamlValue.NewString("Material")).Set("layer", YamlValue.NewInteger(2))));
			YamlValue? recordsReloaded = RoundTrip(records);
			Check(recordsReloaded != null &&
				recordsReloaded.GetMember("records")?.ItemCount == 2 &&
				recordsReloaded.GetMember("records")?.GetItem(0)?.GetMember("type")?.GetString() == "GameObject" &&
				recordsReloaded.GetMember("records")?.GetItem(1)?.GetMember("layer") != null &&
				recordsReloaded.GetMember("records")!.GetItem(1)!.GetMember("layer")!.TryGetInteger(out int secondLayer) && secondLayer == 2,
				"a block sequence of mappings survives a round trip");

			// 6 - a string that holds YAML's own punctuation comes back exactly.
			const string punctuated = "a: b # c \"d\" \\ e";
			YamlValue? punctuatedReloaded = RoundTrip(YamlValue.NewMapping().Set("value", YamlValue.NewString(punctuated)));
			Check(punctuatedReloaded?.GetMember("value")?.GetString() == punctuated,
				"a string holding ':', '#' and quotes survives a round trip");

			// 7 - a string that LOOKS like a number is written quoted, so the round
			//     trip does not turn it into one.
			YamlValue? looksNumericReloaded = RoundTrip(YamlValue.NewMapping().Set("version", YamlValue.NewString("1.5")));
			Check(looksNumericReloaded?.GetMember("version")?.ScalarType == YamlScalarType.String,
				"a string that looks like a number is quoted and stays a string");

			// 8 - the two empty containers the writer emits as flow literals.
			YamlValue? emptyContainersReloaded = RoundTrip(YamlValue.NewMapping()
				.Set("emptyMapping", YamlValue.NewMapping())
				.Set("emptySequence", YamlValue.NewSequence()));
			Check(emptyContainersReloaded?.GetMember("emptyMapping")?.IsMapping == true &&
				emptyContainersReloaded.GetMember("emptySequence")?.IsSequence == true &&
				emptyContainersReloaded.GetMember("emptySequence")!.ItemCount == 0,
				"an empty mapping and an empty sequence survive a round trip");

			// 9 - a malformed document is refused, not half-read.
			bool malformedRefused = !YamlReader.TryParse("project:\n  name: x\n bad indent: y", out YamlValue _, out string _);
			Check(malformedRefused, "a malformed document is refused");

			// 10 - and the refusal says WHICH line is wrong.
			YamlReader.TryParse("project:\n  name: x\n bad indent: y", out YamlValue _, out string malformedError);
			Check(malformedError.Contains("line 3", StringComparison.Ordinal),
				"a refusal names the line it refused");

			// 11 - a tab cannot indent YAML.
			Check(!YamlReader.TryParse("project:\n\tname: x", out YamlValue _, out string tabError) &&
				tabError.Contains("tab", StringComparison.OrdinalIgnoreCase),
				"a tab used for indentation is refused with the reason");

			// 12 - an empty document is refused.
			Check(!YamlReader.TryParse("", out YamlValue _, out string _),
				"an empty document is refused");

			report.Append("SUMMARY: ").Append(checkCount - failedCheckCount).Append(" of ").Append(checkCount).Append(" check(s) passed\n");
			reportText = report.ToString();
			return failedCheckCount;
		}

		private static YamlValue? RoundTrip(YamlValue document)
		{
			string yaml = YamlWriter.ToYaml(document);
			return YamlReader.TryParse(yaml, out YamlValue root, out string _) ? root : null;
		}
	}
}
