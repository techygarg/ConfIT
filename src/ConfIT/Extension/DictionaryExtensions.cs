namespace ConfIT.Extension;

/// <summary>Not used by the library any more; public, so kept for consumers.</summary>
public static class DictionaryExtensions
{
    public static string DictionaryToString(this Dictionary<string, string> dictionary)
    {
        return "{" + string.Join(", ", dictionary.Select(kvp => $"{kvp.Key} : {kvp.Value}")) + "}";
    }
}