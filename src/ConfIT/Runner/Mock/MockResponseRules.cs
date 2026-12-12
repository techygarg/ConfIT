using System.IO;
using ConfIT.Model;

namespace ConfIT.Runner.Mock;

/// <summary>
///     What a mock response may and may not combine, and which of its fields belong to mock responses only. Every rule
///     is decidable from the definition, so each fails before the first request and names the field.
/// </summary>
internal static class MockResponseRules
{
    /// <summary>The rules for one mock response (a stub's <c>response</c>, or one entry of its <c>responses</c>).</summary>
    /// <exception cref="InvalidDataException">a value is impossible or two fields cannot be combined</exception>
    internal static void Validate(HttpTestResponse stub, string where)
    {
        if (stub.DelayMs < 0)
            throw new InvalidDataException($"{where}: delayMs must be 0 or more, got {stub.DelayMs}");

        var hasBody = stub.Body is { Type: not JTokenType.Null };
        if (stub.Fault is { } fault)
        {
            MockFault.Parse(fault, where);
            if (hasBody || stub.BodyText is not null)
                throw new InvalidDataException(
                    $"{where}: 'fault' cannot be combined with 'body' or 'bodyText'; a faulted call has no body");
        }

        if (hasBody && stub.BodyText is not null)
            throw new InvalidDataException($"{where}: has both 'body' and 'bodyText'; a stub returns one body");

        if (stub.ContentType is not null && ContentTypeHeader(stub) is not null)
            throw new InvalidDataException($"{where}: has both 'contentType' and a Content-Type header; use one");
    }

    /// <summary>The value of the stub's own <c>Content-Type</c> header, or null when it sets none.</summary>
    internal static string? ContentTypeHeader(HttpTestResponse stub) =>
        stub.Headers?.FirstOrDefault(header => string.Equals(header.Key.Trim(), "Content-Type", StringComparison.OrdinalIgnoreCase))
            .Value?.Trim();

    /// <summary>
    ///     A suite without a mock server ignores a test's stubs, as it always has, so one file can serve a component and
    ///     an integration suite. A call check cannot be ignored that way: nothing would count the calls, so the test
    ///     would pass unchecked.
    /// </summary>
    /// <exception cref="InvalidDataException">the mock block uses <c>strict</c> or a <c>verify</c></exception>
    internal static void RejectCallChecksWithoutAServer(TestMock? mock, string testName)
    {
        var check = mock?.Strict == true ? "mock.strict"
                  : mock?.Interactions?.Any(interaction => interaction?.Verify is not null) == true ? "verify"
                  : null;

        if (check is not null)
            throw new InvalidDataException(
                $"{testName}: {check} checks the calls the service makes, but the suite has no mock server to record them; " +
                "set mock.url in suite.config.yaml (SuiteConfig.MockServerUrl), or remove it");
    }

    /// <summary>These fields describe what a stub does, so on a test's own expected response they would be inert.</summary>
    /// <exception cref="InvalidDataException">the test's <c>api.response</c> carries a mock-only field</exception>
    internal static void RejectMockOnlyFields(HttpTestResponse apiResponse, string testName)
    {
        var misplaced = apiResponse.DelayMs is not null ? "delayMs"
                      : apiResponse.Fault is not null ? "fault"
                      : apiResponse.ContentType is not null ? "contentType"
                      : null;

        if (misplaced is not null)
            throw new InvalidDataException(
                $"{testName}: api.response.{misplaced} applies to mock responses only; remove it from the test's own expectation");
    }
}
