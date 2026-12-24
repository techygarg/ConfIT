using Newtonsoft.Json;
using YamlDotNet.Core;

namespace ConfIT.UnitTest.Reader;

public class YamlConverterTests
{
    #region Type mapping

    [Fact]
    public void ToJObject_BasicScalars_MapToCorrectJsonTypes()
    {
        // Given
        var yaml = """
                   strVal:  hello
                   intVal:  42
                   boolVal: true
                   nullVal: ~
                   """;

        // When
        var result = YamlConverter.ToJObject(yaml);

        // Then
        result["strVal"]!.Type.Should().Be(JTokenType.String);
        result["intVal"]!.Type.Should().Be(JTokenType.Integer);
        result["boolVal"]!.Type.Should().Be(JTokenType.Boolean);
        result["nullVal"]!.Type.Should().Be(JTokenType.Null);
    }

    [Fact]
    public void ToJObject_NestedStructure_PreservesHierarchy()
    {
        // Given
        var yaml = """
                   api:
                     request:
                       method: POST
                       path: /api/user
                     response:
                       statusCode: 201
                   """;

        // When
        var result = YamlConverter.ToJObject(yaml);

        // Then
        result["api"]!["request"]!["method"]!.Value<string>().Should().Be("POST");
        result["api"]!["request"]!["path"]!.Value<string>().Should().Be("/api/user");
        result["api"]!["response"]!["statusCode"]!.Value<int>().Should().Be(201);
    }

    [Fact]
    public void ToJObject_ArrayValues_PreserveElements()
    {
        // Given
        var yaml = """
                   tags:
                     - user
                     - smoke
                   """;

        // When
        var result = YamlConverter.ToJObject(yaml);

        // Then
        result["tags"]!.Should().HaveCount(2);
        result["tags"]![0]!.Value<string>().Should().Be("user");
        result["tags"]![1]!.Value<string>().Should().Be("smoke");
    }

    #endregion

    #region YAML-specific features

    [Fact]
    public void ToJObject_YamlAnchorsAndAliases_ExpandToSameContentAsInline()
    {
        // Given — anchor defined once, aliased by two distinct nodes.
        // Uses direct alias (*defaults replaces the node) rather than YAML 1.1
        // merge keys (<<: *defaults), which are not supported in dynamic deserialization.
        var yaml = """
                   defaults: &defaults
                     method: GET
                     path: /api/test
                   TestA:
                     request: *defaults
                   TestB:
                     request: *defaults
                   """;

        // When
        var result = YamlConverter.ToJObject(yaml);

        // Then — both nodes have the anchor content fully expanded
        result["TestA"]!["request"]!["method"]!.Value<string>().Should().Be("GET");
        result["TestA"]!["request"]!["path"]!.Value<string>().Should().Be("/api/test");
        result["TestB"]!["request"]!["method"]!.Value<string>().Should().Be("GET");
        result["TestB"]!["request"]!["path"]!.Value<string>().Should().Be("/api/test");
    }

    [Fact]
    public void ToJObject_YamlComments_AreStrippedTransparently()
    {
        // Given
        var yaml = """
                   # standalone comment
                   name: alice # inline comment
                   age: 30
                   """;

        // When
        var result = YamlConverter.ToJObject(yaml);

        // Then — only the two data properties survive; no comment artefacts
        result.Properties().Should().HaveCount(2);
        result["name"]!.Value<string>().Should().Be("alice");
        result["age"]!.Value<int>().Should().Be(30);
    }

    [Fact]
    public void ToJObject_NumberWithUnderscores_StaysAString()
    {
        // Given
        var yaml = "a: 1_000";

        // When
        var result = YamlConverter.ToJObject(yaml);

        // Then
        result["a"]!.Type.Should().Be(JTokenType.String);
        result["a"]!.Value<string>().Should().Be("1_000");
    }

    [Theory]
    [InlineData("a: |\n  l1\n  l2\n", "l1\nl2\n")]
    [InlineData("a: |\r\n  l1\r\n  l2\r\n", "l1\nl2\n")]
    [InlineData("a: |-\n  l1\n  l2\n", "l1\nl2")]
    [InlineData("a: >\n  l1\n  l2\n", "l1 l2\n")]
    [InlineData("a: >\r\n  l1\r\n  l2\r\n", "l1 l2\n")]
    public void ToJObject_BlockScalar_ReadsTheSameWhateverTheLineEnding(string yaml, string expected) =>
        YamlConverter.ToJObject(yaml)["a"]!.Value<string>().Should().Be(expected);

    [Fact]
    public void ToJObject_QuotedEmptyKey_IsAPropertyWithAnEmptyName()
    {
        // Given
        var yaml = "'': 1\nb: 2";

        // When
        var result = YamlConverter.ToJObject(yaml);

        // Then
        result.ToString(Formatting.None).Should().Be("""{"":1,"b":2}""");
    }

    [Fact]
    public void ToJObject_BareEmptyKey_ThrowsYamlException()
    {
        // Given
        var yaml = ": 1";

        // When
        var act = () => YamlConverter.ToJObject(yaml);

        // Then
        act.Should().Throw<YamlException>();
    }

    [Fact]
    public void ToJObject_MergeKey_IsKeptAsAPropertyNotMerged()
    {
        // Given
        var yaml = """
                   base: &b
                     k: 1
                   c:
                     <<: *b
                     z: 2
                   """;

        // When
        var result = YamlConverter.ToJObject(yaml);

        // Then
        result["c"]!.ToString(Formatting.None).Should().Be("""{"<<":{"k":1},"z":2}""");
    }

    #endregion

    #region Error handling

    [Fact]
    public void ToJObject_InvalidYaml_ThrowsYamlException()
    {
        // Given — tab character is forbidden for indentation in YAML
        var invalidYaml = "root:\n\tchild: value";

        // When
        var act = () => YamlConverter.ToJObject(invalidYaml);

        // Then
        act.Should().Throw<YamlException>();
    }

    #endregion
}