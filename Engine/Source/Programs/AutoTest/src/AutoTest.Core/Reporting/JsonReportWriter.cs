using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;

namespace AutoTest.Core.Reporting;

/// <summary>Writes the complete run graph (definitions, results, checks, data and report paths) as JSON.</summary>
public sealed class JsonReportWriter : IReportWriter
{
    private static readonly JsonSerializerOptions SerializerOptions = CreateOptions();

    public string Name => "json";

    public async Task<string> WriteAsync(TestRunResult result, CancellationToken cancellationToken = default)
    {
        string path = Path.Combine(result.RunDirectory, "report.json");
        string content = JsonSerializer.Serialize(result, SerializerOptions);
        await File.WriteAllTextAsync(path, content + Environment.NewLine, new UTF8Encoding(false), cancellationToken);
        return path;
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return options;
    }
}
