using System.IO;
using ConfIT.Model;
using Newtonsoft.Json;
using static System.IO.Path;

namespace ConfIT.Reader;

public static class TestCaseResolver
{
    public static TestCase Resolve(TestCase raw, string? requestFolder, string? responseFolder)
    {
        var json  = JsonConvert.SerializeObject(raw);
        var clone = JsonText.Deserialize<TestCase>(json);

        HydratePayload(clone.Api.Request,  requestFolder);
        HydratePayload(clone.Api.Response, responseFolder);
        HydrateGraphql(clone.Api.Request, requestFolder);

        clone.Mock?.Interactions?.ForEach(interaction =>
        {
            HydratePayload(interaction.Request,  requestFolder);
            HydratePayload(interaction.Response, responseFolder);
            interaction.Responses?.ForEach(entry => HydratePayload(entry, responseFolder));
            HydrateGraphql(interaction.Request, requestFolder);
        });

        return clone;
    }

    private static void HydratePayload(HttpPayload payload, string? folder)
    {
        if (string.IsNullOrWhiteSpace(payload?.BodyFromFile)) return;

        if (string.IsNullOrWhiteSpace(folder))
            throw new InvalidOperationException(
                $"bodyFromFile '{payload.BodyFromFile}' needs a folder to read it from: set folders.requestBody (for a " +
                "request body) or folders.responseBody (for an expected or stub response) in suite.config.yaml.");

        var filePath = GetFullPath($"{folder}/{payload.BodyFromFile}");
        var content  = ReadJsonFile(filePath, $"bodyFromFile '{payload.BodyFromFile}'", folder);
        ApplyOverride(content, payload.Override);
        payload.Body = content;
    }

    private static void HydrateGraphql(HttpTestRequest? request, string? requestFolder)
    {
        var graphql = request?.Graphql;
        if (graphql is null) return;

        if (string.IsNullOrWhiteSpace(graphql.Query) && string.IsNullOrWhiteSpace(graphql.QueryFromFile))
            throw new InvalidOperationException(
                "Test case's 'graphql' block must set either 'query' or 'queryFromFile'.");

        var query = ResolveQueryText(graphql, requestFolder);

        var body = new JObject { ["query"] = query };
        // Variables round-trips through Resolve's JSON clone as a JValue(Null), not a C# null, when absent
        if (graphql.Variables is { Type: not JTokenType.Null }) body["variables"] = graphql.Variables;
        if (!string.IsNullOrWhiteSpace(graphql.OperationName)) body["operationName"] = graphql.OperationName;
        request!.Body = body;

        // No Content-Type is added: the body is sent as JSON (application/json; charset=utf-8) like any other, and on
        // a mock stub a Content-Type header would be required exactly, so a client that adds a charset never matched.
        if (string.IsNullOrWhiteSpace(request.Method)) request.Method = "POST";
    }

    private static string ResolveQueryText(GraphqlRequest graphql, string? requestFolder)
    {
        // queryFromFile wins silently over inline query, mirroring the bodyFromFile/body precedence above
        if (string.IsNullOrWhiteSpace(graphql.QueryFromFile)) return graphql.Query!;

        if (string.IsNullOrWhiteSpace(requestFolder))
            throw new InvalidOperationException(
                $"graphql.queryFromFile '{graphql.QueryFromFile}' needs a folder to read it from: set " +
                "folders.requestBody in suite.config.yaml.");

        var filePath = GetFullPath($"{requestFolder}/{graphql.QueryFromFile}");
        if (!File.Exists(filePath))
            throw new FileNotFoundException(
                $"graphql.queryFromFile '{graphql.QueryFromFile}' was not found in folders.requestBody '{requestFolder}' " +
                $"(looked for {filePath})", filePath);
        return File.ReadAllText(filePath);
    }

    // A body file: missing, or not JSON, each named with the key that refers to it and the folder it was looked for in.
    private static JToken ReadJsonFile(string filePath, string reference, string folder)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException(
                $"{reference} was not found in '{folder}' (looked for {filePath}); folders.requestBody and " +
                "folders.responseBody in suite.config.yaml say where body files are", filePath);

        try
        {
            return JsonText.Parse(File.ReadAllText(filePath));
        }
        catch (Newtonsoft.Json.JsonReaderException ex)
        {
            throw new Newtonsoft.Json.JsonReaderException($"{reference} ({filePath}) is not valid JSON: {ex.Message}", ex);
        }
    }

    private static void ApplyOverride(JToken payload, JToken? overrideToken)
    {
        if (overrideToken is null) return;

        if (payload is JArray array)
            foreach (var item in array.OfType<JObject>())
                item.Merge(overrideToken);
        else if (payload is JObject obj)
            obj.Merge(overrideToken);
    }
}
