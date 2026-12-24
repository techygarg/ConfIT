using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace ConfIT.UnitTest;

/// <summary>
///     Which folder of <c>src/ConfIT</c> may use which other, read from the <c>using</c> lines of the source files, and
///     which root types a subfolder may name. The rules are the tables below; a change to them is a change to the
///     architecture and is made here, in the open.
/// </summary>
public partial class BoundaryTests
{
    #region The rules

    // Folder -> the ConfIT namespaces its files may import, besides their own namespace; each by its exact name. A folder
    // not listed fails, so a new folder gets a rule when it is made. Null: not constrained (the root orchestrates, and
    // Extension only holds the consumer-facing helpers, whose imports follow what they extend).
    private static readonly Dictionary<string, string[]?> FolderImports = new()
    {
        [""]                    = null,
        ["Extension"]           = null,
        ["Model"]               = [],
        ["Contract"]            = ["Model"],
        ["Variable"]            = ["Model", "Variable.Exception"],
        ["Variable/Exception"]  = [],
        ["Runner"]              = ["Model", "Contract"],
        ["Runner/Boot"]         = ["Model", "Contract", "Runner"],
        ["Runner/Http"]         = ["Model", "Contract", "Runner"],
        ["Runner/Mock"]         = ["Model", "Contract", "Runner"],
        ["Reporting"]           = ["Model"],
        ["Matching"]            = ["Model"],
        ["Reader"]              = ["Model", "Matching"],
        ["Config"]              = ["Config.AuthProvider", "Contract", "Matching", "Model", "Reader", "Runner.Boot"],
        ["Config/AuthProvider"] = ["Contract"]
    };

    // File -> one more namespace it may import, for the few places a folder reaches past its rule.
    private static readonly Dictionary<string, string> FileImports = new()
    {
        ["Reporting/FailureDiagnostics.cs"] = "Runner.Http",
        ["Reporting/TestConsole.cs"]        = "Runner.Http",
        ["Matching/MismatchText.cs"]        = "Reporting"
    };

    // The namespace only the root files may import.
    private const string RootOnlyNamespace = "Extension";

    // Root type -> the folders that may name it. A `using` line does not show a root type (the root namespace is
    // always in scope), so the source text is searched for the name.
    private static readonly Dictionary<string, string[]> RootTypeUsers = new()
    {
        ["TestRunStatus"] = ["Reporting"],
        ["TestFilter"]    = ["Extension"]
    };

    private const string RuleLocation = "test/ConfIT.UnitTest/BoundaryTests.cs, the rule tables at the top";

    #endregion

    #region Reading the source

    private static string SourceRoot([CallerFilePath] string testFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(testFile)!, "..", "..", "src", "ConfIT"));

    private static IReadOnlyDictionary<string, string> ReadSources()
    {
        var root  = SourceRoot();
        var files = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(path => (Path: Path.GetRelativePath(root, path).Replace('\\', '/'), Text: File.ReadAllText(path)))
            .Where(file => !file.Path.StartsWith("obj/") && !file.Path.StartsWith("bin/") && file.Path != "GlobalUsings.cs")
            .ToDictionary(file => file.Path, file => file.Text);

        // A test that finds nothing to check would pass for ever.
        if (files.Count == 0)
            throw new InvalidOperationException($"BoundaryTests found no source files under {root}; the path to src/ConfIT is wrong.");

        return files;
    }

    [GeneratedRegex(@"^\s*using\s+(?:static\s+)?ConfIT\.([\w.]+)\s*;", RegexOptions.Multiline)]
    private static partial Regex ConfITUsing();

    // Code without comments and string literals, where a type name can only be a use of the type.
    private static string CodeOnly(string text)
    {
        text = Regex.Replace(text, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        text = Regex.Replace(text, @"//.*", string.Empty);
        text = Regex.Replace(text, "\"\"\"(?:.|\\n)*?\"\"\"", "\"\"");
        return Regex.Replace(text, "\\$?@?\"(?:\\\\.|[^\"\\\\])*\"", "\"\"");
    }

    private static string FolderOf(string file) =>
        file.Contains('/') ? file[..file.LastIndexOf('/')] : string.Empty;

    private static string NamespaceOf(string folder) =>
        folder.Length == 0 ? string.Empty : folder.Replace('/', '.');

    #endregion

    #region Checking

    /// <returns>One line per breach of a rule, each naming the file, the import or type, and where the rule is written.</returns>
    private static IReadOnlyList<string> Breaches(IReadOnlyDictionary<string, string> sources)
    {
        var breaches = new List<string>();
        foreach (var (file, text) in sources.OrderBy(source => source.Key, StringComparer.Ordinal))
        {
            var folder = FolderOf(file);
            breaches.AddRange(ImportBreaches(file, folder, text));
            breaches.AddRange(RootTypeBreaches(file, folder, text));
        }

        return breaches;
    }

    private static IEnumerable<string> ImportBreaches(string file, string folder, string text)
    {
        if (!FolderImports.TryGetValue(folder, out var allowed))
        {
            yield return $"{file}: its folder '{folder}' has no import rule; add one to FolderImports ({RuleLocation})";
            yield break;
        }

        var own = NamespaceOf(folder);
        foreach (System.Text.RegularExpressions.Match match in ConfITUsing().Matches(text))
        {
            var imported = match.Groups[1].Value;
            if (folder.Length > 0 && imported == RootOnlyNamespace && own != RootOnlyNamespace)
                yield return $"{file}: imports ConfIT.{imported}, which only the root files may ({RuleLocation})";
            else if (allowed is not null && !IsAllowed(imported, own, allowed, file))
                yield return $"{file}: imports ConfIT.{imported}, which {folder}/ may not; it may import " +
                             $"{(allowed.Length == 0 ? "no ConfIT namespace" : string.Join(", ", allowed))} ({RuleLocation})";
        }
    }

    // A namespace is allowed by name, never by its children: Runner is not Runner.Http, so the three Runner folders
    // do not import each other.
    private static bool IsAllowed(string imported, string own, string[] allowed, string file) =>
        imported == own || allowed.Contains(imported) || (FileImports.TryGetValue(file, out var extra) && imported == extra);

    private static IEnumerable<string> RootTypeBreaches(string file, string folder, string text)
    {
        if (folder.Length == 0) yield break;

        var code = CodeOnly(text);
        foreach (var type in RootTypes.Value)
            if (Regex.IsMatch(code, $@"\b{type}\b") &&
                !(RootTypeUsers.TryGetValue(type, out var users) && users.Contains(folder)))
                yield return $"{file}: names the root type {type}, which only " +
                             $"{(RootTypeUsers.TryGetValue(type, out var only) ? string.Join(", ", only) + "/ may" : "the root files may")} ({RuleLocation})";
    }

    // The root types are those the root files declare.
    private static readonly Lazy<IReadOnlyList<string>> RootTypes = new(() =>
        Directory.EnumerateFiles(SourceRoot(), "*.cs", SearchOption.TopDirectoryOnly)
            .Where(path => Path.GetFileName(path) != "GlobalUsings.cs")
            .SelectMany(path => Regex.Matches(File.ReadAllText(path),
                    @"^\s*(?:public |internal )?(?:sealed |static |abstract |partial )*(?:class|record|struct|enum|interface)\s+(\w+)",
                    RegexOptions.Multiline)
                .Select(match => match.Groups[1].Value))
            .ToList());

    #endregion

    #region Tests

    [Fact]
    public void SourceTree_ImportsAndRootTypes_StayInsideTheRules()
    {
        // Given
        var sources = ReadSources();

        // When
        var breaches = Breaches(sources);

        // Then
        breaches.Should().BeEmpty("the folder rules are the tables at the top of BoundaryTests.cs");
    }

    [Theory]
    [InlineData("Model/TestCase.cs", "using ConfIT.Reader;", "imports ConfIT.Reader, which Model/ may not")]
    [InlineData("Matching/ResultMatcher.cs", "using ConfIT.Runner.Http;", "imports ConfIT.Runner.Http, which Matching/ may not")]
    [InlineData("Runner/Mock/CallChecker.cs", "using ConfIT.Runner.Http;", "imports ConfIT.Runner.Http, which Runner/Mock/ may not")]
    [InlineData("Variable/VariableStore.cs", "using ConfIT.Matching;", "imports ConfIT.Matching, which Variable/ may not")]
    [InlineData("Reporting/SuiteSummary.cs", "using ConfIT.Runner.Http;", "imports ConfIT.Runner.Http, which Reporting/ may not")]
    [InlineData("Reader/TestReader.cs", "using ConfIT.Extension;", "which only the root files may")]
    public void Breaches_ForbiddenUsing_NamesTheFileTheImportAndTheRule(string file, string usingLine, string expected)
    {
        // Given
        var sources = new Dictionary<string, string> { [file] = $"{usingLine}\nnamespace X;\n" };

        // When
        var breaches = Breaches(sources);

        // Then
        breaches.Should().ContainSingle().Which.Should().StartWith($"{file}:").And.Contain(expected).And.Contain("BoundaryTests.cs");
    }

    [Theory]
    [InlineData("Reporting/TestConsole.cs", "using ConfIT.Runner.Http;")]
    [InlineData("Matching/MismatchText.cs", "using ConfIT.Reporting;")]
    [InlineData("Config/SuiteConfiguration.cs", "using ConfIT.Runner.Boot;")]
    [InlineData("Runner/Http/TestHttpClient.cs", "using ConfIT.Runner;")]
    [InlineData("Config/StartupConfig.cs", "using ConfIT.Config.AuthProvider;")]
    [InlineData("SuiteBootstrapper.cs", "using ConfIT.Extension;")]
    public void Breaches_ImportTheRulesAllow_FindsNothing(string file, string usingLine)
    {
        // Given
        var sources = new Dictionary<string, string> { [file] = $"{usingLine}\nnamespace X;\n" };

        // When / Then
        Breaches(sources).Should().BeEmpty();
    }

    [Fact]
    public void Breaches_FolderWithNoRule_SaysSo()
    {
        // Given
        var sources = new Dictionary<string, string> { ["Fresh/Thing.cs"] = "namespace X;\n" };

        // When / Then
        Breaches(sources).Should().ContainSingle().Which.Should().Contain("Fresh/Thing.cs").And.Contain("no import rule");
    }

    [Theory]
    [InlineData("Matching/Thing.cs", "var s = TestRunStatus.Failed;", "TestRunStatus", "Reporting/ may")]
    [InlineData("Runner/Http/Thing.cs", "TestFilter f;", "TestFilter", "Extension/ may")]
    [InlineData("Reader/Thing.cs", "BaseTest b;", "BaseTest", "only the root files may")]
    [InlineData("Config/Thing.cs", "new TestSuiteContext();", "TestSuiteContext", "only the root files may")]
    public void Breaches_RootTypeNamedOutsideItsFolders_NamesTheFileAndTheType(string file, string code, string type, string who)
    {
        // Given
        var sources = new Dictionary<string, string> { [file] = $"namespace X;\nclass C {{ void M() {{ {code} }} }}\n" };

        // When / Then
        Breaches(sources).Should().ContainSingle().Which.Should().StartWith($"{file}:").And.Contain($"root type {type}").And.Contain(who);
    }

    [Fact]
    public void Breaches_RootTypeNamedOnlyInACommentOrAString_FindsNothing()
    {
        // Given
        var code    = "namespace X;\n/// <see cref=\"BaseTest\" />\nclass C { string s = \"TestFilter\"; // TestRunStatus\n}\n";
        var sources = new Dictionary<string, string> { ["Reader/Thing.cs"] = code };

        // When / Then
        Breaches(sources).Should().BeEmpty();
    }

    [Fact]
    public void Breaches_RootTypeNamedInItsAllowedFolder_FindsNothing()
    {
        // Given
        var sources = new Dictionary<string, string>
        {
            ["Reporting/Thing.cs"] = "namespace X;\nclass C { TestRunStatus S; }\n",
            ["Extension/Thing.cs"] = "namespace X;\nclass C { TestFilter F; }\n"
        };

        // When / Then
        Breaches(sources).Should().BeEmpty();
    }

    #endregion
}
