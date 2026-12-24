namespace ConfIT.UnitTest.Matching;

public class HeaderVerifierTests
{
    private static ResponseHeaders Actual(params (string Name, string Value)[] headers)
    {
        var response = new HttpResponseMessage { Content = new StringContent("") };
        foreach (var (name, value) in headers)
        {
            if (name.StartsWith("Content-", StringComparison.OrdinalIgnoreCase))
            {
                response.Content.Headers.Remove(name);
                response.Content.Headers.TryAddWithoutValidation(name, value);
            }
            else
            {
                response.Headers.TryAddWithoutValidation(name, value);
            }
        }

        return ResponseHeaders.From(response);
    }

    private static Dictionary<string, string?> Expect(params (string Name, string? Value)[] headers) =>
        headers.ToDictionary(header => header.Name, header => header.Value);

    private static IReadOnlyList<string> Verify(
        Dictionary<string, string?>? expected, ResponseHeaders actual, HeaderMatcher? rules = null,
        Dictionary<string, SemanticMatcherFunc>? custom = null, Func<string, bool>? isSecret = null) =>
        HeaderVerifier.Verify(expected, rules, actual, custom, isSecret);

    private static bool SecretSessionAndKey(string name) =>
        name.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase) || name.Equals("X-Api-Key", StringComparison.OrdinalIgnoreCase);

    #region Exact values

    [Fact]
    public void Verify_ExpectedHeaderMatches_ReturnsNoFailures() =>
        Verify(Expect(("Location", "/api/user/42")), Actual(("Location", "/api/user/42"))).Should().BeEmpty();

    [Fact]
    public void Verify_ExpectedNameInADifferentCase_FindsTheHeader() =>
        Verify(Expect(("location", "/api/user/42")), Actual(("LOCATION", "/api/user/42"))).Should().BeEmpty();

    [Fact]
    public void Verify_ContentHeaderListed_IsComparedLikeAnyOtherHeader()
    {
        // Given — Content-Length is a content header in .NET, not a response header
        var failures = Verify(Expect(("Content-Language", "en")), Actual(("Content-Language", "de")));

        // Then
        failures.Should().Equal("Header 'Content-Language': expected 'en', but the response had 'de'");
    }

    [Fact]
    public void Verify_SeveralValues_AreComparedJoinedWithACommaAndSpace()
    {
        // Given
        var response = new HttpResponseMessage();
        response.Headers.Add("X-Multi", "a");
        response.Headers.Add("X-Multi", "b");
        var actual = ResponseHeaders.From(response);

        // Then
        Verify(Expect(("X-Multi", "a, b")), actual).Should().BeEmpty();
        Verify(Expect(("X-Multi", "b, a")), actual).Should().Equal(
            "Header 'X-Multi': expected 'b, a', but the response had 'a, b'");
    }

    [Fact]
    public void Verify_ValueDiffers_NamesTheHeaderAndBothValues() =>
        Verify(Expect(("Location", "/api/user/42")), Actual(("Location", "/api/other"))).Should().Equal(
            "Header 'Location': expected '/api/user/42', but the response had '/api/other'");

    [Fact]
    public void Verify_ValueDiffersOnlyInCase_Fails() =>
        Verify(Expect(("X-Env", "prod")), Actual(("X-Env", "PROD"))).Should().ContainSingle();

    [Fact]
    public void Verify_ExpectedHeaderMissing_SaysTheResponseDidNotCarryIt() =>
        Verify(Expect(("Location", "/api/user/42")), Actual()).Should().Equal(
            "Header 'Location': expected '/api/user/42', but the response did not carry this header");

    [Fact]
    public void Verify_NoHeadersListed_IgnoresEveryHeaderTheResponseCarries() =>
        Verify(null, Actual(("Server", "Kestrel"), ("Date", "now"))).Should().BeEmpty();

    [Fact]
    public void Verify_SeveralHeadersWrong_ReportsEachInTheOrderListed()
    {
        // When
        var failures = Verify(Expect(("A", "1"), ("B", "2")), Actual(("A", "x"), ("B", "y")));

        // Then
        failures.Should().HaveCount(2);
        failures[0].Should().StartWith("Header 'A'");
        failures[1].Should().StartWith("Header 'B'");
    }

    #endregion

    #region Absent headers

    [Fact]
    public void Verify_NullExpectationAndHeaderAbsent_Passes() =>
        Verify(Expect(("X-Powered-By", null)), Actual()).Should().BeEmpty();

    [Fact]
    public void Verify_NullExpectationAndHeaderPresent_NamesTheHeaderAndItsValue() =>
        Verify(Expect(("X-Powered-By", null)), Actual(("x-powered-by", "ASP.NET"))).Should().Equal(
            "Header 'X-Powered-By': expected it to be absent, but the response had 'ASP.NET'");

    #endregion

    #region Content-Type

    [Fact]
    public void Verify_ContentTypeWithoutParametersAgainstOneWithCharset_ComparesTheMediaType() =>
        Verify(Expect(("Content-Type", "application/json")), Actual(("Content-Type", "application/json; charset=utf-8")))
            .Should().BeEmpty();

    [Fact]
    public void Verify_ContentTypeMediaTypeInADifferentCase_Passes() =>
        Verify(Expect(("Content-Type", "Application/JSON")), Actual(("Content-Type", "application/json; charset=utf-8")))
            .Should().BeEmpty();

    [Fact]
    public void Verify_ContentTypeMediaTypeDiffers_ShowsExpectedAndActualMediaType() =>
        Verify(Expect(("Content-Type", "text/plain")), Actual(("Content-Type", "application/json; charset=utf-8")))
            .Should().Equal("Header 'Content-Type': expected media type 'text/plain', but the response had 'application/json'");

    [Fact]
    public void Verify_ContentTypeWithParameters_MustMatchInFull()
    {
        // Then
        Verify(Expect(("Content-Type", "application/json; charset=utf-8")),
            Actual(("Content-Type", "application/json; charset=utf-8"))).Should().BeEmpty();
        Verify(Expect(("Content-Type", "application/json; charset=utf-8")),
            Actual(("Content-Type", "application/json; charset=utf-16"))).Should().ContainSingle()
            .Which.Should().Contain("charset=utf-8").And.Contain("charset=utf-16");
    }

    [Fact]
    public void Verify_MediaTypeValueOnAHeaderOtherThanContentType_ComparesTheWholeValue() =>
        Verify(Expect(("X-Format", "application/json")), Actual(("X-Format", "application/json; v=2"))).Should().ContainSingle();

    #endregion

    #region Pattern rules

    private static HeaderMatcher Pattern(string name, string regex) =>
        new() { Pattern = new Dictionary<string, string> { [name] = regex } };

    private static HeaderMatcher Semantic(string name, string spec) =>
        new() { Semantic = new Dictionary<string, string> { [name] = spec } };

    [Fact]
    public void Verify_PatternMatches_Passes() =>
        Verify(null, Actual(("Location", "/api/user/42")), Pattern("Location", @"^/api/user/\d+$")).Should().BeEmpty();

    [Fact]
    public void Verify_PatternDoesNotMatch_NamesTheHeaderThePatternAndTheValue() =>
        Verify(null, Actual(("Location", "/api/other")), Pattern("location", @"^/api/user/\d+$")).Should().Equal(
            @"Header 'location' [pattern ^/api/user/\d+$]: value '/api/other' does not match");

    [Fact]
    public void Verify_PatternForAHeaderTheResponseLacks_FailsAsMissing() =>
        Verify(null, Actual(), Pattern("Location", "^/")).Should().Equal(
            "Header 'Location' [pattern ^/]: the header was missing from the response");

    [Fact]
    public void Verify_HeaderListedExactlyAndAlsoUnderAPattern_IsCheckedByThePatternOnly() =>
        Verify(Expect(("Location", "/wrong/exact/value")), Actual(("Location", "/api/user/42")),
            Pattern("LOCATION", @"^/api/user/\d+$")).Should().BeEmpty();

    #endregion

    #region Semantic rules

    [Fact]
    public void Verify_SemanticMatcherHolds_Passes() =>
        Verify(null, Actual(("X-Request-Id", "3f2504e0-4f89-11d3-9a0c-0305e82c3301")), Semantic("X-Request-Id", "isUuid"))
            .Should().BeEmpty();

    [Fact]
    public void Verify_SemanticMatcherFails_NamesTheHeaderAndTheMatcher()
    {
        // When
        var failures = Verify(null, Actual(("X-Request-Id", "not-a-uuid")), Semantic("X-Request-Id", "isUuid"));

        // Then
        failures.Should().ContainSingle().Which.Should()
            .StartWith("Header 'X-Request-Id' [isUuid]:").And.Contain("not-a-uuid");
    }

    [Fact]
    public void Verify_SemanticRuleForAHeaderTheResponseLacks_FailsAsMissing() =>
        Verify(null, Actual(), Semantic("X-Request-Id", "isUuid")).Should().Equal(
            "Header 'X-Request-Id' [isUuid]: the header was missing from the response");

    [Fact]
    public void Verify_CustomMatcherNamedInTheRule_IsApplied()
    {
        // Given
        var custom = new Dictionary<string, SemanticMatcherFunc>
        {
            ["isShort"] = (value, _) => value.ToString().Length <= 3 ? null : $"'{value}' is too long"
        };

        // When
        var failures = Verify(null, Actual(("X-Code", "ABCDEFG")), Semantic("X-Code", "isShort"), custom);

        // Then
        failures.Should().Equal("Header 'X-Code' [isShort]: 'ABCDEFG' is too long");
    }

    [Fact]
    public void Verify_NumericMatcherOnAHeader_FailsBecauseHeaderValuesAreText() =>
        Verify(null, Actual(("X-Count", "5")), Semantic("X-Count", "greaterThan(1)")).Should().ContainSingle()
            .Which.Should().Contain("requires a numeric field");

    #endregion

    #region Secret headers

    // A failure about a secret header says which header and what kind of failure, never a value.

    [Fact]
    public void Verify_SecretHeaderValueDiffers_ShowsNeitherTheExpectedNorTheActualValue()
    {
        // When
        var failures = Verify(Expect(("Set-Cookie", "session=0ther")), Actual(("Set-Cookie", "session=r3al")), isSecret: SecretSessionAndKey);

        // Then
        failures.Should().ContainSingle().Which.Should().StartWith("Header 'Set-Cookie'")
            .And.NotContain("0ther").And.NotContain("r3al");
    }

    [Fact]
    public void Verify_SecretHeaderExpectedAbsentButPresent_DoesNotShowTheValueItHad()
    {
        // When
        var failures = Verify(Expect(("Set-Cookie", null)), Actual(("Set-Cookie", "session=r3al")), isSecret: SecretSessionAndKey);

        // Then
        failures.Should().ContainSingle().Which.Should().Contain("expected it to be absent").And.NotContain("r3al");
    }

    [Fact]
    public void Verify_SecretHeaderMissingFromTheResponse_DoesNotShowTheExpectedValue()
    {
        // When
        var failures = Verify(Expect(("X-Api-Key", "k3y-expected")), Actual(), isSecret: SecretSessionAndKey);

        // Then
        failures.Should().ContainSingle().Which.Should().Contain("did not carry this header").And.NotContain("k3y-expected");
    }

    [Fact]
    public void Verify_SecretHeaderFailsItsPattern_ShowsThePatternButNotTheValue()
    {
        // When
        var failures = Verify(null, Actual(("X-Api-Key", "k3y-r3al")), Pattern("X-Api-Key", @"^\d+$"), isSecret: SecretSessionAndKey);

        // Then
        failures.Should().ContainSingle().Which.Should().Contain(@"[pattern ^\d+$]").And.NotContain("k3y-r3al");
    }

    [Fact]
    public void Verify_SecretHeaderFailsItsSemanticRule_DoesNotShowTheValue()
    {
        // Given
        var custom = new Dictionary<string, SemanticMatcherFunc> { ["isShort"] = (value, _) => $"'{value}' is too long" };

        // When
        var failures = Verify(null, Actual(("X-Api-Key", "k3y-r3al")), Semantic("X-Api-Key", "isShort"), custom, SecretSessionAndKey);

        // Then
        failures.Should().ContainSingle().Which.Should().StartWith("Header 'X-Api-Key' [isShort]").And.NotContain("k3y-r3al");
    }

    [Fact]
    public void Verify_HeaderThatIsNotSecretDiffers_StillShowsBothValues()
    {
        // When
        var failures = Verify(Expect(("Location", "/a")), Actual(("Location", "/b")), isSecret: SecretSessionAndKey);

        // Then
        failures.Should().Equal("Header 'Location': expected '/a', but the response had '/b'");
    }

    #endregion
}
