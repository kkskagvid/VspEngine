using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace VspEditor.Serialization
{
	/// <summary>
	/// Writes a <see cref="YamlValue"/> back as YAML in the SAME subset the reader
	/// accepts, so a document the editor wrote is a document the editor can read:
	/// two-space indentation, block mappings and sequences, quoted scalars where a
	/// bare one would change meaning.
	///
	/// The quoting rule is the point of this class. A string that looks like a
	/// number, a boolean, an empty value, a comment or a structure has to be
	/// quoted or the round trip turns it into something else - so the writer asks
	/// exactly the question the reader would, and quotes when the answer would
	/// differ.
	///
	/// Nothing here throws: an unknown node kind is written as an empty scalar.
	/// </summary>
	public static class YamlWriter
	{
		private const string Indentation = "  ";

		/// <summary>Renders a document; the result ends with a newline.</summary>
		public static string ToYaml(YamlValue root)
		{
			StringBuilder builder = new StringBuilder(512);
			if (root != null)
			{
				WriteValue(builder, root, 0);
			}
			return builder.ToString();
		}

		private static void WriteValue(StringBuilder builder, YamlValue value, int depth)
		{
			if (value == null || value.IsScalar)
			{
				builder.Append(FormatScalar(value)).Append('\n');
				return;
			}

			if (value.IsMapping)
			{
				WriteMapping(builder, value, depth);
				return;
			}

			if (value.IsSequence)
			{
				WriteSequence(builder, value, depth);
			}
		}

		private static void WriteMapping(StringBuilder builder, YamlValue mapping, int depth)
		{
			WriteMappingMembers(builder, mapping, depth, firstMemberOnCurrentLine: false);
		}

		/// <summary>
		/// Writes every member of a mapping. With <paramref name="firstMemberOnCurrentLine"/>
		/// the first member continues the line already written (the "- " of a
		/// sequence item) and the rest are indented one level below it.
		/// </summary>
		private static void WriteMappingMembers(StringBuilder builder, YamlValue mapping, int depth, bool firstMemberOnCurrentLine)
		{
			for (int memberIndex = 0; memberIndex < mapping.MemberCount; ++memberIndex)
			{
				if (memberIndex > 0 || !firstMemberOnCurrentLine)
				{
					WriteIndentation(builder, depth);
				}

				KeyValuePair<string, YamlValue> member = mapping.Members[memberIndex];
				builder.Append(FormatScalar(YamlValue.NewString(member.Key))).Append(':');
				WriteMemberValue(builder, member.Value, depth);
			}
		}

		private static void WriteMemberValue(StringBuilder builder, YamlValue value, int depth)
		{
			if (value == null || value.IsScalar)
			{
				builder.Append(' ').Append(FormatScalar(value)).Append('\n');
				return;
			}

			if (value.IsMapping)
			{
				if (value.MemberCount == 0)
				{
					builder.Append(" {}\n");
					return;
				}
				builder.Append('\n');
				WriteMapping(builder, value, depth + 1);
				return;
			}

			if (value.IsSequence)
			{
				if (value.ItemCount == 0)
				{
					builder.Append(" []\n");
					return;
				}
				builder.Append('\n');
				WriteSequence(builder, value, depth + 1);
			}
		}

		private static void WriteSequence(StringBuilder builder, YamlValue sequence, int depth)
		{
			for (int itemIndex = 0; itemIndex < sequence.ItemCount; ++itemIndex)
			{
				YamlValue item = sequence.Items[itemIndex];
				WriteIndentation(builder, depth);
				builder.Append('-');

				if (item == null || item.IsScalar)
				{
					builder.Append(' ').Append(FormatScalar(item)).Append('\n');
					continue;
				}

				if (item.IsMapping)
				{
					if (item.MemberCount == 0)
					{
						builder.Append(" {}\n");
						continue;
					}

					// The item's first member continues the dash line, which is how a
					// person writes a list of records; the reader handles it by moving
					// the member to the column the dash put it in.
					builder.Append(' ');
					WriteMappingMembers(builder, item, depth + 1, firstMemberOnCurrentLine: true);
					continue;
				}

				if (item.IsSequence)
				{
					if (item.ItemCount == 0)
					{
						builder.Append(" []\n");
						continue;
					}
					builder.Append('\n');
					WriteSequence(builder, item, depth + 1);
				}
			}
		}

		private static void WriteIndentation(StringBuilder builder, int depth)
		{
			for (int level = 0; level < depth; ++level)
			{
				builder.Append(Indentation);
			}
		}

		/// <summary>
		/// A scalar as it has to be written: a number or a boolean as itself, a
		/// string quoted when a bare one would be read as something else.
		/// </summary>
		private static string FormatScalar(YamlValue? value)
		{
			if (value == null || value.ScalarType == YamlScalarType.Null)
			{
				return "~";
			}

			if (value.ScalarType == YamlScalarType.Boolean || value.ScalarType == YamlScalarType.Number)
			{
				return value.Scalar;
			}

			if (NeedsQuoting(value.Scalar))
			{
				return Quote(value.Scalar);
			}
			return value.Scalar;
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
				text[0] == '@' || text[0] == '`')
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
				if (character == '#' || character == '"' || character == '\\' || character == '\n' || character == '\t')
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
			for (int characterIndex = 0; characterIndex < text.Length; ++characterIndex)
			{
				char character = text[characterIndex];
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
	}
}
