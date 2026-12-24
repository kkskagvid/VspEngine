using static Vsp.Shared.YamlScalarParser;

namespace Vsp.Shared;

internal static class YamlLexer
{
	public static bool IsSequenceEntry(string text) =>
		text.Length > 0 && text[0] == '-' && (text.Length == 1 || text[1] == ' ');

	/// <summary>Removes a '#' comment, respecting quoted text.</summary>
	public static string StripComment(string line)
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
	public static bool TrySplitMember(string text, out string key, out string valueText)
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
}
