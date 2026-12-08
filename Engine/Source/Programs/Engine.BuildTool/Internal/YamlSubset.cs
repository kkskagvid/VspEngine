using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace VspEngine.BuildTool
{
	/// <summary>What a YAML node IS.</summary>
	internal enum YamlKind
	{
		Scalar = 0,
		Mapping = 1,
		Sequence = 2,
	}

	/// <summary>What a scalar's text MEANS when it is not quoted.</summary>
	internal enum YamlScalarType
	{
		Null = 0,
		String = 1,
		Boolean = 2,
		Number = 3,
	}

	/// <summary>
	/// ONE NODE OF A YAML DOCUMENT: a scalar, a mapping (keys to values, in the
	/// order they were written) or a sequence (values, in order).
	///
	/// THE SUBSET IS THE REPOSITORY'S CONTRACT (docs/Yaml-Configuration.md): block
	/// mappings and sequences, quoted and plain scalars, comments, empty [] and {}.
	/// Anchors, aliases, tags, non-empty flow collections and multi-document files
	/// are NOT part of it and are refused by the reader rather than half-read.
	///
	/// The build tool keeps its own copy of this codec because it may not reference
	/// Engine.Managed: a build tool that needs the engine it builds is not a tool.
	/// The behavior is kept identical to the managed codec, which is what lets the
	/// tool read the same authored documents the runtime reads.
	/// </summary>
	internal sealed class YamlNode
	{
		private YamlNode(YamlKind kind)
		{
			Kind = kind;
		}

		public YamlKind Kind { get; }

		/// <summary>The logical text of a scalar (quotes already removed).</summary>
		public string Scalar { get; private set; } = string.Empty;

		/// <summary>What the scalar's text means when it was not quoted.</summary>
		public YamlScalarType ScalarType { get; private set; } = YamlScalarType.Null;

		public List<KeyValuePair<string, YamlNode>> Members { get; } = new List<KeyValuePair<string, YamlNode>>();

		public List<YamlNode> Items { get; } = new List<YamlNode>();

		public bool IsScalar => Kind == YamlKind.Scalar;
		public bool IsMapping => Kind == YamlKind.Mapping;
		public bool IsSequence => Kind == YamlKind.Sequence;
		public int MemberCount => Members.Count;
		public int ItemCount => Items.Count;

		public static YamlNode NewMapping() => new YamlNode(YamlKind.Mapping);

		public static YamlNode NewSequence() => new YamlNode(YamlKind.Sequence);

		/// <summary>A scalar whose text is a STRING (a version number written this way is quoted on output).</summary>
		public static YamlNode NewScalar(string text) =>
			new YamlNode(YamlKind.Scalar) { Scalar = text ?? string.Empty, ScalarType = YamlScalarType.String };

		public static YamlNode NewString(string text) => NewScalar(text);

		public static YamlNode NewBoolean(bool value) =>
			new YamlNode(YamlKind.Scalar)
			{
				Scalar = value ? "true" : "false",
				ScalarType = YamlScalarType.Boolean,
			};

		public static YamlNode NewNumber(float value) =>
			new YamlNode(YamlKind.Scalar)
			{
				Scalar = value.ToString("R", CultureInfo.InvariantCulture),
				ScalarType = YamlScalarType.Number,
			};

		public static YamlNode NewInteger(long value) =>
			new YamlNode(YamlKind.Scalar)
			{
				Scalar = value.ToString(CultureInfo.InvariantCulture),
				ScalarType = YamlScalarType.Number,
			};

		public static YamlNode NewNull() =>
			new YamlNode(YamlKind.Scalar) { Scalar = string.Empty, ScalarType = YamlScalarType.Null };

		/// <summary>A scalar the READER produced: its type is what the unquoted text looks like.</summary>
		internal static YamlNode NewParsedScalar(string text, bool wasQuoted)
		{
			YamlNode value = new YamlNode(YamlKind.Scalar) { Scalar = text ?? string.Empty };
			value.ScalarType = wasQuoted ? YamlScalarType.String : ClassifyScalar(value.Scalar);
			return value;
		}

		private static YamlScalarType ClassifyScalar(string text)
		{
			if (text.Length == 0 || text == "~" || text == "null")
			{
				return YamlScalarType.Null;
			}
			if (bool.TryParse(text, out _))
			{
				return YamlScalarType.Boolean;
			}
			if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
			{
				return YamlScalarType.Number;
			}
			return YamlScalarType.String;
		}

		/// <summary>Sets a member, replacing one of the same name in place.</summary>
		public YamlNode Set(string key, YamlNode value)
		{
			if (string.IsNullOrEmpty(key) || value == null)
			{
				return this;
			}

			for (int memberIndex = 0; memberIndex < Members.Count; ++memberIndex)
			{
				if (string.Equals(Members[memberIndex].Key, key, StringComparison.Ordinal))
				{
					Members[memberIndex] = new KeyValuePair<string, YamlNode>(key, value);
					return this;
				}
			}

			Members.Add(new KeyValuePair<string, YamlNode>(key, value));
			return this;
		}

		public YamlNode Add(YamlNode value)
		{
			if (value != null)
			{
				Items.Add(value);
			}
			return this;
		}

		/// <summary>The member with the given name, or null.</summary>
		public YamlNode? GetMember(string key)
		{
			if (string.IsNullOrEmpty(key))
			{
				return null;
			}

			for (int memberIndex = 0; memberIndex < Members.Count; ++memberIndex)
			{
				if (string.Equals(Members[memberIndex].Key, key, StringComparison.Ordinal))
				{
					return Members[memberIndex].Value;
				}
			}
			return null;
		}

		/// <summary>The item at the given position, or null.</summary>
		public YamlNode? GetItem(int itemIndex) =>
			itemIndex >= 0 && itemIndex < Items.Count ? Items[itemIndex] : null;

		public string GetString(string fallback = "") => IsScalar ? Scalar : fallback;

		public bool TryGetBoolean(out bool value)
		{
			value = false;
			return IsScalar && bool.TryParse(Scalar, out value);
		}

		public bool TryGetNumber(out float value)
		{
			value = 0.0f;
			return IsScalar && float.TryParse(Scalar, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
		}

		public bool TryGetInteger(out int value)
		{
			value = 0;
			return IsScalar && int.TryParse(Scalar, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
		}

		public bool TryGetLong(out long value)
		{
			value = 0;
			return IsScalar && long.TryParse(Scalar, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
		}
	}

	/// <summary>
	/// READS AND WRITES the repository's YAML configuration subset
	/// (docs/Yaml-Configuration.md).
	///
	/// The reader reports a malformed document WITH ITS LINE NUMBER and refuses it;
	/// it never guesses, because a document a reader guesses about is how a
	/// configuration file silently becomes something else. Duplicate keys, tabs
	/// used for indentation, a second '---' document marker and non-empty flow
	/// collections are refusals; a leading '---' marker, comments and the two empty
	/// flow literals [] and {} are accepted.
	///
	/// Nothing throws: a malformed document comes back as false with the reason in
	/// <c>errorText</c>.
	/// </summary>
	internal static class YamlSubset
	{
		private const string Indentation = "  ";

		private sealed class LineRecord
		{
			public int Indent { get; init; }

			public string Text { get; init; } = string.Empty;

			public int LineNumber { get; init; }
		}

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

		/// <summary>Writes the document in the contract's block style (two-space indentation).</summary>
		public static string ToYaml(YamlNode root)
		{
			StringBuilder builder = new StringBuilder(512);
			WriteValue(builder, root, 0);
			return builder.ToString();
		}

		private static void WriteValue(StringBuilder builder, YamlNode value, int depth)
		{
			if (value.Kind == YamlKind.Mapping)
			{
				WriteMapping(builder, value, depth);
			}
			else if (value.Kind == YamlKind.Sequence)
			{
				WriteSequence(builder, value, depth);
			}
			else
			{
				builder.Append(FormatScalar(value)).Append('\n');
			}
		}

		private static void WriteMapping(StringBuilder builder, YamlNode mapping, int depth)
		{
			foreach (KeyValuePair<string, YamlNode> member in mapping.Members)
			{
				WriteIndentation(builder, depth);
				builder.Append(FormatScalar(YamlNode.NewString(member.Key))).Append(':');
				WriteMemberValue(builder, member.Value, depth);
			}
		}

		private static void WriteMappingMembers(StringBuilder builder, YamlNode mapping, int depth, bool firstMemberOnCurrentLine)
		{
			for (int memberIndex = 0; memberIndex < mapping.Members.Count; ++memberIndex)
			{
				if (memberIndex > 0 || !firstMemberOnCurrentLine)
				{
					WriteIndentation(builder, depth);
				}

				KeyValuePair<string, YamlNode> member = mapping.Members[memberIndex];
				builder.Append(FormatScalar(YamlNode.NewString(member.Key))).Append(':');
				WriteMemberValue(builder, member.Value, depth);
			}
		}

		private static void WriteMemberValue(StringBuilder builder, YamlNode value, int depth)
		{
			if (value.Kind == YamlKind.Scalar)
			{
				builder.Append(' ').Append(FormatScalar(value)).Append('\n');
				return;
			}

			if (value.Kind == YamlKind.Mapping)
			{
				if (value.MemberCount == 0)
				{
					builder.Append(" {}\n");
					return;
				}
				builder.Append('\n');
				WriteMappingMembers(builder, value, depth + 1, false);
				return;
			}

			if (value.ItemCount == 0)
			{
				builder.Append(" []\n");
				return;
			}
			builder.Append('\n');
			WriteSequence(builder, value, depth + 1);
		}

		private static void WriteSequence(StringBuilder builder, YamlNode sequence, int depth)
		{
			foreach (YamlNode item in sequence.Items)
			{
				WriteIndentation(builder, depth);
				builder.Append('-');

				if (item.Kind == YamlKind.Scalar)
				{
					builder.Append(' ').Append(FormatScalar(item)).Append('\n');
					continue;
				}

				if (item.Kind == YamlKind.Mapping)
				{
					if (item.MemberCount == 0)
					{
						builder.Append(" {}\n");
						continue;
					}
					// A mapping item starts on its dash line; the reader moves the first
					// member to the column the dash put it in.
					builder.Append(' ');
					WriteMappingMembers(builder, item, depth + 1, true);
					continue;
				}

				if (item.ItemCount == 0)
				{
					builder.Append(" []\n");
					continue;
				}
				builder.Append('\n');
				WriteSequence(builder, item, depth + 1);
			}
		}

		private static void WriteIndentation(StringBuilder builder, int depth)
		{
			for (int level = 0; level < depth; ++level)
			{
				builder.Append(Indentation);
			}
		}

		/// <summary>A scalar as it must be written: bare when safe, quoted when a reader could take it for something else.</summary>
		private static string FormatScalar(YamlNode value)
		{
			if (value == null || value.ScalarType == YamlScalarType.Null)
			{
				return "~";
			}

			if (value.ScalarType == YamlScalarType.Boolean || value.ScalarType == YamlScalarType.Number)
			{
				return value.Scalar;
			}

			return NeedsQuoting(value.Scalar) ? Quote(value.Scalar) : value.Scalar;
		}

		private static bool NeedsQuoting(string text)
		{
			if (text.Length == 0)
			{
				return true;
			}
			if (text != text.Trim())
			{
				return true;
			}
			if (text == "~" || text == "null" || text == "{}" || text == "[]")
			{
				return true;
			}
			if (bool.TryParse(text, out _))
			{
				return true;
			}
			if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
			{
				return true;
			}
			if (text[0] == '-' || text[0] == '#' || text[0] == '*' || text[0] == '&' ||
				text[0] == '!' || text[0] == '|' || text[0] == '>' || text[0] == '%' ||
				text[0] == '@' || text[0] == '\u0060')
			{
				return true;
			}

			for (int characterIndex = 0; characterIndex < text.Length; ++characterIndex)
			{
				char character = text[characterIndex];
				if (character == ':' && (characterIndex + 1 >= text.Length || text[characterIndex + 1] == ' '))
				{
					return true;
				}
				if (character == '#' || character == '"' || character == '\\' ||
					character == '\n' || character == '\t')
				{
					return true;
				}
			}
			return false;
		}

		private static string Quote(string text)
		{
			StringBuilder builder = new StringBuilder(text.Length + 2);
			builder.Append('"');
			foreach (char character in text)
			{
				switch (character)
				{
					case '"': builder.Append("\\\""); break;
					case '\\': builder.Append("\\\\"); break;
					case '\n': builder.Append("\\n"); break;
					case '\r': builder.Append("\\r"); break;
					case '\t': builder.Append("\\t"); break;
					default: builder.Append(character); break;
				}
			}
			builder.Append('"');
			return builder.ToString();
		}

		private static bool IsSequenceEntry(string text) =>
			text.Length > 0 && text[0] == '-' && (text.Length == 1 || text[1] == ' ');

		/// <summary>Removes a '#' comment, respecting quoted text.</summary>
		private static string StripComment(string line)
		{
			bool isInSingleQuotes = false;
			bool isInDoubleQuotes = false;
			for (int characterIndex = 0; characterIndex < line.Length; ++characterIndex)
			{
				char character = line[characterIndex];
				if (character == '\'' && !isInDoubleQuotes)
				{
					isInSingleQuotes = !isInSingleQuotes;
					continue;
				}
				if (character == '"' && !isInSingleQuotes)
				{
					isInDoubleQuotes = !isInDoubleQuotes;
					continue;
				}
				if (character == '#' && !isInSingleQuotes && !isInDoubleQuotes &&
					(characterIndex == 0 || line[characterIndex - 1] == ' ' || line[characterIndex - 1] == '\t'))
				{
					return line.Substring(0, characterIndex).TrimEnd();
				}
			}
			return line;
		}

		/// <summary>Splits "key: value" at the ':' that ends the key.</summary>
		private static bool TrySplitMember(string text, out string key, out string valueText)
		{
			key = string.Empty;
			valueText = string.Empty;

			bool isInSingleQuotes = false;
			bool isInDoubleQuotes = false;
			for (int characterIndex = 0; characterIndex < text.Length; ++characterIndex)
			{
				char character = text[characterIndex];
				if (character == '\'' && !isInDoubleQuotes)
				{
					isInSingleQuotes = !isInSingleQuotes;
					continue;
				}
				if (character == '"' && !isInSingleQuotes)
				{
					isInDoubleQuotes = !isInDoubleQuotes;
					continue;
				}
				if (character != ':' || isInSingleQuotes || isInDoubleQuotes)
				{
					continue;
				}

				bool endsKey = characterIndex + 1 >= text.Length || text[characterIndex + 1] == ' ';
				if (!endsKey)
				{
					continue;
				}

				string rawKey = text.Substring(0, characterIndex).Trim();
				if (rawKey.Length == 0)
				{
					return false;
				}

				key = TryUnquote(rawKey, out string unquotedKey, out bool _) ? unquotedKey : rawKey;
				valueText = text.Substring(characterIndex + 1).Trim();
				return true;
			}
			return false;
		}

		private static YamlNode ParseInlineValue(string text)
		{
			if (text == "{}")
			{
				return YamlNode.NewMapping();
			}
			if (text == "[]")
			{
				return YamlNode.NewSequence();
			}

			if (TryUnquote(text, out string unquotedText, out bool wasQuoted))
			{
				return YamlNode.NewParsedScalar(unquotedText, wasQuoted);
			}

			return YamlNode.NewParsedScalar(text, false);
		}

		private static bool TryUnquote(string text, out string unquotedText, out bool wasQuoted)
		{
			unquotedText = text;
			wasQuoted = false;

			if (text.Length < 2)
			{
				return false;
			}

			if (text[0] == '"' && text[text.Length - 1] == '"')
			{
				unquotedText = UnescapeDoubleQuoted(text.Substring(1, text.Length - 2));
				wasQuoted = true;
				return true;
			}

			if (text[0] == '\'' && text[text.Length - 1] == '\'')
			{
				unquotedText = text.Substring(1, text.Length - 2).Replace("''", "'");
				wasQuoted = true;
				return true;
			}

			return false;
		}

		private static string UnescapeDoubleQuoted(string text)
		{
			StringBuilder builder = new StringBuilder(text.Length);
			for (int characterIndex = 0; characterIndex < text.Length; ++characterIndex)
			{
				char character = text[characterIndex];
				if (character != '\\' || characterIndex + 1 >= text.Length)
				{
					builder.Append(character);
					continue;
				}

				char escape = text[++characterIndex];
				switch (escape)
				{
					case 'n': builder.Append('\n'); break;
					case 't': builder.Append('\t'); break;
					case 'r': builder.Append('\r'); break;
					case '"': builder.Append('"'); break;
					case '\\': builder.Append('\\'); break;
					case 'u':
						// The contract states the \uXXXX escape; a malformed one keeps the
						// text it could read instead of swallowing the rest of the line.
						if (characterIndex + 4 < text.Length &&
							int.TryParse(text.Substring(characterIndex + 1, 4),
								NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int codePoint))
						{
							builder.Append((char)codePoint);
							characterIndex += 4;
						}
						else
						{
							builder.Append('u');
						}
						break;
					default: builder.Append(escape); break;
				}
			}
			return builder.ToString();
		}
	}
}
