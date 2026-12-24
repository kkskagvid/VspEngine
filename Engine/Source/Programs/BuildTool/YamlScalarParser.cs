using System.Globalization;
using System.Text;

namespace Vsp.Shared;

internal static class YamlScalarParser
{
	public static YamlNode ParseInlineValue(string text)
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

	public static bool TryUnquote(string text, out string unquotedText, out bool wasQuoted)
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
