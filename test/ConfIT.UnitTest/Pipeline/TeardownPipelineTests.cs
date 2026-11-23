namespace ConfIT.UnitTest.Pipeline;

/// <summary>
///     A file's teardown steps through the real pipeline. The harness renames every run, so each step is written after
///     the run of the test it follows and names that test's generated name in <c>$teardownFor</c>, the marker
///     <c>TestReader</c> sets on the steps of a real file.
/// </summary>
public class TeardownPipelineTests
{
    private const string Test = """
        { "Create": { "tags": ["keep"], "api": {
            "request": { "method": "POST", "path": "/api/user", "body": { "name": "a" } },
            "response": { "statusCode": 200, "body": {} } } } }
        """;

    private static string Step(string fileTest, string body = "", string depends = "", string path = "/api/user/7", int status = 204, string method = "DELETE") => $$"""
        { "Cleanup": { "$teardown": true, "$teardownFor": ["{{fileTest}}"] {{depends}}, "api": {
            "request": { "method": "{{method}}", "path": "{{path}}" },
            "response": { "statusCode": {{status}} {{body}} } } } }
        """;

    private static PipelineHarness Answering(HttpStatusCode status, string body = "{}", TestFilter? filter = null) =>
        new(new StubResponse(status, body), filter: filter);

    [Fact]
    public async Task Run_FileTestPassed_TheStepRuns()
    {
        // Given
        using var harness = Answering(HttpStatusCode.OK);
        var test = await harness.Run(Test);

        // When
        var step = await harness.Run(Step(test.TestName, status: 200, body: """, "body": {}"""));

        // Then
        step.Passed.Should().BeTrue(step.Message);
        harness.CallCount.Should().Be(2);
    }

    [Fact]
    public async Task Run_FileTestFailed_TheStepStillRuns()
    {
        // Given — the response is a 500, so the test fails
        using var harness = Answering(HttpStatusCode.InternalServerError);
        var test = await harness.Run(Test);
        test.Passed.Should().BeFalse();

        // When
        var step = await harness.Run(Step(test.TestName, status: 500, body: """, "body": {}"""));

        // Then
        step.Passed.Should().BeTrue(step.Message);
        harness.CallCount.Should().Be(2);
    }

    [Fact]
    public async Task Run_NoTestOfTheFileRan_TheStepIsSkippedWithAReasonAndSendsNothing()
    {
        // Given — a filter that selects none of the file's tests
        using var harness = Answering(HttpStatusCode.OK, filter: TestFilter.CreateForTags("something-else"));
        var test = await harness.Run(Test);

        // When
        var step = await harness.Run(Step(test.TestName));

        // Then
        step.Passed.Should().BeTrue(step.Message);
        harness.CallCount.Should().Be(0);
        harness.Logged.Should().HaveCount(2);                 // the filtered test, then the step
        harness.Logged.Last().Should().Contain("Skipping: Cleanup").And.Contain("no test of this file ran");
    }

    [Fact]
    public async Task Run_FilterSelectsOneTestOfTheFile_TheStepRunsAlthoughItMatchesNoTag()
    {
        // Given — the step has no tags; a tag filter would skip an ordinary test like it
        using var harness = Answering(HttpStatusCode.OK, filter: TestFilter.CreateForTags("keep"));
        var test = await harness.Run(Test);

        // When
        var step = await harness.Run(Step(test.TestName, status: 200, body: """, "body": {}"""));

        // Then
        step.Passed.Should().BeTrue(step.Message);
        harness.CallCount.Should().Be(2);
        harness.Logged.Should().BeEmpty();
    }

    [Fact]
    public async Task Run_StepUsesAVariableThatWasNeverExtracted_IsSkippedNamingItAndNotFailed()
    {
        // Given
        using var harness = Answering(HttpStatusCode.OK);
        var test = await harness.Run(Test);
        var missing = $"neverExtracted{Guid.NewGuid():N}";

        // When
        var step = await harness.Run(Step(test.TestName, path: $"/api/user/{{{{{missing}}}}}"));

        // Then
        step.Passed.Should().BeTrue(step.Message);
        harness.CallCount.Should().Be(1);
        harness.Logged.Should().ContainSingle().Which.Should().Contain("Skipping: Cleanup").And.Contain(missing);
    }

    [Fact]
    public async Task Run_StepDependsOnATestThatFailed_IsSkippedNamingIt()
    {
        // Given
        using var harness = Answering(HttpStatusCode.InternalServerError);
        var test = await harness.Run(Test);

        // When
        var step = await harness.Run(Step(test.TestName, depends: $$""", "depends": ["{{test.TestName}}"]"""));

        // Then — the step's own definition names a test of the run by its generated name
        step.Passed.Should().BeTrue(step.Message);
        harness.CallCount.Should().Be(1);
        harness.Logged.Should().ContainSingle().Which.Should().Contain($"prerequisite '{test.TestName}' failed");
    }

    [Fact]
    public async Task Run_StepWhoseResponseDiffers_FailsAsItsOwnRowAndALaterStepStillRuns()
    {
        // Given — a DELETE that returns 500 instead of 204
        using var harness = Answering(HttpStatusCode.InternalServerError);
        var test = await harness.Run(Test);

        // When
        var failing = await harness.Run(Step(test.TestName));
        var later   = await harness.Run(Step(test.TestName, status: 500, body: """, "body": {}"""));

        // Then
        failing.Exception.Should().BeOfType<ConfITAssertionException>();
        later.Passed.Should().BeTrue(later.Message);
    }

    [Fact]
    public async Task Run_StepUsesTheVarsOfATestThatFailed_RunsWithTheStoredValue()
    {
        // Given — the test declares a generated email, then fails on a wrong status
        using var harness = Answering(HttpStatusCode.InternalServerError);
        var test = await harness.Run("""
            { "Create": { "vars": { "email": "{{$randomEmail}}" }, "api": {
                "request": { "method": "POST", "path": "/api/user", "body": { "email": "{{email}}" } },
                "response": { "statusCode": 201, "body": {} } } } }
            """);
        test.Passed.Should().BeFalse();

        // When
        var step = await harness.Run(Step(test.TestName, path: $"/api/user/{{{{{test.TestName}.email}}}}", status: 500, body: """, "body": {}"""));

        // Then
        step.Passed.Should().BeTrue(step.Message);
        harness.Requests.Last().Uri.ToString().Should().Contain("@example.com");
    }
}
