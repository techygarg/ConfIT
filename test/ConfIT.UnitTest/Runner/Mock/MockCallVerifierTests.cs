using ConfIT.Runner.Mock;
using WireMock.Logging;

namespace ConfIT.UnitTest.Runner.Mock;

/// <summary>Judging calls against a log that is read again and again, with a log that changes between reads.</summary>
public class MockCallVerifierTests
{
    private static readonly TimeSpan Generous = TimeSpan.FromSeconds(10);

    private static ILogEntry Call(Guid mapping) => Moq.Mock.Of<ILogEntry>(entry => entry.MappingGuid == mapping);

    private static MockStub StubWith(Guid id, CallVerification verify) => new(id, "GET /api/demo", verify);

    [Fact]
    public async Task VerifyAsync_NoStubCountsCalls_PassesWithoutReadingTheLogMoreThanOnce()
    {
        // Given
        var reads    = 0;
        var verifier = new MockCallVerifier(() => { reads++; return []; }, [new MockStub(Guid.NewGuid(), "GET /x", null)], false);

        // When
        var failures = await verifier.VerifyAsync(Generous);

        // Then
        failures.Should().BeEmpty();
        reads.Should().Be(1);
    }

    [Fact]
    public async Task VerifyAsync_CallLoggedAfterTheFirstRead_PassesAMinimum()
    {
        // Given
        var id       = Guid.NewGuid();
        var reads    = 0;
        var verifier = new MockCallVerifier(
            () => ++reads < 3 ? [] : [Call(id)], [StubWith(id, new CallVerification { Min = 1 })], false);

        // When
        var failures = await verifier.VerifyAsync(Generous);

        // Then
        failures.Should().BeEmpty();
        reads.Should().BeGreaterOrEqualTo(3);
    }

    [Fact]
    public async Task VerifyAsync_CallNeverLogged_FailsOnceTheSettleTimeIsUp()
    {
        // Given
        var id       = Guid.NewGuid();
        var verifier = new MockCallVerifier(() => [], [StubWith(id, new CallVerification { Min = 1 })], false);

        // When
        var failures = await verifier.VerifyAsync(TimeSpan.FromMilliseconds(100));

        // Then
        failures.Should().Equal("Mock call count for GET /api/demo: expected at least 1 call, got 0");
    }

    [Fact]
    public async Task VerifyAsync_LateCallBreaksAnExactCountThatFirstPassed_Fails()
    {
        // Given
        var id       = Guid.NewGuid();
        var reads    = 0;
        var verifier = new MockCallVerifier(
            () => ++reads < 3 ? [Call(id)] : [Call(id), Call(id)], [StubWith(id, new CallVerification { Count = 1 })], false);

        // When
        var failures = await verifier.VerifyAsync(Generous);

        // Then
        failures.Should().Equal("Mock call count for GET /api/demo: expected 1 call, got 2");
    }

    [Fact]
    public async Task VerifyAsync_ExactCountMetAndTheLogStaysQuiet_Passes()
    {
        // Given
        var id       = Guid.NewGuid();
        var verifier = new MockCallVerifier(() => [Call(id)], [StubWith(id, new CallVerification { Count = 1 })], false);

        // When
        var failures = await verifier.VerifyAsync(Generous);

        // Then
        failures.Should().BeEmpty();
    }

    [Fact]
    public async Task VerifyAsync_CallsOfAnotherStub_AreNotCounted()
    {
        // Given
        var id       = Guid.NewGuid();
        var verifier = new MockCallVerifier(() => [Call(Guid.NewGuid())], [StubWith(id, new CallVerification { Count = 0 })], false);

        // When
        var failures = await verifier.VerifyAsync(Generous);

        // Then
        failures.Should().BeEmpty();
    }
}
