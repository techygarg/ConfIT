using Newtonsoft.Json;

namespace ConfIT.UnitTest.Reader;

public class TestReaderTests : IDisposable
{
    private readonly string _testFolderPath;

    public TestReaderTests()
    {
        _testFolderPath = Path.Combine(Directory.GetCurrentDirectory(), "TestData");
        if (Directory.Exists(_testFolderPath))
            Directory.Delete(_testFolderPath, true);
        Directory.CreateDirectory(_testFolderPath);
    }

    public void Dispose()
    {
        Directory.Delete(_testFolderPath, true);
    }

    [Fact]
    public void GetTestsForFile_WithValidJson_ReturnsTestCases()
    {
        // Given
        var fileName = "valid.json";
        File.WriteAllText(Path.Combine(_testFolderPath, fileName), @"{'test1':{'key':'value'}}");

        // When
        var result = TestReader.GetTestsForAFile(_testFolderPath, fileName).ToList();

        // Then
        result.Should().HaveCount(1);
        result[0][0].Should().Be("test1");
        result[0][1].Should().NotBeNull();
    }

    [Fact]
    public void GetTestsForFile_ReturnsNameValuePairs()
    {
        // Given
        var fileName = "pairs.json";
        File.WriteAllText(Path.Combine(_testFolderPath, fileName),
            @"{'test1':{'prop':'val'},'test2':{'prop2':'val2'}}");

        // When
        var result = TestReader.GetTestsForAFile(_testFolderPath, fileName).ToList();

        // Then
        result.Should().HaveCount(2);
        result[0][0].Should().Be("test1");
        result[1][0].Should().Be("test2");
    }

    [Fact]
    public void GetTestsForFolder_CombinesMultipleFiles()
    {
        // Given
        File.WriteAllText(Path.Combine(_testFolderPath, "file1.json"), @"{'test1':{'key':'value'}}");
        File.WriteAllText(Path.Combine(_testFolderPath, "file2.json"), @"{'test2':{'key':'value'}}");
        File.WriteAllText(Path.Combine(_testFolderPath, "ignore.txt"), "not json");

        // When
        var result = TestReader.GetTestsForAFolder(_testFolderPath).ToList();

        // Then
        result.Should().HaveCount(2);
        result.Should().Contain(x => x[0].ToString() == "test1");
        result.Should().Contain(x => x[0].ToString() == "test2");
    }

    [Fact]
    public void GetTestsForFile_HandlesNestedJsonProperties()
    {
        // Given
        var fileName = "nested.json";
        File.WriteAllText(Path.Combine(_testFolderPath, fileName), @"{'test1':{'nested':{'deep':{'value':123}}}}");

        // When
        var result = TestReader.GetTestsForAFile(_testFolderPath, fileName).ToList();

        // Then
        result.Should().HaveCount(1);
        result[0][1].Should().BeAssignableTo<JToken>();
    }

    [Fact]
    public void GetTestsForFile_ReturnsEmptyForNoTestCases()
    {
        // Given
        var fileName = "empty-object.json";
        File.WriteAllText(Path.Combine(_testFolderPath, fileName), "{}");

        // When
        var result = TestReader.GetTestsForAFile(_testFolderPath, fileName).ToList();

        // Then
        result.Should().BeEmpty();
    }

    [Fact]
    public void GetTestsForFile_ThrowsOnEmptyJsonFile()
    {
        // Given
        var fileName = "empty-file.json";
        File.WriteAllText(Path.Combine(_testFolderPath, fileName), "");

        // When
        var act = () => TestReader.GetTestsForAFile(_testFolderPath, fileName).ToList();

        // Then
        act.Should().Throw<JsonReaderException>();
    }

    [Theory]
    [InlineData("# only a comment\n")]
    [InlineData("- a list\n- not tests\n")]
    public void GetTestsForFile_YamlFileThatIsNotAMapping_FailsNamingTheFile(string content)
    {
        // Given
        var fileName = "not-tests.yaml";
        File.WriteAllText(Path.Combine(_testFolderPath, fileName), content);

        // When
        var act = () => TestReader.GetTestsForAFile(_testFolderPath, fileName).ToList();

        // Then
        act.Should().Throw<InvalidDataException>().WithMessage("*not-tests.yaml*not a mapping*");
    }

    [Fact]
    public void GetTestsForFile_JsonWithASyntaxError_NamesTheFile()
    {
        // Given
        var fileName = "trailing-comma.json";
        File.WriteAllText(Path.Combine(_testFolderPath, fileName), "{ \"A\": { \"api\": {}, } ");

        // When
        var act = () => TestReader.GetTestsForAFile(_testFolderPath, fileName).ToList();

        // Then
        act.Should().Throw<JsonReaderException>().WithMessage("*trailing-comma.json*");
    }

    [Fact]
    public void GetTestsForFile_ThrowsOnInvalidJsonFormat()
    {
        // Given
        var fileName = "invalid.json";
        File.WriteAllText(Path.Combine(_testFolderPath, fileName), "{invalid json}");

        // When
        var act = () => TestReader.GetTestsForAFile(_testFolderPath, fileName).ToList();

        // Then
        act.Should().Throw<JsonReaderException>();
    }

    [Fact]
    public void GetTestsForFolder_ThrowsOnMissingFolder()
    {
        // When
        var act = () => TestReader.GetTestsForAFolder("NonExistentFolder").ToList();

        // Then
        act.Should().Throw<DirectoryNotFoundException>();
    }

    #region Dependency validation

    [Fact]
    public void GetTestsForFile_DependsLeftEmpty_LoadsAsNoPrerequisite()
    {
        // Given — `depends:` with nothing under it (or every entry commented out) is YAML null
        var fileName = "empty-depends.yaml";
        File.WriteAllText(Path.Combine(_testFolderPath, fileName), """
            First:
              depends:
              api: { request: { method: GET, path: /a }, response: { statusCode: 200, body: {} } }
            """);

        // When
        var act = () => TestReader.GetTestsForAFile(_testFolderPath, fileName).ToList();

        // Then
        act.Should().NotThrow();
    }

    [Fact]
    public void GetTestsForFile_TestCarryingTheTeardownMarker_IsRejected()
    {
        // Given — the marker TestReader puts on teardown steps would let an ordinary test ignore the filter
        var fileName = "marker.yaml";
        File.WriteAllText(Path.Combine(_testFolderPath, fileName), """
            Sneaky:
              $teardown: true
              api: { request: { method: GET, path: /a }, response: { statusCode: 200, body: {} } }
            """);

        // When
        var act = () => TestReader.GetTestsForAFile(_testFolderPath, fileName).ToList();

        // Then
        act.Should().Throw<InvalidDataException>().WithMessage("*'Sneaky'*$teardown*");
    }

    [Fact]
    public void GetTestsForFile_DependsWrittenAsOneName_IsRejectedAskingForAList()
    {
        // Given
        var fileName = "scalar-depends.yaml";
        File.WriteAllText(Path.Combine(_testFolderPath, fileName), """
            First:
              api: { request: { method: GET, path: /a }, response: { statusCode: 200, body: {} } }
            Second:
              depends: First
              api: { request: { method: GET, path: /b }, response: { statusCode: 200, body: {} } }
            """);

        // When
        var act = () => TestReader.GetTestsForAFile(_testFolderPath, fileName).ToList();

        // Then
        act.Should().Throw<InvalidDataException>().WithMessage("*'Second'*depends*list*[First]*");
    }

    [Fact]
    public void GetTestsForFile_ValidDependsField_DoesNotThrow()
    {
        // Given
        var fileName = "depends-valid.json";
        File.WriteAllText(Path.Combine(_testFolderPath, fileName),
            """{"TestA":{},"TestB":{"depends":["TestA"]}}""");

        // When
        var act = () => TestReader.GetTestsForAFile(_testFolderPath, fileName).ToList();

        // Then
        act.Should().NotThrow();
    }

    [Fact]
    public void GetTestsForFile_UnknownDepName_ThrowsInvalidDataException()
    {
        // Given
        var fileName = "depends-unknown.json";
        File.WriteAllText(Path.Combine(_testFolderPath, fileName),
            """{"TestA":{"depends":["NonExistent"]}}""");

        // When
        var act = () => TestReader.GetTestsForAFile(_testFolderPath, fileName).ToList();

        // Then
        act.Should().Throw<InvalidDataException>().WithMessage("*NonExistent*");
    }

    [Fact]
    public void GetTestsForFile_ForwardReference_ThrowsInvalidDataException()
    {
        // Given — TestA references TestB which is defined after it
        var fileName = "depends-forward.json";
        File.WriteAllText(Path.Combine(_testFolderPath, fileName),
            """{"TestA":{"depends":["TestB"]},"TestB":{}}""");

        // When
        var act = () => TestReader.GetTestsForAFile(_testFolderPath, fileName).ToList();

        // Then
        act.Should().Throw<InvalidDataException>().WithMessage("*TestB*");
    }

    #endregion

    #region YAML support

    [Fact]
    public void GetTestsForFile_WithYamlExtension_ReturnsTestCases()
    {
        // Given
        var fileName = "valid.yaml";
        File.WriteAllText(Path.Combine(_testFolderPath, fileName),
            "test1:\n  key: value");

        // When
        var result = TestReader.GetTestsForAFile(_testFolderPath, fileName).ToList();

        // Then
        result.Should().HaveCount(1);
        result[0][0].Should().Be("test1");
        result[0][1].Should().BeAssignableTo<JToken>();
    }

    [Fact]
    public void GetTestsForFile_WithYmlExtension_ReturnsTestCases()
    {
        // Given — .yml (not .yaml) is also recognised
        var fileName = "valid.yml";
        File.WriteAllText(Path.Combine(_testFolderPath, fileName),
            "test1:\n  key: value");

        // When
        var result = TestReader.GetTestsForAFile(_testFolderPath, fileName).ToList();

        // Then
        result.Should().HaveCount(1);
        result[0][0].Should().Be("test1");
    }

    [Fact]
    public void GetTestsForFolder_DiscoversBothJsonAndYamlFiles()
    {
        // Given
        File.WriteAllText(Path.Combine(_testFolderPath, "json-tests.json"),
            @"{'jsonTest':{'key':'value'}}");
        File.WriteAllText(Path.Combine(_testFolderPath, "yaml-tests.yaml"),
            "yamlTest:\n  key: value");

        // When
        var result = TestReader.GetTestsForAFolder(_testFolderPath).ToList();

        // Then
        result.Should().HaveCount(2);
        result.Should().Contain(x => x[0].ToString() == "jsonTest");
        result.Should().Contain(x => x[0].ToString() == "yamlTest");
    }

    [Fact]
    public void GetTestsForFolder_DiscoversBothYamlAndYmlExtensions()
    {
        // Given
        File.WriteAllText(Path.Combine(_testFolderPath, "a.yaml"), "test1:\n  key: value");
        File.WriteAllText(Path.Combine(_testFolderPath, "b.yml"), "test2:\n  key: value");

        // When
        var result = TestReader.GetTestsForAFolder(_testFolderPath).ToList();

        // Then
        result.Should().HaveCount(2);
        result.Should().Contain(x => x[0].ToString() == "test1");
        result.Should().Contain(x => x[0].ToString() == "test2");
    }

    [Fact]
    public void GetTestsForFile_InvalidYaml_ThrowsInvalidDataExceptionWithFilename()
    {
        // Given
        var fileName = "bad.yaml";
        var filePath = Path.GetFullPath(Path.Combine(_testFolderPath, fileName));
        File.WriteAllText(filePath, "root:\n\tchild: value");

        // When
        var act = () => TestReader.GetTestsForAFile(_testFolderPath, fileName).ToList();

        // Then
        act.Should().Throw<InvalidDataException>()
            .WithMessage($"*{filePath}*");
    }

    [Fact]
    public void GetTestsForFile_YamlTypes_SurviveRoundTripToJToken()
    {
        // Given — ensures the format adapter preserves types the DSL relies on
        var fileName = "typed.yaml";
        File.WriteAllText(Path.Combine(_testFolderPath, fileName), """
                                                                   TypedTest:
                                                                     statusCode: 201
                                                                     flag: true
                                                                     name: alice
                                                                   """);

        // When
        var result = TestReader.GetTestsForAFile(_testFolderPath, fileName).ToList();

        // Then
        var body = (JObject)result[0][1];
        body["statusCode"]!.Type.Should().Be(JTokenType.Integer);
        body["flag"]!.Type.Should().Be(JTokenType.Boolean);
        body["name"]!.Type.Should().Be(JTokenType.String);
    }

    [Fact]
    public void GetTestsForFile_YamlNestedTooDeep_FailsNamingTheFile()
    {
        // Given
        var fileName = "too-deep.yaml";
        var depth    = string.Concat(Enumerable.Range(0, 70).Select(level => $"{new string(' ', level * 2)}k{level}:\n"));
        File.WriteAllText(Path.Combine(_testFolderPath, fileName), depth + new string(' ', 140) + "leaf: 1\n");

        // When
        var act = () => TestReader.GetTestsForAFile(_testFolderPath, fileName).ToList();

        // Then
        act.Should().Throw<InvalidDataException>().Which.Message.Should().Contain(fileName);
    }

    #endregion

    #region Teardown

    private List<object[]> ReadFile(string fileName, string yaml)
    {
        File.WriteAllText(Path.Combine(_testFolderPath, fileName), yaml);
        return TestReader.GetTestsForAFile(_testFolderPath, fileName).ToList();
    }

    private const string LifecycleWithTeardown = """
        CreateUser:
          api:
            request: { method: POST, path: /api/user }
            response: { statusCode: 201 }
        GetUser:
          depends: [CreateUser]
          api:
            request: { method: GET, path: /api/user/1 }
            response: { statusCode: 200 }
        teardown:
          DeleteUser:
            depends: [CreateUser]
            api:
              request: { method: DELETE, path: /api/user/1 }
              response: { statusCode: 204 }
          GetDeletedUser:
            depends: [DeleteUser]
            api:
              request: { method: GET, path: /api/user/1 }
              response: { statusCode: 404 }
        """;

    [Fact]
    public void GetTestsForFile_FileWithTeardown_ReturnsTheStepsAfterTheTestsAsOrdinaryRows()
    {
        // When
        var rows = ReadFile("with-teardown.yaml", LifecycleWithTeardown);

        // Then
        rows.Select(row => (string)row[0]).Should().Equal("CreateUser", "GetUser", "DeleteUser", "GetDeletedUser");
        rows.Should().OnlyContain(row => row.Length == 3 && (string)row[2] == "with-teardown.yaml");
    }

    [Fact]
    public void GetTestsForFile_TeardownStep_IsMarkedWithTheTestsOfItsFile()
    {
        // When
        var step = ReadFile("marked.yaml", LifecycleWithTeardown)[2][1].Should().BeOfType<JObject>().Subject;

        // Then
        step["$teardown"]!.Value<bool>().Should().BeTrue();
        step["$teardownFor"]!.Values<string>().Should().Equal("CreateUser", "GetUser");
    }

    [Fact]
    public void GetTestsForFile_OrdinaryTests_AreNotMarked()
    {
        // When
        var test = ReadFile("unmarked.yaml", LifecycleWithTeardown)[0][1].Should().BeOfType<JObject>().Subject;

        // Then
        test.ContainsKey("$teardown").Should().BeFalse();
    }

    [Fact]
    public void GetTestsForFile_FileWithoutTeardown_ReturnsExactlyItsTests() =>
        ReadFile("plain.yaml", LifecycleWithTeardown[..LifecycleWithTeardown.IndexOf("teardown:", StringComparison.Ordinal)])
            .Select(row => (string)row[0]).Should().Equal("CreateUser", "GetUser");

    [Fact]
    public void GetTestsForFile_TestNamedTeardown_FailsNamingTheFileAndSayingTheKeyIsReserved()
    {
        // Given
        const string yaml = """
            teardown:
              api:
                request: { method: GET, path: /x }
                response: { statusCode: 200 }
            """;
        File.WriteAllText(Path.Combine(_testFolderPath, "reserved.yaml"), yaml);

        // When
        var act = () => TestReader.GetTestsForAFile(_testFolderPath, "reserved.yaml").ToList();

        // Then
        act.Should().Throw<InvalidDataException>().WithMessage("*'teardown' is a reserved key in '*reserved.yaml'*rename it*");
    }

    [Fact]
    public void GetTestsForFile_StepWithoutAnApiBlock_FailsNamingTheStep()
    {
        // Given
        File.WriteAllText(Path.Combine(_testFolderPath, "no-api.yaml"), """
            Create:
              api:
                request: { method: GET, path: /x }
                response: { statusCode: 200 }
            teardown:
              Oops:
                depends: [Create]
            """);

        // When
        var act = () => TestReader.GetTestsForAFile(_testFolderPath, "no-api.yaml").ToList();

        // Then
        act.Should().Throw<InvalidDataException>().WithMessage("*Teardown step 'Oops'*needs an 'api' block*");
    }

    [Fact]
    public void GetTestsForFile_StepNamedLikeATest_FailsNamingTheStepAndFile()
    {
        // Given
        File.WriteAllText(Path.Combine(_testFolderPath, "same-name.yaml"), """
            DeleteUser:
              api:
                request: { method: DELETE, path: /x }
                response: { statusCode: 204 }
            teardown:
              DeleteUser:
                api:
                  request: { method: DELETE, path: /x }
                  response: { statusCode: 204 }
            """);

        // When
        var act = () => TestReader.GetTestsForAFile(_testFolderPath, "same-name.yaml").ToList();

        // Then
        act.Should().Throw<InvalidDataException>()
            .WithMessage("*Teardown step 'DeleteUser' in '*same-name.yaml' has the same name as a test*");
    }

    [Fact]
    public void GetTestsForFile_StepDependingOnALaterStep_IsRejectedLikeATest()
    {
        // Given
        File.WriteAllText(Path.Combine(_testFolderPath, "forward.yaml"), """
            Create:
              api:
                request: { method: GET, path: /x }
                response: { statusCode: 200 }
            teardown:
              First:
                depends: [Second]
                api:
                  request: { method: GET, path: /x }
                  response: { statusCode: 200 }
              Second:
                api:
                  request: { method: GET, path: /x }
                  response: { statusCode: 200 }
            """);

        // When
        var act = () => TestReader.GetTestsForAFile(_testFolderPath, "forward.yaml").ToList();

        // Then
        act.Should().Throw<InvalidDataException>().WithMessage("*'First'*depends: [Second]*defined after it*");
    }

    #endregion

    #region Matcher settings

    [Fact]
    public void GetTestsForFile_TestWithAnUnknownMatcherMode_FailsNamingTheTestTheKeyAndTheAllowedValues()
    {
        // Given
        const string fileName = "bad-mode.yaml";
        File.WriteAllText(Path.Combine(_testFolderPath, fileName), """
            ShouldFail:
              api:
                request: { method: GET, path: /x }
                response:
                  statusCode: 200
                  matcher:
                    mode: loose
            """);

        // When
        var act = () => TestReader.GetTestsForAFile(_testFolderPath, fileName).ToList();

        // Then
        act.Should().Throw<InvalidDataException>()
            .WithMessage("'ShouldFail.api.response.matcher.mode' must be one of [strict, subset] in *bad-mode.yaml. Got: 'loose'");
    }

    [Fact]
    public void GetTestsForFile_TestWithAllowedMatcherSettings_Loads()
    {
        // Given
        const string fileName = "good-mode.yaml";
        File.WriteAllText(Path.Combine(_testFolderPath, fileName), """
            Fine:
              api:
                request: { method: GET, path: /x }
                response:
                  statusCode: 200
                  matcher:
                    mode: subset
                    arrayOrder: any
            """);

        // When
        var tests = TestReader.GetTestsForAFile(_testFolderPath, fileName).ToList();

        // Then
        tests.Should().ContainSingle();
    }

    #endregion
}
