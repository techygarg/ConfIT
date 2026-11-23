namespace ConfIT.UnitTest.Diagnostics;

public class HeaderRedactorTests
{
    [Theory]
    [InlineData("Authorization")]
    [InlineData("authorization")]
    [InlineData("PROXY-AUTHORIZATION")]
    [InlineData("Cookie")]
    [InlineData("Set-Cookie")]
    public void IsSecret_DefaultHeaderInAnyCase_IsTrue(string name) =>
        new HeaderRedactor(null, null).IsSecret(name).Should().BeTrue();

    [Fact]
    public void IsSecret_AuthProvidersHeader_IsTrueWithoutBeingListed() =>
        new HeaderRedactor(null, "X-Api-Key").IsSecret("x-api-key").Should().BeTrue();

    [Fact]
    public void IsSecret_ConfiguredHeader_IsTrueIgnoringCaseAndSurroundingSpaces() =>
        new HeaderRedactor(new[] { "  X-Internal-Secret " }, null).IsSecret("x-internal-secret").Should().BeTrue();

    [Fact]
    public void IsSecret_OrdinaryHeader_IsFalse() =>
        new HeaderRedactor(new[] { "X-Internal-Secret" }, "X-Api-Key").IsSecret("Content-Type").Should().BeFalse();

    [Fact]
    public void Redact_SecretHeader_ReplacesTheWholeValueWithNoPartialReveal() =>
        new HeaderRedactor(null, null).Redact("Authorization", "Bearer t0ps3cret").Should().Be("***");

    [Fact]
    public void Redact_OrdinaryHeader_KeepsTheValue() =>
        new HeaderRedactor(null, null).Redact("Accept", "application/json").Should().Be("application/json");

    [Fact]
    public void Constructor_BlankConfiguredNamesAndNullAuthHeader_AreIgnored()
    {
        // When
        var redactor = new HeaderRedactor(new[] { "", "  " }, null);

        // Then
        redactor.IsSecret("").Should().BeFalse();
        redactor.IsSecret("Accept").Should().BeFalse();
    }
}
