using System.Globalization;

namespace DotProlog.Packages;

internal static class PackageVersions
{
    public static Version Parse(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidDataException("A version cannot be empty.");
        var parts = value.Split('.');
        if (
            parts.Length != 3
            || parts.Any(p =>
                p.Length == 0
                || (p.Length > 1 && p[0] == '0')
                || !int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out _)
            )
            || !Version.TryParse(value, out var version)
        )
            throw new InvalidDataException(
                PackageFiles.EscapeControl($"Expected stable major.minor.patch version, got '{value}'.")
            );
        return version;
    }

    public static bool Matches(string actual, string requirement)
    {
        if (string.IsNullOrWhiteSpace(requirement))
            throw new InvalidDataException("A version requirement cannot be empty.");
        var version = Parse(actual);
        if (requirement == "*")
            return true;
        if (!requirement.StartsWith('^'))
            return version == Parse(requirement);
        return WithinCaret(version, Parse(requirement[1..]));
    }

    // Accepts the dependency requirement forms (`*`, an exact version, a caret range) and additionally
    // space-separated comparators such as `<1.4.2` or `>=1.0.0 <1.4.2`. Every comparator must hold.
    public static bool MatchesRange(string actual, string requirement)
    {
        if (string.IsNullOrWhiteSpace(requirement))
            throw new InvalidDataException("A version range cannot be empty.");
        var version = Parse(actual);
        // Every comparator is parsed before any is evaluated, so an invalid one is rejected even when an
        // earlier one already rules the version out.
        List<(string Symbol, Version Operand)> comparators = [];
        foreach (var comparator in requirement.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (comparator == "*")
                continue;
            var operation =
                comparator.StartsWith(">=", StringComparison.Ordinal) || comparator.StartsWith("<=", StringComparison.Ordinal) ? 2
                : comparator[0] is '<' or '>' or '=' or '^' ? 1
                : 0;
            comparators.Add((comparator[..operation], Parse(comparator[operation..])));
        }
        foreach (var (symbol, operand) in comparators)
        {
            var satisfied = symbol switch
            {
                ">=" => version >= operand,
                "<=" => version <= operand,
                ">" => version > operand,
                "<" => version < operand,
                "^" => WithinCaret(version, operand),
                _ => version == operand,
            };
            if (!satisfied)
                return false;
        }
        return true;
    }

    private static bool WithinCaret(Version version, Version minimum) =>
        version >= minimum
        && (
            minimum.Major > 0 ? version.Major == minimum.Major
            : minimum.Minor > 0 ? version.Major == 0 && version.Minor == minimum.Minor
            : version == minimum
        );
}
