using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using AutoTest.Core.Abstractions;
using AutoTest.Core.Model;
using AutoTest.Core.Runtime;

namespace AutoTest.Core.Steps;

/// <summary>A black-box HTTP request step for web endpoints and local developer servers.</summary>
public sealed class HttpStepHandler : StepHandlerBase
{
    public override string Kind => "http";

    public override async Task<StepOutcome> ExecuteAsync(StepInvocation invocation, CancellationToken cancellationToken)
    {
        StepOptions options = invocation.Options;
        options.RejectUnknown("url", "method", "headers", "body", "content_type", "expected_status", "response");
        string url = options.GetString("url");
        string method = options.GetStringOrNull("method") ?? "GET";
        IReadOnlyDictionary<string, string> headers = options.GetStringMap("headers");
        string? body = options.GetStringOrNull("body");
        string contentType = options.GetStringOrNull("content_type") ?? "text/plain; charset=utf-8";
        IReadOnlyList<int> expectedStatus = options.GetIntList("expected_status", [200]);
        if (expectedStatus.Count == 0)
            throw new StepOptionException("Option 'expected_status' must contain at least one integer.");
        TextExpectation? expectation = TextExpectation.Parse(options, "response", "response body");

        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        using var request = new HttpRequestMessage(new HttpMethod(method.ToUpperInvariant()), url);
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8);
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        }
        foreach (var pair in headers)
        {
            if (!request.Headers.TryAddWithoutValidation(pair.Key, pair.Value)
                && (request.Content is null || !request.Content.Headers.TryAddWithoutValidation(pair.Key, pair.Value)))
                throw new StepOptionException($"HTTP header '{pair.Key}' could not be added to the request.");
        }

        var stopwatch = Stopwatch.StartNew();
        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            throw new InvalidOperationException($"HTTP request to '{url}' failed: {exception.Message}", exception);
        }
        using (response)
        {
            string responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            stopwatch.Stop();
            int status = (int)response.StatusCode;
            var data = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["status_code"] = status,
                ["body"] = responseBody,
                ["duration_ms"] = stopwatch.ElapsedMilliseconds,
                ["method"] = method.ToUpperInvariant(),
                ["url"] = url,
            };
            var checks = new List<CheckResult>
            {
                new($"HTTP status is one of [{string.Join(", ", expectedStatus)}]", expectedStatus.Contains(status),
                    expectedStatus.Contains(status) ? null : $"Response status was {status}."),
            };
            if (expectation is not null) checks.AddRange(expectation.Evaluate(responseBody));
            return FromChecks($"HTTP {status} in {stopwatch.ElapsedMilliseconds} ms.", checks, data);
        }
    }
}
