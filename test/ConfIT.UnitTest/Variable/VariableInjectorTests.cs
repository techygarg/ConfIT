namespace ConfIT.UnitTest.Variable;

public class VariableInjectorTests
{
    private static VariableStore StoreWith(string testName, string varName, JToken value)
    {
        var store = new VariableStore();
        store.Set(testName, varName, value);
        return store;
    }

    private static TestCase BuildTestCase(
        string path = "/api/users",
        string method = "GET",
        JToken? requestBody = null,
        JToken? responseBody = null,
        Dictionary<string, string>? requestHeaders = null,
        Dictionary<string, string>? requestParams = null)
    {
        return new TestCase
        {
            Api = new TestApi
            {
                Request = new HttpTestRequest
                {
                    Method = method,
                    Path = path,
                    Body = requestBody,
                    Headers = requestHeaders,
                    Params = requestParams
                },
                Response = new HttpTestResponse { StatusCode = 200, Body = responseBody }
            }
        };
    }

    #region API injection

    [Fact]
    public void Inject_PathWithVariable_ReplacesWithStringValue()
    {
        // Given
        var store = StoreWith("ShouldCreateUser", "userId", new JValue("abc-123"));
        var testCase = BuildTestCase("/api/users/{{userId}}");

        // When
        var result = VariableInjector.Inject(testCase, store);

        // Then
        result.Api.Request.Path.Should().Be("/api/users/abc-123");
    }

    [Fact]
    public void Inject_ReferenceWithSpacesInsideTheBraces_ResolvesTheVariable()
    {
        // Given
        var store = StoreWith("ShouldCreateUser", "userId", new JValue("abc-123"));
        var testCase = BuildTestCase("/api/users/{{ userId }}");

        // When
        var result = VariableInjector.Inject(testCase, store);

        // Then
        result.Api.Request.Path.Should().Be("/api/users/abc-123");
    }

    [Fact]
    public void Inject_GeneratorWithSpacesInsideTheBraces_IsGeneratedAndKeepsItsType()
    {
        // Given
        var testCase = BuildTestCase(requestBody: JToken.Parse("""{ "age": "{{ $randomInt(1,9) }}" }"""));

        // When
        var result = VariableInjector.Inject(testCase, new VariableStore());

        // Then
        result.Api.Request.Body!["age"]!.Type.Should().Be(JTokenType.Integer);
    }

    [Fact]
    public void Inject_SpacedCrossTestReferenceAndSpacedGeneratorInsideText_BothResolve()
    {
        // Given
        var store    = StoreWith("ShouldCreateUser", "userId", new JValue("abc-123"));
        var testCase = BuildTestCase("/api/users/{{ ShouldCreateUser.userId }}",
            requestBody: JToken.Parse("""{ "ref": "id-{{ $randomInt(5,5) }}" }"""));

        // When
        var result = VariableInjector.Inject(testCase, store);

        // Then
        result.Api.Request.Path.Should().Be("/api/users/abc-123");
        result.Api.Request.Body!["ref"]!.Value<string>().Should().Be("id-5");
    }

    [Fact]
    public void Inject_PathWithFullPrefix_ResolvesCorrectly()
    {
        // Given
        var store = StoreWith("ShouldCreateUser", "userId", new JValue("abc-123"));
        var testCase = BuildTestCase("/api/users/{{ShouldCreateUser.userId}}");

        // When
        var result = VariableInjector.Inject(testCase, store);

        // Then
        result.Api.Request.Path.Should().Be("/api/users/abc-123");
    }

    [Fact]
    public void Inject_BodyWithExactVariable_PreservesNumberType()
    {
        // Given
        var store = StoreWith("ShouldCreateUser", "score", new JValue(42));
        var testCase = BuildTestCase(requestBody: JToken.Parse("""{"score":"{{score}}"}"""));

        // When
        var result = VariableInjector.Inject(testCase, store);

        // Then
        result.Api.Request.Body!["score"]!.Type.Should().Be(JTokenType.Integer);
        result.Api.Request.Body!["score"]!.Value<int>().Should().Be(42);
    }

    [Fact]
    public void Inject_BodyWithEmbeddedVariable_StringifiesValue()
    {
        // Given
        var store = StoreWith("ShouldCreateUser", "userId", new JValue("abc-123"));
        var testCase = BuildTestCase(requestBody: JToken.Parse("""{"ref":"user-{{userId}}-v1"}"""));

        // When
        var result = VariableInjector.Inject(testCase, store);

        // Then
        result.Api.Request.Body!["ref"]!.Value<string>().Should().Be("user-abc-123-v1");
    }

    [Fact]
    public void Inject_Params_ReplacesValues()
    {
        // Given
        var store = StoreWith("ShouldCreateUser", "userEmail", new JValue("alice@example.com"));
        var testCase = BuildTestCase(requestParams: new Dictionary<string, string> { { "filter", "{{userEmail}}" } });

        // When
        var result = VariableInjector.Inject(testCase, store);

        // Then
        result.Api.Request.Params!["filter"].Should().Be("alice@example.com");
    }

    [Fact]
    public void Inject_Headers_ReplacesValues()
    {
        // Given
        var store = StoreWith("ShouldGetToken", "authToken", new JValue("token-xyz"));
        var testCase = BuildTestCase(requestHeaders: new Dictionary<string, string>
        {
            { "Authorization", "Bearer {{authToken}}" }
        });

        // When
        var result = VariableInjector.Inject(testCase, store);

        // Then
        result.Api.Request.Headers!["Authorization"].Should().Be("Bearer token-xyz");
    }

    [Fact]
    public void Inject_ResponseBody_ReplacesVariableInExpectedAssertion()
    {
        // Given
        var store = StoreWith("ShouldCreateUser", "userId", new JValue("abc-123"));
        var testCase = BuildTestCase(responseBody: JToken.Parse("""{"id":"{{userId}}"}"""));

        // When
        var result = VariableInjector.Inject(testCase, store);

        // Then
        result.Api.Response.Body!["id"]!.Value<string>().Should().Be("abc-123");
    }

    [Fact]
    public void Inject_NestedBodyObject_ReplacesVariables()
    {
        // Given
        var store = StoreWith("ShouldCreateUser", "userId", new JValue("abc-123"));
        var testCase = BuildTestCase(requestBody: JToken.Parse("""{"user":{"id":"{{userId}}","name":"Alice"}}"""));

        // When
        var result = VariableInjector.Inject(testCase, store);

        // Then
        result.Api.Request.Body!["user"]!["id"]!.Value<string>().Should().Be("abc-123");
        result.Api.Request.Body!["user"]!["name"]!.Value<string>().Should().Be("Alice");
    }

    #endregion

    #region Mock interaction injection

    [Fact]
    public void Inject_MockInteractionPath_ReplacesVariable()
    {
        // Given
        var store = StoreWith("ShouldCreateUser", "userId", new JValue("abc-123"));
        var testCase = BuildTestCase();
        testCase.Mock = new TestMock
        {
            Interactions =
            [
                new MockInteraction
                {
                    Request = new HttpTestRequest { Method = "GET", Path = "/api/users/{{userId}}" },
                    Response = new HttpTestResponse { StatusCode = 200 }
                }
            ]
        };

        // When
        var result = VariableInjector.Inject(testCase, store);

        // Then
        result.Mock!.Interactions[0].Request.Path.Should().Be("/api/users/abc-123");
    }

    [Fact]
    public void Inject_MockInteractionResponseBody_ReplacesVariable()
    {
        // Given
        var store = StoreWith("ShouldCreateUser", "userId", new JValue("abc-123"));
        var testCase = BuildTestCase();
        testCase.Mock = new TestMock
        {
            Interactions =
            [
                new MockInteraction
                {
                    Request = new HttpTestRequest { Method = "GET", Path = "/api/users" },
                    Response = new HttpTestResponse
                    {
                        StatusCode = 200,
                        Body = JToken.Parse("""{"id":"{{userId}}"}""")
                    }
                }
            ]
        };

        // When
        var result = VariableInjector.Inject(testCase, store);

        // Then
        result.Mock!.Interactions[0].Response.Body!["id"]!.Value<string>().Should().Be("abc-123");
    }

    #endregion

    #region Environment variables

    [Fact]
    public void Inject_EnvVariable_ResolvesFromEnvironment()
    {
        // Given
        Environment.SetEnvironmentVariable("TEST_API_KEY", "secret-key-123");
        var store = new VariableStore();
        var testCase = BuildTestCase(requestHeaders: new Dictionary<string, string>
        {
            { "X-Api-Key", "${TEST_API_KEY}" }
        });

        try
        {
            // When
            var result = VariableInjector.Inject(testCase, store);

            // Then
            result.Api.Request.Headers!["X-Api-Key"].Should().Be("secret-key-123");
        }
        finally
        {
            Environment.SetEnvironmentVariable("TEST_API_KEY", null);
        }
    }

    #endregion

    #region Isolation and error cases

    [Fact]
    public void Inject_UndefinedVariable_ThrowsUndefinedException()
    {
        // Given
        var store = new VariableStore();
        var testCase = BuildTestCase("/api/users/{{userId}}");

        // When
        var act = () => VariableInjector.Inject(testCase, store);

        // Then
        act.Should().Throw<UndefinedVariableException>().WithMessage("*userId*");
    }

    [Fact]
    public void Inject_OriginalTestCase_IsNotMutated()
    {
        // Given
        var store = StoreWith("ShouldCreateUser", "userId", new JValue("abc-123"));
        var testCase = BuildTestCase("/api/users/{{userId}}");
        var originalPath = testCase.Api.Request.Path;

        // When
        VariableInjector.Inject(testCase, store);

        // Then
        testCase.Api.Request.Path.Should().Be(originalPath);
    }

    [Fact]
    public void Inject_NoVariables_ReturnsEquivalentCopy()
    {
        // Given
        var store = new VariableStore();
        var testCase = BuildTestCase("/api/users/123");

        // When
        var result = VariableInjector.Inject(testCase, store);

        // Then
        result.Api.Request.Path.Should().Be("/api/users/123");
    }

    #endregion

    #region Generators and test vars

    private static TestCase WithVars(TestCase testCase, string varsJson)
    {
        testCase.Vars = JObject.Parse(varsJson);
        return testCase;
    }

    [Fact]
    public void Inject_GeneratorTwiceInOneString_ProducesDifferentValues()
    {
        // Given
        var testCase = BuildTestCase("/api/{{$uuid}}/{{$uuid}}");

        // When
        var result = VariableInjector.Inject(testCase, new VariableStore());

        // Then
        var segments = result.Api.Request.Path!.Split('/', StringSplitOptions.RemoveEmptyEntries);
        segments.Should().HaveCount(3);
        segments[1].Should().NotBe(segments[2]);
    }

    [Fact]
    public void Inject_GeneratorAsWholeValue_KeepsTheJsonType()
    {
        // Given
        var body = JObject.Parse("""{ "whole": "{{$randomInt(1,5)}}", "embedded": "n-{{$randomInt(1,5)}}", "epoch": "{{$timestamp}}" }""");
        var testCase = BuildTestCase(requestBody: body);

        // When
        var result = VariableInjector.Inject(testCase, new VariableStore());

        // Then
        var sent = (JObject)result.Api.Request.Body!;
        sent["whole"]!.Type.Should().Be(JTokenType.Integer);
        sent["embedded"]!.Type.Should().Be(JTokenType.String);
        sent["epoch"]!.Type.Should().Be(JTokenType.Integer);
    }

    [Fact]
    public void Inject_VarsDeclaredInOrder_LaterVarBuildsOnEarlierOne()
    {
        // Given
        var testCase = WithVars(
            BuildTestCase(requestBody: JObject.Parse("""{ "a": "{{a}}", "b": "{{b}}" }""")),
            """{ "a": "{{$uuid}}", "b": "id-{{a}}" }""");

        // When
        var result = VariableInjector.Inject(testCase, new VariableStore());

        // Then
        var sent = (JObject)result.Api.Request.Body!;
        sent["b"]!.Value<string>().Should().Be("id-" + sent["a"]!.Value<string>());
    }

    [Fact]
    public void Inject_VarUsedInRequestAndExpectedBody_SameValueBothPlaces()
    {
        // Given
        var testCase = WithVars(
            BuildTestCase(
                requestBody: JObject.Parse("""{ "email": "{{email}}" }"""),
                responseBody: JObject.Parse("""{ "email": "{{email}}" }""")),
            """{ "email": "{{$randomEmail}}" }""");

        // When
        var result = VariableInjector.Inject(testCase, new VariableStore());

        // Then
        var sent     = result.Api.Request.Body!["email"]!.Value<string>();
        var expected = result.Api.Response.Body!["email"]!.Value<string>();
        sent.Should().EndWith("@example.com");
        expected.Should().Be(sent);
    }

    [Fact]
    public void Inject_VarUsedInMockAndApi_SameValueBothPlaces()
    {
        // Given
        var testCase = WithVars(
            BuildTestCase("/api/user", "POST", requestBody: JObject.Parse("""{ "email": "{{email}}" }""")),
            """{ "email": "{{$randomEmail}}" }""");
        testCase.Mock = new TestMock
        {
            Interactions =
            [
                new MockInteraction
                {
                    Request  = new HttpTestRequest { Method = "GET", Path = "/api/demo/{{email}}" },
                    Response = new HttpTestResponse { StatusCode = 200, Body = JObject.Parse("""{ "for": "{{email}}" }""") }
                }
            ]
        };

        // When
        var result = VariableInjector.Inject(testCase, new VariableStore());

        // Then
        var email       = result.Api.Request.Body!["email"]!.Value<string>()!;
        var interaction = result.Mock!.Interactions[0];
        interaction.Request.Path.Should().Be($"/api/demo/{email}");
        interaction.Response.Body!["for"]!.Value<string>().Should().Be(email);
    }

    [Fact]
    public void Inject_NestedVar_IsEvaluatedOnceAndCopiedForEachUse()
    {
        // Given
        var testCase = WithVars(
            BuildTestCase(
                requestBody: JObject.Parse("""{ "profile": "{{profile}}" }"""),
                responseBody: JObject.Parse("""{ "profile": "{{profile}}" }""")),
            """{ "profile": { "id": "{{$uuid}}" } }""");

        // When
        var result = VariableInjector.Inject(testCase, new VariableStore());

        // Then
        var sent     = (JObject)result.Api.Request.Body!["profile"]!;
        var expected = (JObject)result.Api.Response.Body!["profile"]!;
        Guid.TryParse(sent["id"]!.Value<string>(), out _).Should().BeTrue();
        expected["id"]!.Value<string>().Should().Be(sent["id"]!.Value<string>());

        sent["id"] = "changed";
        expected["id"]!.Value<string>().Should().NotBe("changed");
    }

    [Fact]
    public void Inject_VarWithSameNameAsAnotherTestsVariable_OwnVarWins()
    {
        // Given
        var store    = StoreWith("OtherTest", "id", new JValue("from-other-test"));
        var testCase = WithVars(
            BuildTestCase(requestBody: JObject.Parse("""{ "id": "{{id}}" }""")),
            """{ "id": "mine" }""");

        // When
        var result = VariableInjector.Inject(testCase, store, "ThisTest");

        // Then
        result.Api.Request.Body!["id"]!.Value<string>().Should().Be("mine");
    }

    [Fact]
    public void Inject_OwnTestNamePrefix_ResolvesTheOwnVar()
    {
        // Given
        var testCase = WithVars(
            BuildTestCase(requestBody: JObject.Parse("""{ "email": "{{CreateUser.email}}" }""")),
            """{ "email": "{{$randomEmail}}" }""");

        // When
        var result = VariableInjector.Inject(testCase, new VariableStore(), "CreateUser");

        // Then
        result.Api.Request.Body!["email"]!.Value<string>().Should().EndWith("@example.com");
    }

    [Fact]
    public void Inject_TestNameGiven_RecordsVarsForOtherTestsToReachByFullName()
    {
        // Given
        var store    = new VariableStore();
        var testCase = WithVars(BuildTestCase(), """{ "email": "{{$randomEmail}}" }""");

        // When
        var result = VariableInjector.Inject(testCase, store, "CreateUser");

        // Then
        var used = result.Vars!["email"]!.Value<string>();
        store.Resolve("CreateUser", "email").Value<string>().Should().Be(used);
    }

    [Fact]
    public void Inject_TestNameGiven_VarIsNotReachableByShortName()
    {
        // Given
        var store    = new VariableStore();
        var testCase = WithVars(BuildTestCase(), """{ "email": "{{$randomEmail}}" }""");
        VariableInjector.Inject(testCase, store, "CreateUser");

        // When
        Action act = () => store.Resolve("email");

        // Then
        act.Should().Throw<UndefinedVariableException>();
    }

    [Fact]
    public void Inject_NoTestNameGiven_DoesNotRecordVars()
    {
        // Given
        var store    = new VariableStore();
        var testCase = WithVars(BuildTestCase(), """{ "email": "{{$randomEmail}}" }""");

        // When
        VariableInjector.Inject(testCase, store);

        // Then
        Action act = () => store.Resolve("CreateUser", "email");
        act.Should().Throw<UndefinedVariableException>();
    }

    [Fact]
    public void Inject_VarNamedLikeAnExtractedVariable_ThrowsTheCollisionError()
    {
        // Given
        var testCase = WithVars(BuildTestCase(), """{ "userId": "{{$uuid}}" }""");
        testCase.Api.Response.Extract = new Dictionary<string, string> { ["userId"] = "$.body.id" };

        // When
        Action act = () => VariableInjector.Inject(testCase, new VariableStore(), "CreateUser");

        // Then
        act.Should().Throw<VariableCollisionException>().WithMessage("*'userId'*'CreateUser'*");
    }

    [Fact]
    public void Inject_VarReferencingAnUndefinedVariable_ThrowsTheUndefinedVariableError()
    {
        // Given
        var testCase = WithVars(BuildTestCase(), """{ "x": "{{nope}}" }""");

        // When
        Action act = () => VariableInjector.Inject(testCase, new VariableStore(), "CreateUser");

        // Then
        act.Should().Throw<UndefinedVariableException>().WithMessage("*'nope'*");
    }

    [Fact]
    public void Inject_UnknownGenerator_ThrowsNamingIt()
    {
        // Given
        var testCase = BuildTestCase("/api/{{$uuidd}}");

        // When
        Action act = () => VariableInjector.Inject(testCase, new VariableStore());

        // Then
        act.Should().Throw<InvalidGeneratorException>().WithMessage("*'$uuidd'*Supported generators*");
    }

    [Fact]
    public void Inject_TestWithoutVars_BehavesAsBefore()
    {
        // Given
        var store    = StoreWith("CreateUser", "userId", new JValue("42"));
        var testCase = BuildTestCase("/api/users/{{userId}}");

        // When
        var result = VariableInjector.Inject(testCase, store, "GetUser");

        // Then
        result.Api.Request.Path.Should().Be("/api/users/42");
        result.Vars.Should().BeNull();
    }

    #endregion

    #region Assertion operands

    [Fact]
    public void Inject_AssertOperandReferencingAVariable_KeepsTheJsonType()
    {
        // Given
        var store = new VariableStore();
        store.Set("Create", "assertUserId", new JValue(42));
        var testCase = new TestCase
        {
            Api = new TestApi
            {
                Request  = new HttpTestRequest { Method = "GET", Path = "/x" },
                Response = new HttpTestResponse
                {
                    StatusCode = 200,
                    Matcher = new Matcher
                    {
                        Assert =
                        [
                            new AssertRule
                            {
                                Path = "$.body.id",
                                Operators = new Dictionary<string, JToken> { ["eq"] = "{{assertUserId}}", ["startsWith"] = "id-{{assertUserId}}" }
                            }
                        ]
                    }
                }
            }
        };

        // When
        var resolved = VariableInjector.Inject(testCase, store);

        // Then
        var operators = resolved.Api.Response.Matcher!.Assert![0].Operators;
        operators["eq"].Type.Should().Be(JTokenType.Integer);
        operators["eq"].Value<int>().Should().Be(42);
        operators["startsWith"].Value<string>().Should().Be("id-42");
    }

    #endregion
}
