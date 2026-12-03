namespace ConfIT.Model;

/// <summary>
///     <c>api.retry</c>: send the request again, and verify it again, until the test's own verification passes or
///     <see cref="Attempts" /> sends have been made. Values are nullable so a missing or invalid one can be named.
/// </summary>
public class RetryPolicy
{
    /// <summary>Total number of sends, the first one included: <c>1</c> means no retry.</summary>
    public int? Attempts { get; set; }

    /// <summary>Wait between one attempt's failure and the next send; <c>0</c> or absent means no wait.</summary>
    public int? IntervalMs { get; set; }
}
