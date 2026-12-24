using System.IO;
using ConfIT.Model;
using ConfIT.Runner;

namespace ConfIT.UnitTest.Runner;

public class ExecutionPlanTests
{
    private static readonly TimeSpan DefaultClientTimeout = TimeSpan.FromSeconds(100);

    private static TestApi Api(RetryPolicy? retry = null, int? before = null, int? after = null, int? timeout = null,
        string method = "GET") => new()
    {
        Request       = new HttpTestRequest { Method = method, Path = "/x", TimeoutMs = timeout },
        Retry         = retry,
        DelayBeforeMs = before,
        DelayAfterMs  = after
    };

    #region Defaults and values

    [Fact]
    public void From_NoSettings_IsOneAttemptWithNoWaitsAndNoTimeout()
    {
        // When
        var plan = ExecutionPlan.From(Api(), DefaultClientTimeout);

        // Then
        plan.Should().Be(new ExecutionPlan(1, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, null));
    }

    [Fact]
    public void From_AllSettings_ReadsEachOfThem()
    {
        // When
        var plan = ExecutionPlan.From(
            Api(new RetryPolicy { Attempts = 4, IntervalMs = 150 }, before: 20, after: 30, timeout: 400), DefaultClientTimeout);

        // Then
        plan.Should().Be(new ExecutionPlan(4, TimeSpan.FromMilliseconds(150), TimeSpan.FromMilliseconds(20),
            TimeSpan.FromMilliseconds(30), TimeSpan.FromMilliseconds(400)));
    }

    [Fact]
    public void From_RetryWithoutAnInterval_WaitsNothingBetweenAttempts() =>
        ExecutionPlan.From(Api(new RetryPolicy { Attempts = 3 }), DefaultClientTimeout).Interval.Should().Be(TimeSpan.Zero);

    #endregion

    #region Rejected values

    [Fact]
    public void From_RetryWithoutAttempts_NamesTheKey()
    {
        var act = () => ExecutionPlan.From(Api(new RetryPolicy { IntervalMs = 10 }), DefaultClientTimeout);
        act.Should().Throw<InvalidDataException>().WithMessage("api.retry.attempts is required when api.retry is set");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void From_AttemptsBelowOne_NamesTheKeyTheMinimumAndTheValue(int attempts)
    {
        var act = () => ExecutionPlan.From(Api(new RetryPolicy { Attempts = attempts }), DefaultClientTimeout);
        act.Should().Throw<InvalidDataException>().WithMessage($"api.retry.attempts must be at least 1, got {attempts}");
    }

    [Fact]
    public void From_NegativeInterval_NamesTheKey()
    {
        var act = () => ExecutionPlan.From(Api(new RetryPolicy { Attempts = 2, IntervalMs = -5 }), DefaultClientTimeout);
        act.Should().Throw<InvalidDataException>().WithMessage("api.retry.intervalMs must be 0 or more, got -5");
    }

    [Fact]
    public void From_NegativeDelayBefore_NamesTheKey()
    {
        var act = () => ExecutionPlan.From(Api(before: -1), DefaultClientTimeout);
        act.Should().Throw<InvalidDataException>().WithMessage("api.delayBeforeMs must be 0 or more, got -1");
    }

    [Fact]
    public void From_NegativeDelayAfter_NamesTheKey()
    {
        var act = () => ExecutionPlan.From(Api(after: -1), DefaultClientTimeout);
        act.Should().Throw<InvalidDataException>().WithMessage("api.delayAfterMs must be 0 or more, got -1");
    }

    [Fact]
    public void From_TimeoutOfZero_NamesTheKeyAndTheMinimum()
    {
        var act = () => ExecutionPlan.From(Api(timeout: 0), DefaultClientTimeout);
        act.Should().Throw<InvalidDataException>().WithMessage("api.request.timeoutMs must be at least 1, got 0");
    }

    [Fact]
    public void From_TimeoutLargerThanTheClientsOwn_NamesBothValues()
    {
        var act = () => ExecutionPlan.From(Api(timeout: 150_000), DefaultClientTimeout);
        act.Should().Throw<InvalidDataException>()
            .WithMessage("api.request.timeoutMs 150000 is larger than the HttpClient's own timeout of 100000 ms*");
    }

    [Fact]
    public void From_TimeoutEqualToTheClientsOwn_IsAccepted() =>
        ExecutionPlan.From(Api(timeout: 100_000), DefaultClientTimeout).Timeout.Should().Be(DefaultClientTimeout);

    [Fact]
    public void From_ClientWithoutATimeout_AcceptsAnyLimit() =>
        ExecutionPlan.From(Api(timeout: 3_600_000), Timeout.InfiniteTimeSpan).Timeout.Should().Be(TimeSpan.FromHours(1));

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void From_NoMethod_ThrowsNamingTheKey(string? method)
    {
        var act = () => ExecutionPlan.From(Api(method: method!), DefaultClientTimeout);
        act.Should().Throw<InvalidDataException>().WithMessage("api.request.method is missing*");
    }

    [Fact]
    public void From_UnsupportedMethod_ThrowsBeforeAnyRequestCouldBeSent()
    {
        var act = () => ExecutionPlan.From(Api(method: "TRACE"), DefaultClientTimeout);
        act.Should().Throw<NotSupportedException>().WithMessage("HTTP method 'TRACE' is not supported.");
    }

    #endregion
}
