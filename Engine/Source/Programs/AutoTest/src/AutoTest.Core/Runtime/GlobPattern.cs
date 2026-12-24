using System.Text;
using System.Text.RegularExpressions;

namespace AutoTest.Core.Runtime;

/// <summary>Small, culture-independent glob matcher used by selectors and file discovery.</summary>
public static class GlobPattern
{
    public static bool IsMatch(string pattern, string value)
    {
        try
        {
            return Regex.IsMatch(value, ToRegex(pattern), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    public static string ToRegex(string pattern)
    {
        var builder = new StringBuilder("^");
        for (int index = 0; index < pattern.Length; index++)
        {
            char current = pattern[index];
            switch (current)
            {
                case '*':
                    if (index + 1 < pattern.Length && pattern[index + 1] == '*')
                    {
                        index++;
                        if (index + 1 < pattern.Length && pattern[index + 1] == '/')
                        {
                            index++;
                            builder.Append("(?:.*/)?");
                        }
                        else
                        {
                            builder.Append(".*");
                        }
                    }
                    else
                    {
                        builder.Append("[^/]*");
                    }
                    break;
                case '?':
                    builder.Append("[^/]");
                    break;
                case '[':
                    int closing = pattern.IndexOf(']', index + 1);
                    if (closing > index + 1)
                    {
                        string content = pattern[(index + 1)..closing];
                        if (content.StartsWith("!", StringComparison.Ordinal)) content = "^" + content[1..];
                        builder.Append('[').Append(content).Append(']');
                        index = closing;
                    }
                    else
                    {
                        builder.Append("\\[");
                    }
                    break;
                default:
                    builder.Append(Regex.Escape(current.ToString()));
                    break;
            }
        }
        builder.Append('$');
        return builder.ToString();
    }
}
