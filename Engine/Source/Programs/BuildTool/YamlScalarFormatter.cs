using System.Globalization;
using System.Text;

namespace Vsp.Shared;

internal static class YamlScalarFormatter
{
	/// <summary>A scalar as it must be written: bare when safe, quoted when a reader could take it for something else.</summary>
	public static string FormatScalar(YamlNode value)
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
}
