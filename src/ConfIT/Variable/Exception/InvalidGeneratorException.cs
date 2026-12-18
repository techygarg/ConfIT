namespace ConfIT.Variable.Exception;

public sealed class InvalidGeneratorException : InvalidOperationException
{
    private InvalidGeneratorException(string message) : base(message)
    {
    }

    internal static InvalidGeneratorException Unknown(string reference, IEnumerable<string> supported) =>
        new($"Unknown generator '{reference}'. " +
            $"Supported generators: {string.Join(", ", supported.Select(name => "$" + name))}.");

    internal static InvalidGeneratorException BadArguments(string reference, string reason) =>
        new($"Generator '{reference}': {reason}.");
}
