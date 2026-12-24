using System.Globalization;
using System.Text.RegularExpressions;
using ConfIT.Variable.Exception;

namespace ConfIT.Variable;

/// <summary>
///     The <c>{{$name}}</c> value generators. Every occurrence is evaluated afresh, so two <c>{{$uuid}}</c> in one
///     request differ; only <c>{{$runId}}</c> is stable for the process, and <c>CONFIT_RUN_ID</c> overrides it.
///     A generator that is a whole value keeps its JSON type: <c>$randomInt</c> and <c>$timestamp</c> are numbers,
///     every other generator is a string.
/// </summary>
internal static class ValueGenerators
{
    private const string RunIdVariable  = "CONFIT_RUN_ID";
    private const string RandomAlphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
    private const string IsoUtcFormat   = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

    private static readonly Regex ReferencePattern =
        new(@"^\$([A-Za-z][A-Za-z0-9]*)(?:\((.*)\))?$", RegexOptions.Compiled);

    private static readonly Regex OffsetPattern = new(@"^([+-])(\d+)([smhd])$", RegexOptions.Compiled);

    private static readonly string ProcessRunId = Guid.NewGuid().ToString("N")[..12];

    // Keep every entry in the indexer form, name in brackets and then an equals sign: tools/check-testcases.py finds the
    // generator names by it. Do not write a quoted name in that form anywhere else in this file, or it reads as a generator.
    private static readonly Dictionary<string, Func<string?, JToken>> Generators = new()
    {
        ["uuid"]         = args => NoArguments(args, () => Guid.NewGuid().ToString()),
        ["now"]          = args => Now(args),
        ["timestamp"]    = args => NoArguments(args, () => DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
        ["randomInt"]    = args => RandomInt(args),
        ["randomString"] = args => RandomString(args),
        ["randomEmail"]  = args => NoArguments(args, () => $"{Guid.NewGuid():N}@example.com"),
        ["runId"]        = args => NoArguments(args, RunId)
    };

    #region Resolution

    /// <summary>A reference starting with <c>$</c> is a generator; this is checked before any variable lookup.</summary>
    public static bool IsGenerator(string reference) => reference.StartsWith('$');

    public static JToken Generate(string reference)
    {
        var match = ReferencePattern.Match(reference.Trim());
        if (!match.Success || !Generators.TryGetValue(match.Groups[1].Value, out var generator))
            throw InvalidGeneratorException.Unknown(reference, Generators.Keys);

        try
        {
            return generator(match.Groups[2].Success ? match.Groups[2].Value : null);
        }
        catch (ArgumentException exception)
        {
            throw InvalidGeneratorException.BadArguments(reference, exception.Message);
        }
        catch (OverflowException)
        {
            throw InvalidGeneratorException.BadArguments(reference, "the value is out of range");
        }
    }

    #endregion

    #region Generators

    private static JToken NoArguments(string? args, Func<object> produce)
    {
        if (!string.IsNullOrWhiteSpace(args))
            throw new ArgumentException($"it takes no arguments, got '{args}'");

        return new JValue(produce());
    }

    private static string RunId()
    {
        var configured = Environment.GetEnvironmentVariable(RunIdVariable);
        return string.IsNullOrWhiteSpace(configured) ? ProcessRunId : configured;
    }

    private static JToken Now(string? args)
    {
        var now = DateTimeOffset.UtcNow + ParseOffset(args);
        return new JValue(now.ToString(IsoUtcFormat, CultureInfo.InvariantCulture));
    }

    private static TimeSpan ParseOffset(string? args)
    {
        if (string.IsNullOrWhiteSpace(args)) return TimeSpan.Zero;

        var match = OffsetPattern.Match(args.Trim());
        if (!match.Success || !int.TryParse(match.Groups[2].Value, out var amount))
            throw new ArgumentException(
                $"the offset '{args}' must be a sign, an integer and a unit of s, m, h or d, for example +1d");

        var span = match.Groups[3].Value switch
        {
            "s" => TimeSpan.FromSeconds(amount),
            "m" => TimeSpan.FromMinutes(amount),
            "h" => TimeSpan.FromHours(amount),
            _   => TimeSpan.FromDays(amount)
        };
        return match.Groups[1].Value == "-" ? -span : span;
    }

    private static JToken RandomInt(string? args)
    {
        var parts = (args ?? string.Empty).Split(',');
        if (parts.Length != 2 || !TryParseInt(parts[0], out var min) || !TryParseInt(parts[1], out var max))
            throw new ArgumentException("the arguments must be integers (min,max), for example $randomInt(1,100)");

        if (min > max)
            throw new ArgumentException($"the minimum ({min}) exceeds the maximum ({max})");

        return new JValue(Random.Shared.NextInt64(min, (long)max + 1));
    }

    private static JToken RandomString(string? args)
    {
        if (args is null)
            throw new ArgumentException("the length is required, for example $randomString(8)");

        if (!TryParseInt(args, out var length) || length < 1)
            throw new ArgumentException($"the length must be a positive integer, got '{args}'");

        return new JValue(string.Create(length, RandomAlphabet, static (span, alphabet) =>
        {
            for (var i = 0; i < span.Length; i++)
                span[i] = alphabet[Random.Shared.Next(alphabet.Length)];
        }));
    }

    private static bool TryParseInt(string text, out int value) =>
        int.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);

    #endregion
}
