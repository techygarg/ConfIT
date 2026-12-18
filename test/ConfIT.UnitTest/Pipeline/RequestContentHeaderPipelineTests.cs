using System.Text;

namespace ConfIT.UnitTest.Pipeline;

/// <summary>
///     A header a test sets in <c>api.request.headers</c> that describes the body. <c>Content-Type</c>,
///     <c>Content-Language</c> and <c>Content-Disposition</c> describe what the body is, so a test may set them;
///     <c>Content-Length</c> and <c>Content-Encoding</c> describe the bytes on the wire, which the client computes, so
///     a copied value is ignored (it would cut the body short, or label plain text as compressed). A request without
///     a body carries no content header at all.
/// </summary>
public class RequestContentHeaderPipelineTests
{
    private static PipelineHarness Answering() => new(new StubResponse(HttpStatusCode.OK, "{}"));

    private static string Post(string headers) => $$"""
        Send:
          api:
            request:
              method: POST
              path: /api/thing
              headers: { {{headers}} }
              body: { name: alice }
            response: { statusCode: 200, body: {} }
        """;

    [Theory]
    [InlineData("Content-Language", "de")]
    [InlineData("Content-Disposition", "attachment; filename=user.json")]
    public async Task Run_ContentHeaderThatDescribesTheBody_IsSent(string name, string value)
    {
        // Given
        using var harness = Answering();

        // When
        var outcome = await harness.Run(Post($"{name}: \"{value}\""));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        harness.Requests.Single().Headers[name].Should().Be(value);
    }

    [Fact]
    public async Task Run_ContentLengthSetByTheTest_IsIgnoredAndTheWholeBodyIsSent()
    {
        // Given — 3 is not the length of the body
        using var harness = Answering();

        // When
        var outcome = await harness.Run(Post("Content-Length: 3"));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        var sent = harness.Requests.Single();
        sent.Body.Should().Contain("alice");
        sent.Headers["Content-Length"].Should().Be(Encoding.UTF8.GetByteCount(sent.Body!).ToString());
    }

    [Fact]
    public async Task Run_ContentEncodingSetByTheTest_IsNotSent()
    {
        // Given — the body is plain text, not gzip
        using var harness = Answering();

        // When
        var outcome = await harness.Run(Post("Content-Encoding: gzip"));

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        harness.Requests.Single().Headers.Should().NotContainKey("Content-Encoding");
    }

    [Fact]
    public async Task Run_ContentHeadersOnARequestWithoutABody_AreNotSentAndDoNotFailTheTest()
    {
        // Given — a GET has no content to describe
        using var harness = Answering();

        // When
        var outcome = await harness.Run("""
            Read:
              api:
                request:
                  method: GET
                  path: /api/thing
                  headers: { Content-Type: "application/json", Content-Language: de, X-Marker: kept }
                response: { statusCode: 200, body: {} }
            """);

        // Then
        outcome.Passed.Should().BeTrue(outcome.Message);
        var headers = harness.Requests.Single().Headers;
        headers.Should().NotContainKeys("Content-Type", "Content-Language");
        headers["X-Marker"].Should().Be("kept");
    }
}
