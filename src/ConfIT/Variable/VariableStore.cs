using System.Collections.Concurrent;
using ConfIT.Variable.Exception;

namespace ConfIT.Variable;

public sealed class VariableStore
{
    public static readonly VariableStore Instance = new();

    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, JToken>> _store = new();

    // A test's own `vars`. Kept apart from extracted values so they are reachable only as {{Test.var}}:
    // a short name never resolves to, or becomes ambiguous with, another test's var.
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, JToken>> _vars = new();

    public void Set(string testName, string varName, JToken value)
    {
        var bucket = _store.GetOrAdd(testName, _ => new ConcurrentDictionary<string, JToken>());
        if (!bucket.TryAdd(varName, value))
            throw new VariableCollisionException(testName, varName);
    }

    internal void SetLocal(string testName, string varName, JToken value)
    {
        var bucket = _vars.GetOrAdd(testName, _ => new ConcurrentDictionary<string, JToken>());
        if (!bucket.TryAdd(varName, value))
            throw new VariableCollisionException(testName, varName);
    }

    public JToken Resolve(string varName)
    {
        var matches = _store
            .Where(outer => outer.Value.ContainsKey(varName))
            .Select(outer => (testName: outer.Key, value: outer.Value[varName]))
            .ToList();

        return matches.Count switch
        {
            0 => throw UndefinedVariableException.ForShortName(
                     varName, _store.Values.SelectMany(bucket => bucket.Keys).Distinct().ToList()),
            1 => matches[0].value,
            _ => throw new AmbiguousVariableException(varName, matches.Select(m => m.testName))
        };
    }

    public JToken Resolve(string testName, string varName)
    {
        if (_store.TryGetValue(testName, out var bucket) && bucket.TryGetValue(varName, out var value))
            return value;
        if (_vars.TryGetValue(testName, out var vars) && vars.TryGetValue(varName, out var local))
            return local;
        throw UndefinedVariableException.ForFullPrefix(testName, varName);
    }
}