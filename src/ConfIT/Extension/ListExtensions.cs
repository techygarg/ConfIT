namespace ConfIT.Extension;

/// <summary>Not used by the library any more; public, so kept for consumers.</summary>
public static class ListExtensions
{
    public static string ListToString(this List<string> list)
    {
        return "{" + string.Join(", ", list) + "}";
    }
}