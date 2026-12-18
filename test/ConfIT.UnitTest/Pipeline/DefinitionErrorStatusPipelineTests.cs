namespace ConfIT.UnitTest.Pipeline;

/// <summary>
///     A test that fails before its request is built (no <c>api</c> block, a prerequisite that never ran) still
///     counts as a failed test: its status is recorded, so a test that depends on it is skipped with the right reason
///     instead of reporting that the prerequisite "has not run".
/// </summary>
public class DefinitionErrorStatusPipelineTests
{
    private static PipelineHarness Answering() => new(new StubResponse(HttpStatusCode.OK, "{}"));

    private static string Dependent(string prerequisite) => $$"""
        { "Next": { "depends": ["{{prerequisite}}"], "api": {
            "request": { "method": "GET", "path": "/api/other" },
            "response": { "statusCode": 200, "body": {} } } } }
        """;

    [Fact]
    public async Task Run_TestWithoutAnApiBlock_RecordsItAsFailed()
    {
        // Given
        using var harness = Answering();

        // When
        var broken = await harness.Run("""{ "Broken": { "tags": ["x"] } }""");

        // Then
        broken.Passed.Should().BeFalse();
        TestDependencyStore.Instance.CheckPrerequisites(new List<string> { broken.TestName })
            .Should().Be((broken.TestName, TestRunStatus.Failed));
    }

    [Fact]
    public async Task Run_DependentOfATestWithoutAnApiBlock_IsSkippedBecauseThePrerequisiteFailed()
    {
        // Given
        using var harness = Answering();
        var broken        = await harness.Run("""{ "Broken": { "tags": ["x"] } }""");

        // When
        var dependent = await harness.Run(Dependent(broken.TestName));

        // Then
        dependent.Passed.Should().BeTrue(dependent.Message);
        harness.CallCount.Should().Be(0);
        harness.Logged.Last().Should().Contain($"prerequisite '{broken.TestName}' failed");
    }

    [Fact]
    public async Task Run_PrerequisiteThatNeverRan_RecordsTheDependentAsFailed()
    {
        // Given
        using var harness = Answering();

        // When
        var dependent = await harness.Run(Dependent($"NeverRan{Guid.NewGuid():N}"));

        // Then
        dependent.Message.Should().Contain("has not run in this process");
        TestDependencyStore.Instance.CheckPrerequisites(new List<string> { dependent.TestName })
            .Should().Be((dependent.TestName, TestRunStatus.Failed));
    }

    [Fact]
    public async Task Run_DependentOfAPrerequisiteThatNeverRan_IsSkippedBecauseItsPrerequisiteFailed()
    {
        // Given — the middle test cannot run, so the last one must not blame "has not run" a second time
        using var harness = Answering();
        var middle        = await harness.Run(Dependent($"NeverRan{Guid.NewGuid():N}"));

        // When
        var last = await harness.Run(Dependent(middle.TestName));

        // Then
        last.Passed.Should().BeTrue(last.Message);
        harness.Logged.Last().Should().Contain($"prerequisite '{middle.TestName}' failed");
    }
}
