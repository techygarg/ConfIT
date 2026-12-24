using System.IO;

namespace ConfIT.UnitTest.Matching;

public class MatchSettingsTests
{
    [Fact]
    public void From_NoMatcherOrNoSettings_IsTheStrictOrderedDefault()
    {
        // Then
        MatchSettings.From(null).IsDefault.Should().BeTrue();
        MatchSettings.From(new Matcher()).IsDefault.Should().BeTrue();
    }

    [Theory]
    [InlineData("subset", null, true, false)]
    [InlineData("SUBSET", null, true, false)]
    [InlineData("strict", "ordered", false, false)]
    [InlineData(null, "any", false, true)]
    [InlineData("subset", "any", true, true)]
    public void From_AllowedValues_AreReadIgnoringCase(string? mode, string? order, bool subset, bool anyOrder)
    {
        // When
        var settings = MatchSettings.From(new Matcher { Mode = mode, ArrayOrder = order });

        // Then
        settings.Should().Be(new MatchSettings(subset, anyOrder));
    }

    [Fact]
    public void From_UnknownMode_NamesTheKeyAndListsTheAllowedValues()
    {
        // When
        var act = () => MatchSettings.From(new Matcher { Mode = "loose" });

        // Then
        act.Should().Throw<InvalidDataException>()
            .WithMessage("'matcher.mode' must be one of [strict, subset]. Got: 'loose'");
    }

    [Fact]
    public void From_UnknownArrayOrder_NamesTheKeyAndListsTheAllowedValues()
    {
        // When
        var act = () => MatchSettings.From(new Matcher { ArrayOrder = "random" });

        // Then
        act.Should().Throw<InvalidDataException>()
            .WithMessage("'matcher.arrayOrder' must be one of [ordered, any]. Got: 'random'");
    }

    [Fact]
    public void Validate_UnknownValueInAFile_NamesTheKeyTheAllowedValuesAndTheFile()
    {
        // When
        var act = () => MatchSettings.Validate("loose", null, "component.matcher", "/x/suite.config.yaml");

        // Then
        act.Should().Throw<InvalidDataException>().WithMessage(
            "'component.matcher.mode' must be one of [strict, subset] in /x/suite.config.yaml. Got: 'loose'");
    }
}
