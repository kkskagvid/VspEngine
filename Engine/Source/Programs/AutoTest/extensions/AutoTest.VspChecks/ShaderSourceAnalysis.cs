#nullable enable
#pragma warning disable CS8600, CS8601, CS8602, CS8603, CS8604, CS8605, CS8618, CS8625, CS8629, CS8714
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AutoTest.VspChecks;

/// <summary>Port of the .vsf structural reader the removed legacy VerifyShaderCompilation.ps1 used.</summary>
internal static class ShaderSourceAnalysis
{
    public sealed class Block
    {
        public int HeaderStart;
        public string HeaderText = "";
        public int BodyStart;
        public int BodyLength;
        public string Body = "";
    }

    public sealed class KeywordGroup
    {
        public string Name = "";
        public string Kind = "";
        public bool Strippable;
        public bool Local;
        public List<string> States = new();
    }

    public static string Mask(string text)
    {
        var builder = new StringBuilder(text.Length);
        int length = text.Length, index = 0;
        bool inString = false;
        while (index < length)
        {
            char character = text[index];
            if (inString)
            {
                builder.Append(character);
                if (character == '"') inString = false;
                index++;
                continue;
            }
            if (character == '"')
            {
                inString = true;
                builder.Append(character); index++; continue;
            }
            if (character == '/' && index + 1 < length)
            {
                char next = text[index + 1];
                if (next == '/')
                {
                    while (index < length && text[index] != '\n') { builder.Append(' '); index++; }
                    continue;
                }
                if (next == '*')
                {
                    builder.Append("  "); index += 2;
                    while (index < length && !(text[index] == '*' && index + 1 < length && text[index + 1] == '/'))
                    { builder.Append(' '); index++; }
                    if (index < length) { builder.Append("  "); index += 2; }
                    continue;
                }
            }
            builder.Append(character); index++;
        }
        return builder.ToString();
    }

    public static List<Block> Blocks(string text, string keyword)
    {
        var blocks = new List<Block>();
        string pattern = @"(?m)^[ \t]*" + keyword + @"\b[^\r\n{]*(?:\r?\n[ \t]*)?\{";
        foreach (Match match in Regex.Matches(text, pattern))
        {
            int openOffset = match.Index + match.Length - 1;
            int depth = 0, index = openOffset;
            while (index < text.Length)
            {
                char character = text[index];
                if (character == '{') depth++;
                else if (character == '}')
                {
                    depth--;
                    if (depth == 0) break;
                }
                index++;
            }
            if (index >= text.Length) continue;
            blocks.Add(new Block
            {
                HeaderStart = match.Index,
                HeaderText = text.Substring(match.Index, openOffset - match.Index),
                BodyStart = openOffset + 1,
                BodyLength = index - openOffset - 1,
                Body = text.Substring(openOffset + 1, index - openOffset - 1),
            });
        }
        return blocks;
    }

    public static string HideBlocks(string text, IEnumerable<Block> blocks)
    {
        char[] characters = text.ToCharArray();
        foreach (Block block in blocks)
        {
            int end = block.BodyStart + block.BodyLength;
            if (end >= characters.Length) end = characters.Length - 1;
            for (int index = block.HeaderStart; index <= end; index++) characters[index] = ' ';
        }
        return new string(characters);
    }

    public static List<string> KeywordNames(string text)
    {
        var names = new List<string>();
        foreach (Match match in Regex.Matches(text, @"[A-Za-z_][A-Za-z0-9_]*")) names.Add(match.Value);
        return names;
    }

    public static KeywordGroup NewKeywordGroup(string kind, IReadOnlyList<string> names)
    {
        var group = new KeywordGroup { Name = string.Join("|", names), Kind = kind,
            Strippable = kind == "variant" || kind == "variant_local",
            Local = kind == "variant_local" || kind == "multi_variant_local" };
        if (names.Count == 1 && names[0] != "_") group.States = new List<string> { "_", names[0] };
        else group.States = names.ToList();
        return group;
    }

    public static List<KeywordGroup> KeywordGroups(string settingsText, IReadOnlyList<Block> passBlocks)
    {
        var groups = new List<KeywordGroup>();
        string declarationPattern = @"(?im)^[ \t]*(?<kind>variant|variant_local|multi_variant|multi_variant_local)\b(?<rest>[^\r\n]*)\r?$";
        foreach (Match match in Regex.Matches(settingsText, declarationPattern))
        {
            List<string> names = KeywordNames(match.Groups["rest"].Value);
            if (names.Count == 0) continue;
            string groupName = string.Join("|", names);
            groups.RemoveAll(group => group.Name == groupName);
            groups.Add(NewKeywordGroup(match.Groups["kind"].Value.ToLowerInvariant(), names));
        }
        foreach (Block passBlock in passBlocks)
        {
            foreach (string kind in new[] { "variant", "variant_local", "multi_variant", "multi_variant_local" })
            {
                string pragmaPattern = @"(?im)^[ \t]*#pragma\s+" + kind + @"\b(?<rest>[^\r\n]*)\r?$";
                foreach (Match match in Regex.Matches(passBlock.Body, pragmaPattern))
                {
                    List<string> names = KeywordNames(match.Groups["rest"].Value);
                    if (names.Count == 0) continue;
                    string groupName = string.Join("|", names);
                    groups.RemoveAll(group => group.Name == groupName);
                    groups.Add(NewKeywordGroup(kind, names));
                }
            }
        }
        return groups;
    }

    public static string PragmaArgument(string text, string pragmaName)
    {
        Match match = Regex.Match(text, @"(?im)^[ \t]*#pragma\s+" + pragmaName + @"\s+(?<value>[A-Za-z_][A-Za-z0-9_]*)");
        return match.Success ? match.Groups["value"].Value : "";
    }

    public static string StageFileExtension(string stageName) => stageName == "vertex" ? "vert" : "frag";

    public static string ModuleFileName(string baseName, int passCount, string passName, string variantKey, string stageName)
    {
        string fileName = baseName;
        if (passCount > 1) fileName += "." + passName;
        if (variantKey != "") fileName += "." + variantKey;
        return fileName + "." + StageFileExtension(stageName) + ".spv";
    }

    public static int ExpectedVariantCount(IReadOnlyList<KeywordGroup> groups, IReadOnlyList<string> usedStates)
    {
        int count = 1;
        foreach (KeywordGroup group in groups)
        {
            if (group.Strippable)
            {
                int kept = group.States.Count(state => usedStates.Contains(state));
                if (kept == 0) kept = 1;
                count *= kept;
            }
            else count *= group.States.Count;
        }
        return count;
    }

    public static bool VariantUsesState(string variantKey, KeywordGroup group, string state)
    {
        string[] segments = variantKey == "" ? Array.Empty<string>() : variantKey.Split('+');
        if (state == "_")
        {
            foreach (string groupState in group.States)
                if (groupState != "_" && segments.Contains(groupState)) return false;
            return true;
        }
        return segments.Contains(state);
    }

    /// <summary>Small case-insensitive string => value lookup for parsed shader values.</summary>
    public static string GetStringOrEmpty(System.Text.Json.JsonElement element, string name)
    {
        if (element.ValueKind != System.Text.Json.JsonValueKind.Object) return "";
        foreach (JsonProperty property in element.EnumerateObject())
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                return property.Value.ValueKind switch
                {
                    System.Text.Json.JsonValueKind.String => property.Value.GetString() ?? "",
                    System.Text.Json.JsonValueKind.Number => property.Value.GetRawText(),
                    System.Text.Json.JsonValueKind.True => "True",
                    System.Text.Json.JsonValueKind.False => "False",
                    _ => "",
                };
        return "";
    }

    public static bool TryGetProperty(System.Text.Json.JsonElement element, string name, out System.Text.Json.JsonElement value)
    {
        if (element.ValueKind == System.Text.Json.JsonValueKind.Object)
            foreach (JsonProperty property in element.EnumerateObject())
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) { value = property.Value; return true; }
        value = default;
        return false;
    }

    public static List<System.Text.Json.JsonElement> ArrayOf(System.Text.Json.JsonElement parent, string name)
    {
        var result = new List<System.Text.Json.JsonElement>();
        if (TryGetProperty(parent, name, out System.Text.Json.JsonElement value)
            && value.ValueKind == System.Text.Json.JsonValueKind.Array)
            foreach (System.Text.Json.JsonElement item in value.EnumerateArray()) result.Add(item);
        return result;
    }

    public static int IntOf(System.Text.Json.JsonElement element, string name, int fallback = 0)
    {
        if (!TryGetProperty(element, name, out System.Text.Json.JsonElement value)) return fallback;
        if (value.ValueKind == System.Text.Json.JsonValueKind.Number && value.TryGetInt32(out int number)) return number;
        if (value.ValueKind == System.Text.Json.JsonValueKind.String && int.TryParse(value.GetString(), out number)) return number;
        return fallback;
    }

    public static double DoubleOf(System.Text.Json.JsonElement element, string name, double fallback = 0)
    {
        if (!TryGetProperty(element, name, out System.Text.Json.JsonElement value)) return fallback;
        if (value.ValueKind == System.Text.Json.JsonValueKind.Number && value.TryGetDouble(out double number)) return number;
        return fallback;
    }

    public static bool BoolOf(System.Text.Json.JsonElement element, string name)
    {
        if (!TryGetProperty(element, name, out System.Text.Json.JsonElement value)) return false;
        return value.ValueKind == System.Text.Json.JsonValueKind.True;
    }
}
