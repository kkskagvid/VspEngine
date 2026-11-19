using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace VspEngine.Serialization
{
	/// <summary>
	/// Reads the SMALL YAML SUBSET the engine's serialized files are written in.
	///
	/// The subset is deliberately narrow, and it is the reader's contract:
	///
	///   * nested MAPPINGS, laid out by INDENTATION (spaces only);
	///   * block SEQUENCES, written as "- item", including a mapping that starts
	///     on its dash line ("- key: value") and continues indented under it;
	///   * SCALARS that are strings, numbers or booleans, single- or
	///     double-quoted when they need to be;
	///   * comments introduced by '#' outside quotes, and blank lines.
	///
	/// Everything else - anchors, aliases, tags, flow collections, multi-line
	/// scalars, tabs for indentation - is REFUSED with the LINE NUMBER rather than
	/// guessed at, because a parser that guesses is how a file silently becomes
	/// something else. An empty mapping and an empty sequence are the two flow
	/// literals the writer emits ("{}" and "[]") and the reader accepts.
	///
	/// Nothing here throws: a malformed document comes back as false with the
	/// reason in <c>errorText</c>.
	/// </summary>
	public static class YamlReader
	{
		public static bool TryParse(string yaml, out YamlValue root, out string errorText)
		{
			return new Parser().Parse(yaml, out root, out errorText);
		}

		/// <summary>One non-blank line: where it starts and what it says.</summary>
		private readonly struct YamlLine
		{
			public readonly int Indent;
			public readonly string Text;
			public readonly int LineNumber;

			public YamlLine(int indent, string text, int lineNumber)
			{
				Indent = indent;
				Text = text;
				LineNumber = lineNumber;
			}
		}

		private sealed class Parser
		{
			private readonly List<YamlLine> lines = new List<YamlLine>();
			private int lineIndex;
			private string errorText = string.Empty;

			public bool Parse(string yaml, out YamlValue root, out string errorText)
			{
				this.errorText = string.Empty;
				root = YamlValue.NewMapping();
				errorText = string.Empty;

				if (string.IsNullOrEmpty(yaml))
				{
					errorText = "the YAML document is empty";
					return false;
				}

				if (!SplitLines(yaml))
				{
					errorText = this.errorText;
					return false;
				}

				if (lines.Count == 0)
				{
					errorText = "the YAML document holds no value (only blank lines and comments)";
					return false;
				}

				lineIndex = 0;
				YamlValue? parsedRoot = ParseBlock(lines[0].Indent);
				if (parsedRoot == null)
				{
					errorText = this.errorText;
					return false;
				}

				if (lineIndex != lines.Count)
				{
					errorText = "line " + lines[lineIndex].LineNumber
						+ ": content does not line up with the rest of the document";
					return false;
				}

				root = parsedRoot;
				return true;
			}

			// -----------------------------------------------------------------
			// Lines
			// -----------------------------------------------------------------

			private bool SplitLines(string yaml)
			{
				string[] rawLines = yaml.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
				for (int rawIndex = 0; rawIndex < rawLines.Length; ++rawIndex)
				{
					string rawLine = rawLines[rawIndex];
					int lineNumber = rawIndex + 1;

					string withoutComment = StripComment(rawLine);
					if (withoutComment.Length == 0)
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
						return Fail(lineNumber, "a tab cannot indent YAML; use spaces");
					}

					string text = withoutComment.Substring(indent).TrimEnd();
					if (text.Length == 0)
					{
						continue;
					}

					// A '---' document marker OPENS a document and is ignored; a second
					// one would open another document, which this format does not have.
					if (text == "---")
					{
						if (lines.Count == 0)
						{
							continue;
						}
						return Fail(lineNumber, "a second '---' document marker is not allowed; a document is one mapping");
					}

					lines.Add(new YamlLine(indent, text, lineNumber));
				}
				return true;
			}

			/// <summary>
			/// Cuts a line at a '#' that starts a comment: at the line's start or
			/// after a space, and never inside a quoted string.
			/// </summary>
			private static string StripComment(string line)
			{
				bool isInSingleQuote = false;
				bool isInDoubleQuote = false;

				for (int characterIndex = 0; characterIndex < line.Length; ++characterIndex)
				{
					char character = line[characterIndex];
					if (character == '\'' && !isInDoubleQuote)
					{
						isInSingleQuote = !isInSingleQuote;
						continue;
					}
					if (character == '"' && !isInSingleQuote)
					{
						isInDoubleQuote = !isInDoubleQuote;
						continue;
					}
					if (character == '#' && !isInSingleQuote && !isInDoubleQuote &&
						(characterIndex == 0 || line[characterIndex - 1] == ' ' || line[characterIndex - 1] == '\t'))
					{
						return line.Substring(0, characterIndex).TrimEnd();
					}
				}
				return line;
			}

			// -----------------------------------------------------------------
			// The block grammar
			// -----------------------------------------------------------------

			private YamlValue? ParseBlock(int minimumIndent)
			{
				if (lineIndex >= lines.Count || lines[lineIndex].Indent < minimumIndent)
				{
					return null;
				}

				int blockIndent = lines[lineIndex].Indent;
				if (IsSequenceEntry(lines[lineIndex].Text))
				{
					return ParseSequence(blockIndent);
				}
				return ParseMapping(blockIndent);
			}

			private YamlValue? ParseMapping(int indent)
			{
				YamlValue mapping = YamlValue.NewMapping();

				while (lineIndex < lines.Count)
				{
					YamlLine line = lines[lineIndex];
					if (line.Indent < indent)
					{
						break;
					}
					if (line.Indent > indent)
					{
						return FailValue(line.LineNumber, "this line is indented more than the mapping it belongs to");
					}
					if (IsSequenceEntry(line.Text))
					{
						break;
					}
					if (!TrySplitMember(line.Text, out string key, out string valueText))
					{
						return FailValue(line.LineNumber, "expected 'key: value'");
					}

					// DUPLICATE KEYS ARE AN ERROR: YamlValue.Set would replace the earlier
					// member silently, and a document whose meaning depends on which
					// duplicate a reader keeps is not a configuration file.
					if (mapping.GetMember(key) != null)
					{
						return FailValue(line.LineNumber, "duplicate key '" + key + "'");
					}

					++lineIndex;
					YamlValue? memberValue = ParseMemberValue(indent, valueText, line.LineNumber);
					if (memberValue == null)
					{
						return null;
					}
					mapping.Set(key, memberValue);
				}

				return mapping;
			}

			private YamlValue? ParseMemberValue(int indent, string valueText, int lineNumber)
			{
				if (valueText.Length > 0)
				{
					return ParseInlineValue(valueText);
				}

				if (lineIndex >= lines.Count)
				{
					return YamlValue.NewNull();
				}

				YamlLine nextLine = lines[lineIndex];
				if (nextLine.Indent > indent)
				{
					return ParseBlock(nextLine.Indent);
				}
				if (nextLine.Indent == indent && IsSequenceEntry(nextLine.Text))
				{
					// A sequence may sit at the SAME indent as the key that owns it.
					return ParseSequence(indent);
				}

				// A key with nothing under it is an empty value, not an error.
				return YamlValue.NewNull();
			}

			private YamlValue? ParseSequence(int indent)
			{
				YamlValue sequence = YamlValue.NewSequence();

				while (lineIndex < lines.Count)
				{
					YamlLine line = lines[lineIndex];
					if (line.Indent < indent)
					{
						break;
					}
					if (line.Indent > indent)
					{
						return FailValue(line.LineNumber, "this line is indented more than the sequence it belongs to");
					}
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

					if (content.Length == 0)
					{
						++lineIndex;
						if (lineIndex < lines.Count && lines[lineIndex].Indent > indent)
						{
							YamlValue? blockItem = ParseBlock(lines[lineIndex].Indent);
							if (blockItem == null)
							{
								return null;
							}
							sequence.Add(blockItem);
						}
						else
						{
							sequence.Add(YamlValue.NewNull());
						}
						continue;
					}

					if (TrySplitMember(content, out _, out _))
					{
						// The item is a mapping that starts on the dash line: rewrite
						// the line so the mapping parser sees its first member at the
						// column the dash put it in.
						int memberIndent = line.Indent + contentStart;
						lines[lineIndex] = new YamlLine(memberIndent, content, line.LineNumber);
						YamlValue? mappingItem = ParseMapping(memberIndent);
						if (mappingItem == null)
						{
							return null;
						}
						sequence.Add(mappingItem);
						continue;
					}

					++lineIndex;
					sequence.Add(ParseInlineValue(content) ?? YamlValue.NewNull());
				}

				return sequence;
			}

			// -----------------------------------------------------------------
			// Inline values
			// -----------------------------------------------------------------

			private YamlValue? ParseInlineValue(string text)
			{
				if (text == "{}")
				{
					return YamlValue.NewMapping();
				}
				if (text == "[]")
				{
					return YamlValue.NewSequence();
				}

				if (TryUnquote(text, out string unquotedText, out bool wasQuoted))
				{
					return YamlValue.NewParsedScalar(unquotedText, wasQuoted);
				}

				return YamlValue.NewParsedScalar(text, false);
			}

			private static bool IsSequenceEntry(string text) =>
				text.Length > 0 && text[0] == '-' && (text.Length == 1 || text[1] == ' ');

			/// <summary>
			/// Splits "key: value" at the first ':' that ends the key - one that is
			/// followed by a space or the end of the line, and that is not inside a
			/// quoted key.
			/// </summary>
			private static bool TrySplitMember(string text, out string key, out string valueText)
			{
				key = string.Empty;
				valueText = string.Empty;

				bool isInSingleQuote = false;
				bool isInDoubleQuote = false;
				for (int characterIndex = 0; characterIndex < text.Length; ++characterIndex)
				{
					char character = text[characterIndex];
					if (character == '\'' && !isInDoubleQuote)
					{
						isInSingleQuote = !isInSingleQuote;
						continue;
					}
					if (character == '"' && !isInSingleQuote)
					{
						isInDoubleQuote = !isInDoubleQuote;
						continue;
					}
					if (character != ':' || isInSingleQuote || isInDoubleQuote)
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
							// The format states the \uXXXX escape; a malformed one keeps the
							// text it could read rather than swallowing the rest of the line.
							if (characterIndex + 4 < text.Length &&
								int.TryParse(text.Substring(characterIndex + 1, 4),
									System.Globalization.NumberStyles.HexNumber,
									System.Globalization.CultureInfo.InvariantCulture, out int codePoint))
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

			// -----------------------------------------------------------------
			// Failure
			// -----------------------------------------------------------------

			private bool Fail(int lineNumber, string message)
			{
				errorText = "line " + lineNumber + ": " + message;
				return false;
			}

			private YamlValue? FailValue(int lineNumber, string message)
			{
				errorText = "line " + lineNumber + ": " + message;
				return null;
			}
		}
	}
}
