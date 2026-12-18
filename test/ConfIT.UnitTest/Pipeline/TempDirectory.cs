namespace ConfIT.UnitTest.Pipeline;

/// <summary>A scratch folder removed on dispose — for a suite's <c>ApiResponseFolder</c> or any other file output.</summary>
internal sealed class TempDirectory : IDisposable
{
    public string FullPath { get; } = Directory.CreateTempSubdirectory("confit-pipeline-").FullName;

    public string[] Files() => Directory.GetFiles(FullPath);

    public void Dispose() => Directory.Delete(FullPath, recursive: true);
}
