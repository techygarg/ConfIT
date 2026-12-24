using System.IO;
using ConfIT.Model;
using ConfIT.Reader;

namespace ConfIT.Extension;

public static class StringExtensions
{
    public static JToken ReadJsonResponse(this string testName, string responseFolderPath)
    {
        return JsonText.Parse(File.ReadAllText($"{responseFolderPath}/{ApiResponseFile.FileName(testName, "json")}"));
    }
}