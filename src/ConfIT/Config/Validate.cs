using System.IO;

namespace ConfIT.Config;

internal static class Validate
{
    internal static void Required(string? value, string fieldPath, string filePath)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidDataException($"'{fieldPath}' is required but was not set in {filePath}");
    }

    /// <summary>A set value must be an absolute http or https URL; `localhost:5170` or a bare host would fail later, unnamed.</summary>
    internal static void HttpUrl(string? value, string fieldPath, string filePath)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new InvalidDataException(
                $"'{fieldPath}' must be an absolute http or https URL (for example http://localhost:5170) in {filePath}. Got: '{value}'");
    }

    /// <summary>A listening address: http(s) and a port, where the host may be a wildcard (`http://*:8888`).</summary>
    internal static void HttpListenUrl(string? value, string fieldPath, string filePath)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        if (!value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(
                $"'{fieldPath}' must start with http:// or https:// (for example http://localhost:8888) in {filePath}. Got: '{value}'");
    }

    internal static void OneOf(string? value, string fieldPath, string filePath, params string[] allowed)
    {
        if (!allowed.Contains(value))
            throw new InvalidDataException(
                $"'{fieldPath}' must be one of [{string.Join(", ", allowed)}] in {filePath}. Got: '{value}'");
    }

    internal static void ExactlyOneSet(string sectionPath, string filePath, params (string Name, object? Value)[] fields)
    {
        var set = fields.Where(f => f.Value is not null).ToList();
        if (set.Count == 1) return;

        var names  = string.Join(", ", fields.Select(f => f.Name));
        var detail = set.Count == 0
            ? "None were set."
            : $"Multiple were set: {string.Join(", ", set.Select(f => f.Name))}.";

        throw new InvalidDataException(
            $"Exactly one of [{names}] must be set in '{sectionPath}' in {filePath}. {detail}");
    }
}
