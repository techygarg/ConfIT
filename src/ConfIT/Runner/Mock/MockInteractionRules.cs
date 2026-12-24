using System.IO;
using ConfIT.Model;

namespace ConfIT.Runner.Mock;

/// <summary>
///     Whether one <c>mock.interactions</c> entry is well formed: its request names a supported method and a path, its
///     response (or <c>responses</c>) is consistent, and its <c>verify</c> has something to count. A mistake the
///     definition alone can make is reported before the first request, naming the interaction.
/// </summary>
internal static class MockInteractionRules
{
    /// <summary>How an interaction is named in a message: its place in the list and the request it stubs.</summary>
    internal static string Label(int index, MockInteraction interaction) =>
        $"mock.interactions[{index}] ({MockStub.Describe(interaction.Request)})";

    /// <summary>Whether the interaction has a response, or a list of them, to answer a call with.</summary>
    internal static bool HasAnswer(MockInteraction interaction) => interaction.ResponseEntries.Count > 0;

    /// <summary>
    ///     Checks one interaction that has a request. An unsupported method is reported only when the interaction has an
    ///     answer: one without a response is left out of the stubs whatever its method (a decision recorded as MOCK-001).
    /// </summary>
    /// <exception cref="InvalidDataException">the request, the response or <c>verify</c> is inconsistent</exception>
    /// <exception cref="NotSupportedException">the request's method is not supported</exception>
    internal static void Validate(int index, MockInteraction interaction)
    {
        if (string.IsNullOrWhiteSpace(interaction.Request.Method))
            throw new InvalidDataException($"mock.interactions[{index}]: request.method is missing; use {RequestMethod.Supported}");
        if (string.IsNullOrWhiteSpace(interaction.Request.Path))
            throw new InvalidDataException($"mock.interactions[{index}]: request.path is missing; a stub matches a path");

        var label = Label(index, interaction);
        ValidateResponses(interaction, label);
        if (!HasAnswer(interaction)) return;

        try
        {
            RequestMethod.Parse(interaction.Request.Method);
        }
        catch (NotSupportedException exception)
        {
            throw new NotSupportedException($"{label}: {exception.Message} Use {RequestMethod.Supported}.", exception);
        }
    }

    private static void ValidateResponses(MockInteraction interaction, string label)
    {
        if (interaction.Response is not null && interaction.Responses is not null)
            throw new InvalidDataException($"{label}: has both 'response' and 'responses'; use one of them");
        if (interaction.Responses is { Count: 0 })
            throw new InvalidDataException($"{label}: 'responses' is empty; list at least one response");
        if (interaction.Responses?.Any(entry => entry is null) == true)
            throw new InvalidDataException($"{label}: an entry of 'responses' is empty");
        ValidateResponseFields(interaction, label);
        if (interaction.Verify is null) return;

        if (!HasAnswer(interaction))
            throw new InvalidDataException($"{label}: 'verify' needs a 'response' or 'responses' to count calls to");

        CallChecker.Validate(interaction.Verify, label);
    }

    private static void ValidateResponseFields(MockInteraction interaction, string label)
    {
        for (var index = 0; index < interaction.ResponseEntries.Count; index++)
            MockResponseRules.Validate(interaction.ResponseEntries[index],
                interaction.Responses is null ? label : $"{label} responses[{index}]");
    }
}
