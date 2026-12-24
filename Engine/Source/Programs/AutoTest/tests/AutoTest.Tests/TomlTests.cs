using AutoTest.Core.Configuration;

namespace AutoTest.Tests;

internal static class TomlTests
{
    public static IEnumerable<TestEntry> All()
    {
        yield return new("toml parses scalar values, tables and dotted keys", BasicValues);
        yield return new("toml parses nested arrays of tables", ArraysOfTables);
        yield return new("toml parses basic, literal and multiline strings and escapes", StringsAndEscapes);
        yield return new("toml parses comments, multiline arrays and inline tables", CollectionsAndComments);
        yield return new("toml supports quoted keys and key paths", QuotedKeys);
        yield return new("toml rejects duplicate keys with location", DuplicateKeys);
        yield return new("toml rejects malformed syntax with location", MalformedSyntax);
        yield return new("toml parses BOM, CRLF and line-ending backslash", LineEndings);
    }

    private static void BasicValues()
    {
        const string toml = """
            title = "TOML\nExample"
            enabled = true
            count = 42
            negative = -7
            hex = 0x10
            ratio = 3.5e1
            dotted.path = "deep"

            [owner]
            name = "Tom"
            dotted.other = 9

            [servers.alpha]
            ip = "10.0.0.1"
            ports = [8000, 8001, 8002]
            """;
        var root = TomlParser.Parse(toml, "basic.toml");
        AssertEx.Equal("TOML\nExample", root["title"]);
        AssertEx.Equal(true, root["enabled"]);
        AssertEx.Equal(42L, root["count"]);
        AssertEx.Equal(-7L, root["negative"]);
        AssertEx.Equal(16L, root["hex"]);
        AssertEx.Equal(35.0, root["ratio"]);
        AssertEx.Equal("deep", Table(root, "dotted")["path"]);
        var owner = Table(root, "owner");
        AssertEx.Equal("Tom", owner["name"]);
        AssertEx.Equal(9L, Table(owner, "dotted")["other"]);
        var alpha = Table(Table(root, "servers"), "alpha");
        AssertEx.Equal("10.0.0.1", alpha["ip"]);
        var ports = (List<object?>)alpha["ports"]!;
        AssertEx.Equal(3, ports.Count);
        AssertEx.Equal(8001L, ports[1]);
    }

    private static void ArraysOfTables()
    {
        const string toml = """
            [[fruits]]
            name = "apple"

            [fruits.physical]
            color = "red"

            [[fruits.varieties]]
            name = "red delicious"

            [[fruits.varieties]]
            name = "granny smith"

            [[fruits]]
            name = "banana"

            [[fruits.varieties]]
            name = "plantain"
            """;
        var root = TomlParser.Parse(toml);
        var fruits = (List<object?>)root["fruits"]!;
        AssertEx.Equal(2, fruits.Count);
        var apple = (Dictionary<string, object?>)fruits[0]!;
        var banana = (Dictionary<string, object?>)fruits[1]!;
        AssertEx.Equal("apple", apple["name"]);
        AssertEx.Equal("red", Table(apple, "physical")["color"]);
        var appleVarieties = (List<object?>)apple["varieties"]!;
        AssertEx.Equal(2, appleVarieties.Count);
        AssertEx.Equal("granny smith", ((Dictionary<string, object?>)appleVarieties[1]!)["name"]);
        AssertEx.Equal("banana", banana["name"]);
        AssertEx.Equal(1, ((List<object?>)banana["varieties"]!).Count);
    }

    private static void StringsAndEscapes()
    {
        const string toml = """"
            basic = "line\nquote: \" tab:\t slash:\\ unicode:\u03B1"
            literal = 'C:\Users\name'
            multiline = """
            first
            second
            """
            literal_multi = '''
            raw\nline
            '''
            """";
        var root = TomlParser.Parse(toml);
        AssertEx.Equal("line\nquote: \" tab:\t slash:\\ unicode:α", root["basic"]);
        AssertEx.Equal("C:\\Users\\name", root["literal"]);
        AssertEx.Equal("first\nsecond\n", root["multiline"]);
        AssertEx.Equal("raw\\nline\n", root["literal_multi"]);
    }

    private static void CollectionsAndComments()
    {
        const string toml = """
            # header comment
            values = [
              1,
              2, # inline comment
              3,
            ]
            nested = [[1, 2], [3]]
            inline = { a = 1, b = { c = true }, d = ["x", "y"] }
            quoted = "hash # is not a comment"
            """;
        var root = TomlParser.Parse(toml);
        var values = (List<object?>)root["values"]!;
        AssertEx.Equal(3, values.Count);
        AssertEx.Equal(3L, values[2]);
        var nested = (List<object?>)root["nested"]!;
        AssertEx.Equal(2, ((List<object?>)nested[0]!).Count);
        var inline = (Dictionary<string, object?>)root["inline"]!;
        AssertEx.Equal(1L, inline["a"]);
        AssertEx.Equal(true, Table(inline, "b")["c"]);
        AssertEx.Equal(2, ((List<object?>)inline["d"]!).Count);
        AssertEx.Equal("hash # is not a comment", root["quoted"]);
    }

    private static void QuotedKeys()
    {
        const string toml = """
            "a.b" = 1
            'literal key' = 2
            site."google.com" = true
            """;
        var root = TomlParser.Parse(toml);
        AssertEx.Equal(1L, root["a.b"]);
        AssertEx.Equal(2L, root["literal key"]);
        AssertEx.Equal(true, Table(root, "site")["google.com"]);
    }

    private static void DuplicateKeys()
    {
        var duplicate = AssertEx.Throws<TomlParseException>(() => TomlParser.Parse("a = 1\na = 2\n", "duplicate.toml"));
        AssertEx.Contains("duplicate.toml(2,1)", duplicate.Message);
        AssertEx.Contains("Duplicate key", duplicate.Message);
        var table = AssertEx.Throws<TomlParseException>(() => TomlParser.Parse("[a]\nx = 1\n[a]\ny = 2\n"));
        AssertEx.Contains("defined more than once", table.Message);
    }

    private static void MalformedSyntax()
    {
        AssertEx.Throws<TomlParseException>(() => TomlParser.Parse("a = \"unterminated\n", "unterminated.toml"));
        AssertEx.Throws<TomlParseException>(() => TomlParser.Parse("a 1\n", "missing-equals.toml"));
        var array = AssertEx.Throws<TomlParseException>(() => TomlParser.Parse("a = [1 2]\n", "array.toml"));
        AssertEx.Contains("Expected ',' or ']'", array.Message);
        AssertEx.Throws<TomlParseException>(() => TomlParser.Parse("[a\nx = 1\n"));
        AssertEx.Throws<TomlParseException>(() => TomlParser.Parse("[[cases]\nid = \"x\"\n"));
    }

    private static void LineEndings()
    {
        var root = TomlParser.Parse("\uFEFFa = 1\r\nb = \"x\"\r\n");
        AssertEx.Equal(1L, root["a"]);
        AssertEx.Equal("x", root["b"]);

        const string toml = """"
            trim = """
            The quick brown \
              fox jumps"""
            """";
        var trimmed = TomlParser.Parse(toml);
        AssertEx.Equal("The quick brown fox jumps", trimmed["trim"]);
    }

    private static Dictionary<string, object?> Table(Dictionary<string, object?> parent, string key)
        => (Dictionary<string, object?>)parent[key]!;
}
