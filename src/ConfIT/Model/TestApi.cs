namespace ConfIT.Model;

public class TestApi : ApiInteraction
{
    /// <summary>Re-send and re-verify until verification passes; absent means one send.</summary>
    public RetryPolicy? Retry { get; set; }

    /// <summary>Pause once before the first attempt (after <c>ITestProcessor.Before</c>).</summary>
    public int? DelayBeforeMs { get; set; }

    /// <summary>Pause once after the test finished, passed or failed, before the next test starts.</summary>
    public int? DelayAfterMs { get; set; }
}
