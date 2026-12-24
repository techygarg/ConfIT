using System.Net.Http;
using ConfIT.Model;

namespace ConfIT.Variable;

public static class VariableExtractor
{
    public static void Extract(
        string testName,
        HttpResponseMessage response,
        JToken actualBody,
        Dictionary<string, string>? extractSpec,
        VariableStore store)
    {
        if (extractSpec is not { Count: > 0 }) return;

        var actual  = ActualResponse.From(response, actualBody);
        var unified = ResponseDocument.Create(actual.StatusCode, actual.Body, actual.Headers, actual.BodyText);

        foreach (var (varName, path) in extractSpec)
        {
            var selected = unified.SelectTokens(path).ToList();
            if (selected.Count == 0)
                throw new InvalidOperationException(
                    $"Extract path '{path}' for variable '{varName}' matched nothing in the response. Paths address " +
                    "the response document { body, headers, statusCode, bodyText }: $.body.<field>, $.headers.<name> " +
                    "(lower case) or $.statusCode.");
            if (selected.Count > 1)
                throw new InvalidOperationException(
                    $"Extract path '{path}' for variable '{varName}' selected {selected.Count} values; a variable holds " +
                    "one. Address a single element (items[0].id), or extract the array itself (items).");

            var value = selected[0];

            store.Set(testName, varName, value.DeepClone());
        }
    }

    /// <summary>Every extract path is a JSONPath, checked before the request so a typo fails once, naming the variable.</summary>
    /// <exception cref="ArgumentException">a path is empty or not a valid JSONPath</exception>
    internal static void ValidatePaths(Dictionary<string, string>? extractSpec)
    {
        foreach (var (varName, path) in extractSpec ?? new Dictionary<string, string>())
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException($"api.response.extract '{varName}' has no path; write one such as $.body.id");
            if (JsonText.PathProblem(path) is { } problem)
                throw new ArgumentException(
                    $"api.response.extract '{varName}': '{path}' is not a valid JSONPath ({problem})");
        }
    }
}
