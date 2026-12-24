using System.IO;
using ConfIT.Model;
using static System.IO.Path;

namespace ConfIT.Reader;

/// <summary>
///     Where and how a test's response is saved when the suite sets <c>folders.response</c>: one file named after the
///     test, <c>.json</c> for JSON, <c>.txt</c> for text and <c>.xml</c> for XML, holding what the response said.
/// </summary>
internal static class ApiResponseFile
{
    /// <summary>Writes the response; nothing is written when there is no folder or the body was empty.</summary>
    internal static void Save(string apiResponseFolder, string testName, JToken response)
    {
        if (string.IsNullOrWhiteSpace(apiResponseFolder)) return;
        var info = ResponseBodyInfo.Of(response);
        if (info is { Kind: ResponseBodyKind.Empty }) return;

        // Text and XML are saved as the raw text they arrived as; everything else as JSON, as before.
        var (extension, content) = info?.Kind switch
        {
            ResponseBodyKind.Text => ("txt", info.Text),
            ResponseBodyKind.Xml  => ("xml", info.Text),
            _                     => ("json", response.ToString())
        };
        File.WriteAllText($"{GetFullPath(apiResponseFolder)}/{FileName(testName, extension)}", content);
    }

    /// <summary>The name of a test's saved response: the test name in lower case, then the extension.</summary>
    internal static string FileName(string testName, string extension) => $"{testName.ToLowerInvariant()}.{extension}";
}
