namespace ConfIT.Model;

/// <summary>
///     <c>verify</c> on a mock interaction: how many times the service must have called that stub. Exactly one way of
///     saying it: <see cref="Count" /> (<c>0</c> means never called) or <see cref="Min" /> and/or <see cref="Max" />.
///     <see cref="Body" /> and <see cref="Headers" /> narrow which calls are counted: only calls that matched the stub
///     and also carry them.
/// </summary>
public class CallVerification
{
    public int? Count { get; set; }
    public int? Min { get; set; }
    public int? Max { get; set; }
    public JToken? Body { get; set; }
    public Dictionary<string, string>? Headers { get; set; }
}
