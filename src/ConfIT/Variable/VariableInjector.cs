using System.Text.RegularExpressions;
using ConfIT.Model;
using ConfIT.Reader;
using ConfIT.Variable.Exception;
using Newtonsoft.Json;

namespace ConfIT.Variable;

public static class VariableInjector
{
    private static readonly Regex CombinedPattern =
        new(@"\{\{([^}]+)\}\}|\$\{([^}]+)\}", RegexOptions.Compiled);

    private static readonly Regex ExactRuntimePattern =
        new(@"^\{\{([^}]+)\}\}$", RegexOptions.Compiled);

    public static TestCase Inject(TestCase testCase, VariableStore store) => Inject(testCase, store, null);

    /// <summary>
    ///     Resolves <c>{{variable}}</c>, <c>{{$generator}}</c> and <c>${ENV}</c> references in a copy of the test case.
    ///     The test's <c>vars</c> are evaluated first, once and in order; with a <paramref name="testName" /> they
    ///     are also recorded in <paramref name="store" />, so other tests reach them as <c>{{Test.var}}</c>.
    /// </summary>
    internal static TestCase Inject(TestCase testCase, VariableStore store, string? testName)
    {
        var json  = JsonConvert.SerializeObject(testCase);
        var clone = JsonText.Deserialize<TestCase>(json);
        var scope = new Scope(store, testName);

        DeclareVars(clone, scope, testName);
        InjectIntoApi(clone.Api, scope);

        if (clone.Mock?.Interactions != null)
            foreach (var interaction in clone.Mock.Interactions)
                InjectIntoInteraction(interaction, scope);

        return clone;
    }

    #region Test vars

    private static void DeclareVars(TestCase testCase, Scope scope, string? testName)
    {
        if (testCase.Vars is not { Count: > 0 } vars) return;

        foreach (var prop in vars.Properties().ToList())
        {
            if (testCase.Api.Response.Extract?.ContainsKey(prop.Name) == true)
                throw new VariableCollisionException(testName ?? "(unnamed test)", prop.Name);

            InjectIntoProperty(prop, scope);
            scope.Declare(prop.Name, prop.Value);
        }
    }

    #endregion

    #region Injection targets

    private static void InjectIntoApi(TestApi api, Scope scope)
    {
        api.Request.Path = InjectIntoString(api.Request.Path, scope);
        api.Request.Params = InjectIntoDictionary(api.Request.Params, scope);
        api.Request.Headers = InjectIntoDictionary(api.Request.Headers, scope);
        api.Request.Body = InjectIntoJToken(api.Request.Body, scope);
        api.Response.Body = InjectIntoJToken(api.Response.Body, scope);
        api.Response.Headers = InjectIntoDictionary(api.Response.Headers, scope);
        api.Response.BodyText = InjectIntoString(api.Response.BodyText, scope);
        InjectIntoMatcher(api.Response.Matcher, scope);
    }

    // Matcher values are text a {{variable}} can sit in: a semantic parameter (`contains({{name}})`), a regex, an
    // assertion operand. Keys are field paths and header names, which stay as written.
    private static void InjectIntoMatcher(Matcher? matcher, Scope scope)
    {
        if (matcher is null) return;

        matcher.Semantic = InjectIntoDictionary(matcher.Semantic, scope);
        matcher.Pattern  = InjectIntoDictionary(matcher.Pattern, scope);
        if (matcher.Headers is { } headers)
        {
            headers.Semantic = InjectIntoDictionary(headers.Semantic, scope);
            headers.Pattern  = InjectIntoDictionary(headers.Pattern, scope);
        }

        InjectIntoAssertions(matcher.Assert, scope);
    }

    // An assertion's operands may be {{variables}}: a whole-value reference keeps its JSON type, so `eq: "{{userId}}"`
    // compares with the number that was extracted.
    private static void InjectIntoAssertions(List<AssertRule>? rules, Scope scope)
    {
        foreach (var rule in rules ?? new List<AssertRule>())
        {
            rule.Path = InjectIntoString(rule.Path, scope) ?? rule.Path;

            var operands = new JObject(rule.Operators.Select(operand => new JProperty(operand.Key, operand.Value)));
            InjectIntoJTokenInPlace(operands, scope);
            rule.Operators = operands.Properties().ToDictionary(operand => operand.Name, operand => operand.Value);
        }
    }

    private static void InjectIntoInteraction(MockInteraction interaction, Scope scope)
    {
        interaction.Request.Path = InjectIntoString(interaction.Request.Path, scope);
        interaction.Request.Params = InjectIntoDictionary(interaction.Request.Params, scope);
        interaction.Request.Headers = InjectIntoDictionary(interaction.Request.Headers, scope);
        interaction.Request.Body = InjectIntoJToken(interaction.Request.Body, scope);

        foreach (var response in interaction.ResponseEntries)
        {
            response.Body = InjectIntoJToken(response.Body, scope);
            response.Headers = InjectIntoDictionary(response.Headers, scope);
            response.BodyText = InjectIntoString(response.BodyText, scope);
            response.ContentType = InjectIntoString(response.ContentType, scope);
        }

        if (interaction.Verify is { } verify)
        {
            verify.Body = InjectIntoJToken(verify.Body, scope);
            verify.Headers = InjectIntoDictionary(verify.Headers, scope);
        }
    }

    private static string? InjectIntoString(string? value, Scope scope)
    {
        if (value == null || !HasReference(value))
            return value;

        return CombinedPattern.Replace(value, match => ResolveToString(match, scope));
    }

    private static Dictionary<string, string>? InjectIntoDictionary(
        Dictionary<string, string>? dict, Scope scope)
    {
        if (dict == null) return null;
        return dict.ToDictionary(kvp => kvp.Key, kvp => InjectIntoString(kvp.Value, scope) ?? kvp.Value);
    }

    private static JToken? InjectIntoJToken(JToken? token, Scope scope)
    {
        if (token == null) return null;
        InjectIntoJTokenInPlace(token, scope);
        return token;
    }

    private static void InjectIntoJTokenInPlace(JToken token, Scope scope)
    {
        switch (token)
        {
            case JObject obj:
                foreach (var prop in obj.Properties().ToList())
                    InjectIntoProperty(prop, scope);
                break;
            case JArray arr:
                for (var i = 0; i < arr.Count; i++)
                    if (Substitute(arr[i], scope) is { } replacement)
                        arr[i] = replacement;
                    else
                        InjectIntoJTokenInPlace(arr[i], scope);
                break;
        }
    }

    private static void InjectIntoProperty(JProperty prop, Scope scope)
    {
        if (Substitute(prop.Value, scope) is { } replacement)
            prop.Value = replacement;
        else
            InjectIntoJTokenInPlace(prop.Value, scope);
    }

    // The new value of a string that holds a reference, or null for anything else. A string that is exactly one
    // reference takes the resolved value with its type; any other is text with each reference written into it.
    private static JToken? Substitute(JToken token, Scope scope)
    {
        if (token is not JValue { Type: JTokenType.String } value) return null;

        var text       = value.Value<string>()!;
        var exactMatch = ExactRuntimePattern.Match(text);
        if (exactMatch.Success) return scope.Resolve(exactMatch.Groups[1].Value);

        return HasReference(text) ? new JValue(InjectIntoString(text, scope)) : null;
    }

    private static bool HasReference(string text) => text.Contains("{{") || text.Contains("${");

    private static string ResolveToString(Match match, Scope scope)
    {
        if (match.Groups[1].Success)
            return JsonText.ToInvariantString(scope.Resolve(match.Groups[1].Value));

        var envVar = match.Groups[2].Value;
        return Environment.GetEnvironmentVariable(envVar)
               ?? throw UndefinedVariableException.ForEnvironmentVariable(envVar);
    }

    #endregion

    /// <summary>
    ///     What a <c>{{reference}}</c> can resolve to while one test is injected: a generator, then the test's own
    ///     vars, then the shared store. Own vars are looked up before the store, so they win over a same-named
    ///     variable another test extracted, without the store's own rules changing for anyone else.
    /// </summary>
    private sealed class Scope(VariableStore store, string? testName)
    {
        private readonly Dictionary<string, JToken> _own = new();

        public void Declare(string name, JToken value)
        {
            _own[name] = value.DeepClone();
            if (testName != null)
                store.SetLocal(testName, name, value.DeepClone());
        }

        public JToken Resolve(string reference)
        {
            reference = reference.Trim();       // `{{ name }}` is `{{name}}`, for a generator as for a variable
            if (ValueGenerators.IsGenerator(reference))
                return ValueGenerators.Generate(reference);

            var dot = reference.IndexOf('.');
            if (dot > 0)
            {
                var (owner, name) = (reference[..dot], reference[(dot + 1)..]);
                return owner == testName && _own.TryGetValue(name, out var mine)
                    ? mine.DeepClone()
                    : store.Resolve(owner, name);
            }

            return _own.TryGetValue(reference, out var local) ? local.DeepClone() : store.Resolve(reference);
        }
    }
}
