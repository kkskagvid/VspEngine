using static Vsp.Shared.YamlLexer;
using static Vsp.Shared.YamlScalarParser;

namespace Vsp.Shared;

internal static class YamlParser
{
	/// <summary>Parses a document. Returns false with the line number on malformed input.</summary>
	public static bool TryParse(string text, out YamlNode root, out string errorText)
	{
		root = YamlNode.NewMapping();
		errorText = string.Empty;

		if (text == null)
		{
			errorText = "the document is empty";
			return false;
		}

		List<LineRecord> records = new List<LineRecord>();
		string[] rawLines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
		for (int lineIndex = 0; lineIndex < rawLines.Length; ++lineIndex)
		{
			string rawLine = rawLines[lineIndex];
			string withoutComment = StripComment(rawLine);
			if (withoutComment.Trim().Length == 0)
			{
				continue;
			}

			int indent = 0;
			while (indent < withoutComment.Length && withoutComment[indent] == ' ')
			{
				++indent;
			}

			if (indent < withoutComment.Length && withoutComment[indent] == '\t')
			{
				errorText = "line " + (lineIndex + 1) + ": a tab cannot indent YAML; use spaces";
				return false;
			}

			string lineText = withoutComment.Substring(indent).TrimEnd();
			if (lineText.Length == 0)
			{
				continue;
			}

			// A leading '---' opens the document and is ignored; a second one would
			// open another document, which this format does not have.
			if (lineText == "---")
			{
				if (records.Count == 0)
				{
					continue;
				}
				errorText = "line " + (lineIndex + 1) + ": a second '---' document marker is not allowed";
				return false;
			}

			records.Add(new LineRecord
			{
				Indent = indent,
				Text = lineText,
				LineNumber = lineIndex + 1,
			});
		}

		if (records.Count == 0)
		{
			errorText = "the document states nothing (only blank lines and comments)";
			return false;
		}

		int recordIndex = 0;
		try
		{
			root = ParseBlock(records, ref recordIndex, records[0].Indent);
		}
		catch (FormatException exception)
		{
			errorText = exception.Message;
			return false;
		}

		if (recordIndex < records.Count)
		{
			errorText = "line " + records[recordIndex].LineNumber + ": content does not line up with the rest of the document";
			return false;
		}

		return true;
	}

	private static YamlNode ParseBlock(List<LineRecord> records, ref int recordIndex, int indent)
	{
		LineRecord first = records[recordIndex];
		if (first.Indent != indent)
		{
			throw new FormatException("line " + first.LineNumber + ": content is indented inconsistently");
		}

		bool isSequence = IsSequenceEntry(first.Text);
		return isSequence ? ParseSequence(records, ref recordIndex, indent) : ParseMapping(records, ref recordIndex, indent);
	}

	private static YamlNode ParseMapping(List<LineRecord> records, ref int recordIndex, int indent)
	{
		YamlNode mapping = YamlNode.NewMapping();
		while (recordIndex < records.Count && records[recordIndex].Indent == indent)
		{
			LineRecord line = records[recordIndex];
			if (IsSequenceEntry(line.Text))
			{
				break;
			}

			if (!TrySplitMember(line.Text, out string key, out string valueText))
			{
				throw new FormatException("line " + line.LineNumber + ": expected 'key: value'");
			}

			// A duplicate key is refused: which of the two values wins would be a
			// reader's guess, and configuration does not guess.
			if (mapping.GetMember(key) != null)
			{
				throw new FormatException("line " + line.LineNumber + ": duplicate key '" + key + "'");
			}

			++recordIndex;
			YamlNode value = ParseMemberValue(records, ref recordIndex, indent, valueText);
			mapping.Members.Add(new KeyValuePair<string, YamlNode>(key, value));
		}

		if (recordIndex < records.Count && records[recordIndex].Indent > indent)
		{
			throw new FormatException("line " + records[recordIndex].LineNumber + ": this line is indented more than the mapping it belongs to");
		}

		return mapping;
	}

	private static YamlNode ParseMemberValue(List<LineRecord> records, ref int recordIndex, int indent, string valueText)
	{
		if (valueText.Length > 0)
		{
			return ParseInlineValue(valueText);
		}

		if (recordIndex >= records.Count)
		{
			return YamlNode.NewNull();
		}

		LineRecord nextLine = records[recordIndex];
		if (nextLine.Indent > indent)
		{
			return ParseBlock(records, ref recordIndex, nextLine.Indent);
		}

		// A sequence may sit at the SAME indent as the key that owns it.
		if (nextLine.Indent == indent && IsSequenceEntry(nextLine.Text))
		{
			return ParseSequence(records, ref recordIndex, indent);
		}

		return YamlNode.NewNull();
	}

	private static YamlNode ParseSequence(List<LineRecord> records, ref int recordIndex, int indent)
	{
		YamlNode sequence = YamlNode.NewSequence();
		while (recordIndex < records.Count && records[recordIndex].Indent == indent)
		{
			LineRecord line = records[recordIndex];
			if (!IsSequenceEntry(line.Text))
			{
				break;
			}

			string rawText = line.Text;
			int contentStart = 1;
			while (contentStart < rawText.Length && rawText[contentStart] == ' ')
			{
				++contentStart;
			}
			string content = rawText.Substring(contentStart);
			++recordIndex;

			if (content.Length == 0)
			{
				if (recordIndex < records.Count && records[recordIndex].Indent > indent)
				{
					sequence.Items.Add(ParseBlock(records, ref recordIndex, records[recordIndex].Indent));
				}
				else
				{
					sequence.Items.Add(YamlNode.NewNull());
				}
				continue;
			}

			if (content == "{}")
			{
				sequence.Items.Add(YamlNode.NewMapping());
				continue;
			}

			if (content == "[]")
			{
				sequence.Items.Add(YamlNode.NewSequence());
				continue;
			}

			if (TrySplitMember(content, out _, out _))
			{
				// A sequence of MAPPINGS: "- key: value" starts the first member on the
				// dash line, and the following members continue two columns deeper.
				int memberIndent = line.Indent + contentStart;
				List<LineRecord> memberRecords = new List<LineRecord>(records.Count - recordIndex + 1);
				memberRecords.Add(new LineRecord { Indent = memberIndent, Text = content, LineNumber = line.LineNumber });
				while (recordIndex < records.Count && records[recordIndex].Indent > line.Indent)
				{
					memberRecords.Add(records[recordIndex]);
					++recordIndex;
				}

				int memberRecordIndex = 0;
				sequence.Items.Add(ParseMapping(memberRecords, ref memberRecordIndex, memberIndent));
				continue;
			}

			sequence.Items.Add(ParseInlineValue(content));
		}

		if (recordIndex < records.Count && records[recordIndex].Indent > indent)
		{
			throw new FormatException("line " + records[recordIndex].LineNumber + ": this line is indented more than the sequence it belongs to");
		}

		return sequence;
	}
}
