using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;

namespace AutoTest.Cli;

/// <summary>Strict, dependency-free parser for the small CLI surface.</summary>
internal sealed class CommandLine
{
    private static readonly string[] Commands = ["run", "list", "validate", "help", "version"];

    public required string Command { get; set; }
    public string? ConfigPath { get; set; }
    public bool Help { get; set; }
    public bool DryRun { get; set; }
    public bool All { get; set; }
    public bool NoColor { get; set; }
    public string? Artifacts { get; set; }
    public List<string> Stages { get; } = [];
    public List<string> SkipStages { get; } = [];
    public List<string> Cases { get; } = [];
    public List<string> ExcludeCases { get; } = [];
    public List<string> Tags { get; } = [];
    public List<string> ExcludeTags { get; } = [];
    public Dictionary<string, string> Variables { get; } = new(StringComparer.Ordinal);

    public TestSelectionRequest Selection => new()
    {
        Stages = Stages,
        SkipStages = SkipStages,
        Cases = Cases,
        ExcludeCases = ExcludeCases,
        Tags = Tags,
        ExcludeTags = ExcludeTags,
    };

    public bool HasSelection => All || Stages.Count + SkipStages.Count + Cases.Count + ExcludeCases.Count + Tags.Count + ExcludeTags.Count > 0;

    public static CommandLine Parse(string[] args)
    {
        if (args.Length == 0) return new CommandLine { Command = "help", Help = true };
        if (args[0] is "--help" or "-h") return new CommandLine { Command = "help", Help = true };
        if (args[0] == "--version") return new CommandLine { Command = "version" };
        string command = args[0].ToLowerInvariant();
        if (!Commands.Contains(command, StringComparer.Ordinal))
            throw new ConfigurationException($"Unknown command '{args[0]}'. Run 'autotest help' for usage.");

        var parsed = new CommandLine { Command = command };
        for (int index = 1; index < args.Length; index++)
        {
            string argument = args[index];
            if (argument is "--help" or "-h") { parsed.Help = true; continue; }
            if (argument is "--version") { parsed.Command = "version"; continue; }
            if (!argument.StartsWith("-", StringComparison.Ordinal) || argument == "-")
            {
                if (parsed.ConfigPath is not null)
                    throw new ConfigurationException($"Unexpected positional argument '{argument}'. Only one configuration path may be supplied.");
                parsed.ConfigPath = argument;
                continue;
            }

            string name = argument;
            string? inlineValue = null;
            int equals = argument.IndexOf('=', StringComparison.Ordinal);
            if (equals > 0)
            {
                name = argument[..equals];
                inlineValue = argument[(equals + 1)..];
            }

            switch (name)
            {
                case "--dry-run":
                    RequireNoInlineValue(name, inlineValue);
                    parsed.DryRun = true;
                    break;
                case "--no-color":
                    RequireNoInlineValue(name, inlineValue);
                    parsed.NoColor = true;
                    break;
                case "--all":
                    RequireNoInlineValue(name, inlineValue);
                    parsed.All = true;
                    break;
                case "-c":
                case "--config":
                    SetConfig(parsed, TakeValue(args, ref index, name, inlineValue));
                    break;
                case "--artifacts":
                    if (parsed.Artifacts is not null) throw new ConfigurationException("--artifacts may only be specified once.");
                    parsed.Artifacts = TakeValue(args, ref index, name, inlineValue);
                    break;
                case "-s":
                case "--stage":
                    parsed.Stages.Add(TakeValue(args, ref index, name, inlineValue));
                    break;
                case "--skip-stage":
                    parsed.SkipStages.Add(TakeValue(args, ref index, name, inlineValue));
                    break;
                case "--case":
                    parsed.Cases.Add(TakeValue(args, ref index, name, inlineValue));
                    break;
                case "--exclude":
                    parsed.ExcludeCases.Add(TakeValue(args, ref index, name, inlineValue));
                    break;
                case "--tag":
                    parsed.Tags.Add(TakeValue(args, ref index, name, inlineValue));
                    break;
                case "--skip-tag":
                    parsed.ExcludeTags.Add(TakeValue(args, ref index, name, inlineValue));
                    break;
                case "-D":
                case "--set":
                    string assignment = TakeValue(args, ref index, name, inlineValue);
                    int separator = assignment.IndexOf('=', StringComparison.Ordinal);
                    if (separator <= 0) throw new ConfigurationException($"{name} expects KEY=VALUE (got '{assignment}').");
                    parsed.Variables[assignment[..separator]] = assignment[(separator + 1)..];
                    break;
                default:
                    throw new ConfigurationException($"Unknown option '{name}'. Run 'autotest help' for usage.");
            }
        }

        if (parsed.Command != "run" && (parsed.DryRun || parsed.Artifacts is not null))
            throw new ConfigurationException("--dry-run and --artifacts are only valid with the run command.");
        return parsed;
    }

    private static void SetConfig(CommandLine parsed, string value)
    {
        if (parsed.ConfigPath is not null) throw new ConfigurationException("The configuration path was supplied more than once.");
        parsed.ConfigPath = value;
    }

    private static string TakeValue(string[] args, ref int index, string name, string? inlineValue)
    {
        if (inlineValue is not null)
        {
            if (inlineValue.Length == 0) throw new ConfigurationException($"Option '{name}' expects a value.");
            return inlineValue;
        }
        if (index + 1 >= args.Length) throw new ConfigurationException($"Option '{name}' expects a value.");
        index++;
        return args[index];
    }

    private static void RequireNoInlineValue(string name, string? inlineValue)
    {
        if (inlineValue is not null) throw new ConfigurationException($"Flag '{name}' does not take a value.");
    }
}
