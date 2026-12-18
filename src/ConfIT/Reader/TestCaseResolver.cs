using System.IO;
using ConfIT.Model;
using Newtonsoft.Json;
using static System.IO.Path;

namespace ConfIT.Reader;

public static class TestCaseResolver
{
    private const string RequestFolderKey  = "folders.requestBody";
    private const string ResponseFolderKey = "folders.responseBody";

    public static TestCase Resolve(TestCase raw, string? requestFolder, string? responseFolder)
    {
        var json  = JsonConvert.SerializeObject(raw);
        var clone = JsonText.Deserialize<TestCase>(json);

        HydratePayload(clone.Api.Request,  requestFolder,  RequestFolderKey);
        HydratePayload(clone.Api.Response, responseFolder, ResponseFolderKey);
        HydrateGraphql(clone.Api.Request, requestFolder);

        clone.Mock?.Interactions?.ForEach(interaction =>
        {
            HydratePayload(interaction.Request,  requestFolder,  RequestFolderKey);
            HydratePayload(interaction.Response, responseFolder, ResponseFolderKey);
            interaction.Responses?.ForEach(entry => HydratePayload(entry, responseFolder, ResponseFolderKey));
            HydrateGraphql(interaction.Request, requestFolder);
        });

        return clone;
    }

    private static void HydratePayload(HttpPayload payload, string? folder, string folderKey)
    {
        if (string.IsNullOrWhiteSpace(payload?.BodyFromFile)) return;

        if (string.IsNullOrWhiteSpace(folder))
            throw new InvalidOperationException(
                $"bodyFromFile '{payload.BodyFromFile}' needs a folder to read it from: set folders.requestBody (for a " +
                "request body) or folders.responseBody (for an expected or stub response) in suite.config.yaml.");

        var filePath = PathInside(folder, payload.BodyFromFile, "bodyFromFile", folderKey);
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

        var filePath = PathInside(requestFolder, graphql.QueryFromFile, "graphql.queryFromFile", RequestFolderKey);
        if (!File.Exists(filePath))
            throw new FileNotFoundException(
                $"graphql.queryFromFile '{graphql.QueryFromFile}' was not found in folders.requestBody '{requestFolder}' " +
                $"(looked for {filePath})", filePath);
        return File.ReadAllText(filePath);
    }

    // A body or query file is looked up in its folder, so a name such as `../../appsettings.json` is a mistake (or a
    // test file that reads what it should not) and fails here, naming the key. The check is on the path as written,
    // after `.` and `..` are resolved; it does not follow symbolic links.
    private static string PathInside(string folder, string relativePath, string key, string folderKey)
    {
        var root = GetFullPath(folder);
        var full = GetFullPath($"{root}/{relativePath}");       // concatenated, as before: a leading "/" still means "inside the folder"
        var up   = GetRelativePath(root, full);

        if (IsPathRooted(up) || up == ".." || up.StartsWith(".." + DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidDataException(
                $"{key} '{relativePath}' leaves the folder it is read from ({folderKey} '{folder}'); " +
                "name a file inside that folder, in a subfolder if you like");

        return full;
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
