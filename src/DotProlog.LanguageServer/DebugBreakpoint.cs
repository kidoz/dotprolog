using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DotProlog.LanguageServer;

// Conditions only compare the selected clause's printed values. Never run a
// nested query or allow a watch expression to bind a variable in the live VM.
internal sealed partial class DebugBreakpoint
{
    internal int Id { get; }
    internal string? Error { get; }
    private readonly string? _message;
    private readonly Match? _condition;
    private readonly string _hitOperator = "";
    private readonly int _target;
    private long _hits;

    [GeneratedRegex(@"^([A-Z_]\w*)\s*(\\==|==|>=|=<|<=|>|<|=)\s*(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex Comparison();

    [GeneratedRegex(@"^(>=|==|%)?\s*([1-9][0-9]*)$", RegexOptions.CultureInvariant)]
    private static partial Regex HitCount();

    [GeneratedRegex(@"\{([A-Z_]\w*)\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();

    internal DebugBreakpoint(int id, JsonNode? item)
    {
        Id = id;
        _message = item?["logMessage"]?.GetValue<string>();
        if (item?["condition"]?.GetValue<string>().Trim() is { Length: > 0 } condition)
        {
            _condition = Comparison().Match(condition);
            if (!_condition.Success)
                Error = "Compare a clause variable with a term or number, e.g. X == hello or N >= 3.";
        }
        if (item?["hitCondition"]?.GetValue<string>().Trim() is { Length: > 0 } hit)
        {
            var match = HitCount().Match(hit);
            if (!match.Success || !int.TryParse(match.Groups[2].Value, CultureInfo.InvariantCulture, out _target))
                Error = "Use a positive hit count, >= N or % N.";
            _hitOperator = match.Groups[1].Value;
        }
    }

    internal bool Stops(Func<string, string?> lookup, Action<string> log)
    {
        if (Error is not null)
            return false;
        _hits++;
        if (
            _target != 0
            && !(
                _hitOperator switch
                {
                    ">=" => _hits >= _target,
                    "%" => _hits % _target == 0,
                    _ => _hits == _target,
                }
            )
        )
            return false;
        if (_condition is { } match)
        {
            var left = lookup(match.Groups[1].Value);
            if (left is null)
                return false;
            var literal = match.Groups[3].Value;
            var right = char.IsUpper(literal[0]) || literal[0] == '_' ? lookup(literal) : literal;
            if (right is null)
                return false;
            var op = match.Groups[2].Value;
            if (op is "=" or "==" or "\\==")
            {
                if (left.EndsWith('…') || right.EndsWith('…') || (left == right) == (op == "\\=="))
                    return false;
            }
            else if (
                !decimal.TryParse(left, NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
                || !decimal.TryParse(right, NumberStyles.Float, CultureInfo.InvariantCulture, out var b)
                || !(
                    op switch
                    {
                        ">" => a > b,
                        "<" => a < b,
                        ">=" => a >= b,
                        _ => a <= b,
                    }
                )
            )
                return false;
        }
        if (_message is null)
            return true;
        log(Placeholder().Replace(_message, m => lookup(m.Groups[1].Value) ?? m.Value));
        return false;
    }
}
