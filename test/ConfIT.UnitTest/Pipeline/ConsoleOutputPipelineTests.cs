namespace ConfIT.UnitTest.Pipeline;

/// <summary>What a run prints through the real pipeline: one buffer per instance, written when a test runs.</summary>
public class ConsoleOutputPipelineTests
{
    private static string Definition(string tag) => $$"""
        Tagged:
          tags: [{{tag}}]
          api:
            request: { method: GET, path: /api/thing }
            response: { statusCode: 200, body: {} }
        """;

    [Fact]
    public async Task Run_TestLeftOutByTheFilter_WritesNothingByItself()
    {
        // Given
        using var harness = new PipelineHarness(new StubResponse(HttpStatusCode.OK, "{}"), filter: TestFilter.CreateForTags("wanted"));

        // When
        var outcome = await harness.Run(Definition("other"));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        harness.CallCount.Should().Be(0);
        harness.Output.ToString().Should().BeEmpty();
        harness.Logged.Should().ContainSingle().Which.Should().Contain("Skipping");
    }

    [Fact]
    public async Task Run_TestLeftOutByTheFilterThenATestThatRuns_PrintsTheSkipLineAheadOfTheSecondBlock()
    {
        // Given
        using var harness = new PipelineHarness(new StubResponse(HttpStatusCode.OK, "{}"), filter: TestFilter.CreateForTags("wanted"));
        var leftOut       = await harness.Run(Definition("other"));

        // When
        var ran = await harness.Run(Definition("wanted"));

        // Then
        ran.Passed.Should().BeTrue(ran.Message);
        var printed = harness.Output.ToString();
        printed.Should().StartWith(TestColor.Subtle($"  ⏭  Skipping: {leftOut.TestName}"));
        printed.IndexOf(ran.TestName, StringComparison.Ordinal).Should().BeGreaterThan(printed.IndexOf("Skipping", StringComparison.Ordinal));
    }
}
