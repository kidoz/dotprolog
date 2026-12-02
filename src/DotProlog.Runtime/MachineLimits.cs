namespace DotProlog.Runtime;

/// <summary>
/// Per-machine upper bounds on the explicit execution areas: heap, environment stack, trail, and
/// choice points. Each bound is optional; an omitted bound runs up to <see cref="Array.MaxLength"/>.
/// Crossing any bound raises ISO <c>resource_error(memory)</c>, which <c>catch/3</c> can handle.
/// </summary>
public sealed record MachineLimits
{
    /// <summary>No configured bounds apart from <see cref="Array.MaxLength"/>.</summary>
    public static MachineLimits None { get; } = new();

    /// <summary>Maximum number of cells the heap may grow to, or <c>null</c> for <see cref="Array.MaxLength"/>.</summary>
    public int? MaxHeapCells { get; init; }

    /// <summary>Maximum number of cells the environment stack may grow to, or <c>null</c> for <see cref="Array.MaxLength"/>.</summary>
    public int? MaxStackCells { get; init; }

    /// <summary>Maximum number of entries the trail may grow to, or <c>null</c> for <see cref="Array.MaxLength"/>.</summary>
    public int? MaxTrailEntries { get; init; }

    /// <summary>Maximum number of live choice points, or <c>null</c> for <see cref="Array.MaxLength"/>.</summary>
    public int? MaxChoicePoints { get; init; }

    internal int EffectiveHeapLimit => EffectiveLimit(MaxHeapCells, nameof(MaxHeapCells));

    internal int EffectiveStackLimit => EffectiveLimit(MaxStackCells, nameof(MaxStackCells));

    internal int EffectiveTrailLimit => EffectiveLimit(MaxTrailEntries, nameof(MaxTrailEntries));

    internal int EffectiveChoicePointLimit => EffectiveLimit(MaxChoicePoints, nameof(MaxChoicePoints));

    internal void Validate()
    {
        _ = EffectiveHeapLimit;
        _ = EffectiveStackLimit;
        _ = EffectiveTrailLimit;
        _ = EffectiveChoicePointLimit;
    }

    // Computes the next backing-array capacity without signed-int overflow. Returns -1 when the
    // requested length exceeds the configured limit or Array.MaxLength.
    internal static int NextCapacity(int current, long required, int limit)
    {
        var ceiling = Math.Min(limit, Array.MaxLength);
        if (ceiling <= 0 || required < 0 || required > ceiling)
        {
            return -1;
        }

        if (required <= current)
        {
            return current;
        }

        var doubled = current > 0 ? (long)current * 2 : 1L;
        var next = Math.Max(doubled, required);
        return (int)Math.Min(next, ceiling);
    }

    private static int EffectiveLimit(int? configured, string name)
    {
        if (configured is not { } value)
        {
            return Array.MaxLength;
        }

        if (value <= 0)
        {
            throw new ArgumentOutOfRangeException(name, value, "Machine limits must be positive.");
        }

        return Math.Min(value, Array.MaxLength);
    }
}
