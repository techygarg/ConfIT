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

        var unified = ResponseDocument.Create(
            (int)response.StatusCode, actualBody, ResponseHeaders.From(response), ResponseBodyInfo.TextOf(actualBody));

        foreach (var (varName, path) in extractSpec)
        {
            var value = unified.SelectToken(path)
                        ?? throw new InvalidOperationException(
                            $"Extract path '{path}' for variable '{varName}' matched nothing in the response. " +
                            $"Check the JSONPath expression against the actual response structure.");

            store.Set(testName, varName, value.DeepClone());
        }
    }
}
