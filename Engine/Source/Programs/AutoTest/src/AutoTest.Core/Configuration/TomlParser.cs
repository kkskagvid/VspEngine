using System.Globalization;
using System.Text;

namespace AutoTest.Core.Configuration;

/// <summary>A syntax error with a one-based line and column in the TOML source.</summary>
public sealed class TomlParseException : FormatException
{
    public TomlParseException(string sourceName, int line, int column, string message)
        : base($"{sourceName}({line},{column}): {message}")
    {
        SourceName = sourceName;
        Line = line;
        Column = column;
    }

    public string SourceName { get; }
    public int Line { get; }
    public int Column { get; }
}

/// <summary>
/// A dependency-free TOML reader for the value types used by plans: strings (including multiline and
/// literal forms), integers, floats, booleans, arrays, inline tables, tables and arrays of tables.
/// Date/time values are retained as strings; the plan loader never consumes them.
/// </summary>
public static class TomlParser
{
    public static Dictionary<string, object?> Parse(string text, string sourceName = "<toml>")
        => new Parser(text, sourceName).ParseDocument();

    public static Dictionary<string, object?> ParseFile(string path)
    {
        string fullPath = Path.GetFullPath(path);
        string text;
        try
        {
            text = File.ReadAllText(fullPath, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            throw new IOException($"Cannot read TOML file '{fullPath}': {exception.Message}", exception);
        }

        return Parse(text, fullPath);
    }

    private sealed class Parser
    {
        private readonly string _text;
        private readonly string _sourceName;
        private int _position;
        private Dictionary<string, object?> _current = new(StringComparer.Ordinal);
        private readonly HashSet<Dictionary<string, object?>> _explicitTables = new(ReferenceEqualityComparer.Instance);

        public Parser(string text, string sourceName)
        {
            _text = text;
            _sourceName = sourceName;
        }

        private bool AtEnd => _position >= _text.Length;
        private char Peek(int offset = 0)
            => _position + offset < _text.Length ? _text[_position + offset] : '\0';

        private TomlParseException Error(string message) => ErrorAt(_position, message);

        private TomlParseException ErrorAt(int position, string message)
        {
            int line = 1;
            int column = 1;
            for (int index = 0; index < position && index < _text.Length; index++)
            {
                if (_text[index] == '\n')
                {
                    line++;
                    column = 1;
                }
                else
                {
                    column++;
                }
            }
            return new TomlParseException(_sourceName, line, column, message);
        }

        public Dictionary<string, object?> ParseDocument()
        {
            var root = _current;
            if (Peek() == '\uFEFF') _position++;

            while (true)
            {
                SkipSpaces();
                SkipComment();
                if (AtEnd) break;
                if (IsNewline(Peek()))
                {
                    ConsumeNewline();
                    continue;
                }

                if (Peek() == '[')
                {
                    ParseTableHeader(root);
                }
                else
                {
                    ParseKeyValueInto(_current);
                }

                FinishLine();
            }

            return root;
        }

        private static bool IsNewline(char value) => value is '\n' or '\r';

        private void ConsumeNewline()
        {
            if (AtEnd) return;
            if (Peek() == '\r')
            {
                _position++;
                if (Peek() == '\n') _position++;
            }
            else if (Peek() == '\n')
            {
                _position++;
            }
        }

        private void SkipSpaces()
        {
            while (Peek() is ' ' or '\t') _position++;
        }

        private void SkipComment()
        {
            if (Peek() != '#') return;
            while (!AtEnd && !IsNewline(Peek())) _position++;
        }

        private void SkipTrivia(bool allowNewlines)
        {
            while (true)
            {
                SkipSpaces();
                SkipComment();
                if (!allowNewlines || !IsNewline(Peek())) return;
                ConsumeNewline();
            }
        }

        private void FinishLine()
        {
            SkipSpaces();
            SkipComment();
            if (AtEnd) return;
            if (!IsNewline(Peek())) throw Error($"Unexpected character '{Peek()}' at the end of a statement; expected a newline");
            ConsumeNewline();
        }

        private void ParseTableHeader(Dictionary<string, object?> root)
        {
            _position++; // [
            bool arrayOfTables = Peek() == '[';
            if (arrayOfTables) _position++;

            var path = ParseKeyPath();
            SkipSpaces();
            if (Peek() != ']') throw Error("Expected ']' to close the table header");
            _position++;
            if (arrayOfTables)
            {
                if (Peek() != ']') throw Error("Expected ']]' to close the array-of-tables header");
                _position++;
            }

            _current = ResolveHeader(root, path, arrayOfTables);
        }

        private Dictionary<string, object?> ResolveHeader(Dictionary<string, object?> root, List<string> path, bool arrayOfTables)
        {
            Dictionary<string, object?> current = root;
            for (int index = 0; index < path.Count - 1; index++)
            {
                string segment = path[index];
                if (!current.TryGetValue(segment, out object? existing))
                {
                    var created = new Dictionary<string, object?>(StringComparer.Ordinal);
                    current[segment] = created;
                    current = created;
                    continue;
                }

                current = Descend(current, existing, segment);
            }

            string last = path[^1];
            current.TryGetValue(last, out object? lastExisting);
            if (arrayOfTables)
            {
                List<object?> array;
                if (lastExisting is null)
                {
                    array = [];
                    current[last] = array;
                }
                else if (lastExisting is List<object?> existingArray)
                {
                    array = existingArray;
                }
                else
                {
                    throw Error($"Cannot redefine '{string.Join('.', path)}' as an array of tables");
                }

                var element = new Dictionary<string, object?>(StringComparer.Ordinal);
                array.Add(element);
                return element;
            }

            Dictionary<string, object?> table;
            if (lastExisting is null)
            {
                table = new Dictionary<string, object?>(StringComparer.Ordinal);
                current[last] = table;
            }
            else if (lastExisting is Dictionary<string, object?> existingTable)
            {
                table = existingTable;
            }
            else
            {
                throw Error($"Cannot redefine '{string.Join('.', path)}' as a table");
            }

            if (!_explicitTables.Add(table))
                throw Error($"Table '{string.Join('.', path)}' is defined more than once");
            return table;
        }

        private Dictionary<string, object?> Descend(Dictionary<string, object?> parent, object? existing, string segment)
        {
            if (existing is Dictionary<string, object?> table) return table;
            if (existing is List<object?> { Count: > 0 } list && list[^1] is Dictionary<string, object?> lastTable)
                return lastTable;
            throw Error($"'{segment}' is not a table and cannot be extended");
        }

        private List<string> ParseKeyPath()
        {
            var parts = new List<string>();
            while (true)
            {
                SkipSpaces();
                string part = ParseSingleKey();
                parts.Add(part);
                SkipSpaces();
                if (Peek() != '.') return parts;
                _position++;
                SkipSpaces();
                if (Peek() is ']' or '=' or '\0')
                    throw Error("Expected a key after '.'");
            }
        }

        private string ParseSingleKey()
        {
            char first = Peek();
            if (first == '"') return ParseBasicString(multiline: false);
            if (first == '\'') return ParseLiteralString(multiline: false);
            if (!IsBareKeyCharacter(first))
                throw Error($"Expected a key but found '{Display(first)}'");

            int start = _position;
            while (IsBareKeyCharacter(Peek())) _position++;
            return _text[start.._position];
        }

        private static bool IsBareKeyCharacter(char value)
            => value is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '-';

        private static string Display(char value)
            => value == '\0' ? "end of input" : value.ToString();

        private void ParseKeyValueInto(Dictionary<string, object?> table)
        {
            int keyStart = _position;
            var path = ParseKeyPath();
            SkipSpaces();
            if (Peek() != '=') throw Error("Expected '=' after the key");
            _position++;
            SkipSpaces();
            object? value = ParseValue();
            AssignPath(table, path, value, keyStart);
        }

        private void AssignPath(Dictionary<string, object?> table, List<string> path, object? value, int keyStart)
        {
            var current = table;
            for (int index = 0; index < path.Count - 1; index++)
            {
                string segment = path[index];
                if (!current.TryGetValue(segment, out object? existing))
                {
                    var created = new Dictionary<string, object?>(StringComparer.Ordinal);
                    current[segment] = created;
                    current = created;
                }
                else if (existing is Dictionary<string, object?> child)
                {
                    current = child;
                }
                else
                {
                    throw ErrorAt(keyStart, $"Key '{segment}' is already defined and is not a table");
                }
            }

            string last = path[^1];
            if (!current.TryAdd(last, value))
                throw ErrorAt(keyStart, $"Duplicate key '{string.Join('.', path)}'");
        }

        private object? ParseValue()
        {
            SkipSpaces();
            char first = Peek();
            if (AtEnd) throw Error("Expected a value");
            if (first == '"')
            {
                if (Peek(1) == '"' && Peek(2) == '"') return ParseBasicString(multiline: true);
                return ParseBasicString(multiline: false);
            }
            if (first == '\'')
            {
                if (Peek(1) == '\'' && Peek(2) == '\'') return ParseLiteralString(multiline: true);
                return ParseLiteralString(multiline: false);
            }
            if (first == '[') return ParseArray();
            if (first == '{') return ParseInlineTable();
            return ParseBareValue();
        }

        private List<object?> ParseArray()
        {
            _position++; // [
            var values = new List<object?>();
            SkipTrivia(allowNewlines: true);
            if (Peek() == ']')
            {
                _position++;
                return values;
            }

            while (true)
            {
                values.Add(ParseValue());
                SkipTrivia(allowNewlines: true);
                if (Peek() == ',')
                {
                    _position++;
                    SkipTrivia(allowNewlines: true);
                    if (Peek() == ']')
                    {
                        _position++;
                        return values;
                    }
                    continue;
                }
                if (Peek() == ']')
                {
                    _position++;
                    return values;
                }
                throw Error("Expected ',' or ']' in the array");
            }
        }

        private Dictionary<string, object?> ParseInlineTable()
        {
            _position++; // {
            var table = new Dictionary<string, object?>(StringComparer.Ordinal);
            SkipTrivia(allowNewlines: true);
            if (Peek() == '}')
            {
                _position++;
                return table;
            }

            while (true)
            {
                ParseKeyValueInto(table);
                SkipTrivia(allowNewlines: true);
                if (Peek() == ',')
                {
                    _position++;
                    SkipTrivia(allowNewlines: true);
                    if (Peek() == '}')
                    {
                        _position++;
                        return table;
                    }
                    continue;
                }
                if (Peek() == '}')
                {
                    _position++;
                    return table;
                }
                throw Error("Expected ',' or '}' in the inline table");
            }
        }

        private string ParseBasicString(bool multiline)
        {
            if (Peek() != '"') throw Error("Expected a basic string");
            if (multiline)
            {
                _position += 3;
                if (IsNewline(Peek())) ConsumeNewline();
            }
            else
            {
                _position++;
            }

            var result = new StringBuilder();
            while (!AtEnd)
            {
                char value = Peek();
                if (value == '"')
                {
                    if (!multiline)
                    {
                        _position++;
                        return result.ToString();
                    }

                    int quotes = 0;
                    while (Peek(quotes) == '"') quotes++;
                    if (quotes >= 3)
                    {
                        if (quotes > 5) throw Error("Too many consecutive quotes at the end of a multiline string");
                        for (int index = 0; index < quotes - 3; index++) result.Append('"');
                        _position += quotes;
                        return result.ToString();
                    }
                    result.Append('"', quotes);
                    _position += quotes;
                    continue;
                }

                if (value == '\\')
                {
                    _position++;
                    if (multiline)
                    {
                        int saved = _position;
                        while (Peek() is ' ' or '\t') _position++;
                        if (IsNewline(Peek()))
                        {
                            SkipMultilineWhitespace();
                            continue;
                        }
                        _position = saved;
                    }
                    AppendEscape(result);
                    continue;
                }

                if (!multiline && IsNewline(value)) throw Error("A single-line string cannot contain a newline");
                if (value == '\r' && Peek(1) == '\n')
                {
                    _position += 2;
                    result.Append('\n');
                }
                else
                {
                    result.Append(value);
                    _position++;
                }
            }

            throw Error("Unterminated basic string");
        }

        private void SkipMultilineWhitespace()
        {
            while (Peek() is ' ' or '\t' or '\r' or '\n')
            {
                if (IsNewline(Peek())) ConsumeNewline();
                else _position++;
            }
        }

        private string ParseLiteralString(bool multiline)
        {
            if (Peek() != '\'') throw Error("Expected a literal string");
            if (multiline)
            {
                _position += 3;
                if (IsNewline(Peek())) ConsumeNewline();
            }
            else
            {
                _position++;
            }

            var result = new StringBuilder();
            while (!AtEnd)
            {
                char value = Peek();
                if (value == '\'')
                {
                    if (!multiline)
                    {
                        _position++;
                        return result.ToString();
                    }

                    int quotes = 0;
                    while (Peek(quotes) == '\'') quotes++;
                    if (quotes >= 3)
                    {
                        if (quotes > 5) throw Error("Too many consecutive quotes at the end of a multiline string");
                        for (int index = 0; index < quotes - 3; index++) result.Append('\'');
                        _position += quotes;
                        return result.ToString();
                    }
                    result.Append('\'', quotes);
                    _position += quotes;
                    continue;
                }

                if (!multiline && IsNewline(value)) throw Error("A single-line string cannot contain a newline");
                if (value == '\r' && Peek(1) == '\n')
                {
                    _position += 2;
                    result.Append('\n');
                }
                else
                {
                    result.Append(value);
                    _position++;
                }
            }

            throw Error("Unterminated literal string");
        }

        private void AppendEscape(StringBuilder result)
        {
            char escape = Peek();
            _position++;
            switch (escape)
            {
                case 'b': result.Append('\b'); break;
                case 't': result.Append('\t'); break;
                case 'n': result.Append('\n'); break;
                case 'f': result.Append('\f'); break;
                case 'r': result.Append('\r'); break;
                case '"': result.Append('"'); break;
                case '\\': result.Append('\\'); break;
                case 'u': AppendUnicodeEscape(result, 4); break;
                case 'U': AppendUnicodeEscape(result, 8); break;
                default: throw Error($"Unknown escape sequence '\\{Display(escape)}'");
            }
        }

        private void AppendUnicodeEscape(StringBuilder result, int digits)
        {
            if (_position + digits > _text.Length) throw Error("Incomplete Unicode escape");
            string hex = _text.Substring(_position, digits);
            if (!int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int codePoint))
                throw Error($"Invalid Unicode escape '{hex}'");
            if (codePoint is < 0 or > 0x10FFFF or (>= 0xD800 and <= 0xDFFF))
                throw Error($"Unicode escape '{hex}' is not a Unicode scalar value");
            result.Append(char.ConvertFromUtf32(codePoint));
            _position += digits;
        }

        private object ParseBareValue()
        {
            int start = _position;
            while (!AtEnd && !char.IsWhiteSpace(Peek()) && Peek() is not (',' or ']' or '}' or '#')) _position++;
            if (start == _position) throw Error("Expected a value");
            string token = _text[start.._position];
            if (token == "true") return true;
            if (token == "false") return false;
            if (token == "inf" || token == "+inf") return double.PositiveInfinity;
            if (token == "-inf") return double.NegativeInfinity;
            if (token == "nan" || token == "+nan" || token == "-nan") return double.NaN;

            string compact = token.Replace("_", string.Empty, StringComparison.Ordinal);
            if (compact.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return ParseRadix(compact[2..], 16, token);
            if (compact.StartsWith("0o", StringComparison.OrdinalIgnoreCase)) return ParseRadix(compact[2..], 8, token);
            if (compact.StartsWith("0b", StringComparison.OrdinalIgnoreCase)) return ParseRadix(compact[2..], 2, token);

            if (long.TryParse(compact, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long integer))
                return integer;

            if ((compact.Contains('.') || compact.Contains('e', StringComparison.OrdinalIgnoreCase))
                && double.TryParse(compact, NumberStyles.Float, CultureInfo.InvariantCulture, out double floating))
                return floating;

            // Local dates, times and offsets are kept verbatim. They are valid TOML values even
            // though no AutoTest option currently consumes one.
            if (token.Length >= 5 && (char.IsDigit(token[0]) || token[0] == '+') && (token.Contains('-') || token.Contains(':')))
                return token;

            throw Error($"Unsupported or malformed value '{token}'");
        }

        private long ParseRadix(string digits, int radix, string original)
        {
            if (digits.Length == 0 || digits[0] == '+' || digits[0] == '-')
                throw Error($"Malformed integer '{original}'");
            try
            {
                ulong value = Convert.ToUInt64(digits, radix);
                if (value > long.MaxValue) throw Error($"Integer '{original}' is outside the signed 64-bit range");
                return (long)value;
            }
            catch (Exception exception) when (exception is FormatException or OverflowException or ArgumentException)
            {
                throw Error($"Malformed integer '{original}'");
            }
        }
    }
}
