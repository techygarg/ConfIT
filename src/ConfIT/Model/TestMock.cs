namespace ConfIT.Model;

public class TestMock
{
    public List<MockInteraction> Interactions { get; set; } = new();

    /// <summary>
    ///     When true, any outbound request that matches no stub fails the test, naming the closest stub. Only a test
    ///     that has a <c>mock:</c> block is affected; without one an unmatched call is still a silent 404.
    /// </summary>
    public bool Strict { get; set; }
}

public class MockInteraction : ApiInteraction
{
    /// <summary>
    ///     Instead of <see cref="ApiInteraction.Response" />: served in call order, the last entry repeating once the
    ///     list is used up. An interaction has one or the other, never both.
    /// </summary>
    public List<HttpTestResponse>? Responses { get; set; }

    public CallVerification? Verify { get; set; }

    /// <summary>Every response the stub can give, in the order it gives them.</summary>
    internal IReadOnlyList<HttpTestResponse> ResponseEntries =>
        Responses ?? (Response is null ? new List<HttpTestResponse>() : new List<HttpTestResponse> { Response });
}
