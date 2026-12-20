using System.Globalization;

namespace DotProlog.Runtime;

public readonly ref partial struct ClrImportContext
{
    /// <summary>Reads a canonical Guid atom.</summary>
    public Guid ReadGuid(Cell term) =>
        TryGuid(ReadAtom(term), out var value) ? value : throw PrologErrors.Domain(_machine, "guid", Input(term));

    internal static bool TryGuid(string text, out Guid value) =>
        Guid.TryParseExact(text, "D", out value) && value.ToString("D", CultureInfo.InvariantCulture) == text;

    /// <summary>Returns a canonical Guid atom.</summary>
    public Cell WriteGuid(Guid value) => WriteAtom(value.ToString("D", CultureInfo.InvariantCulture));

    /// <summary>Reads a canonical DateOnly atom.</summary>
    public DateOnly ReadDateOnly(Cell term) =>
        TryDateOnly(ReadAtom(term), out var value) ? value : throw PrologErrors.Domain(_machine, "date_only", Input(term));

    internal static bool TryDateOnly(string text, out DateOnly value) =>
        DateOnly.TryParseExact(text, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out value)
        && value.ToString("O", CultureInfo.InvariantCulture) == text;

    /// <summary>Returns a canonical DateOnly atom.</summary>
    public Cell WriteDateOnly(DateOnly value) => WriteAtom(value.ToString("O", CultureInfo.InvariantCulture));

    /// <summary>Reads a canonical TimeOnly atom.</summary>
    public TimeOnly ReadTimeOnly(Cell term) =>
        TryTimeOnly(ReadAtom(term), out var value) ? value : throw PrologErrors.Domain(_machine, "time_only", Input(term));

    internal static bool TryTimeOnly(string text, out TimeOnly value) =>
        TimeOnly.TryParseExact(text, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out value)
        && value.ToString("O", CultureInfo.InvariantCulture) == text;

    /// <summary>Returns a canonical TimeOnly atom.</summary>
    public Cell WriteTimeOnly(TimeOnly value) => WriteAtom(value.ToString("O", CultureInfo.InvariantCulture));

    /// <summary>Reads a canonical DateTimeOffset atom.</summary>
    public DateTimeOffset ReadDateTimeOffset(Cell term) =>
        TryDateTimeOffset(ReadAtom(term), out var value)
            ? value
            : throw PrologErrors.Domain(_machine, "date_time_offset", Input(term));

    internal static bool TryDateTimeOffset(string text, out DateTimeOffset value) =>
        DateTimeOffset.TryParseExact(text, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out value)
        && value.ToString("O", CultureInfo.InvariantCulture) == text;

    /// <summary>Returns a canonical DateTimeOffset atom.</summary>
    public Cell WriteDateTimeOffset(DateTimeOffset value) => WriteAtom(value.ToString("O", CultureInfo.InvariantCulture));

    /// <summary>Reads a canonical TimeSpan atom.</summary>
    public TimeSpan ReadTimeSpan(Cell term) =>
        TryTimeSpan(ReadAtom(term), out var value) ? value : throw PrologErrors.Domain(_machine, "time_span", Input(term));

    internal static bool TryTimeSpan(string text, out TimeSpan value) =>
        TimeSpan.TryParseExact(text, "c", CultureInfo.InvariantCulture, out value)
        && value.ToString("c", CultureInfo.InvariantCulture) == text;

    /// <summary>Returns a canonical TimeSpan atom.</summary>
    public Cell WriteTimeSpan(TimeSpan value) => WriteAtom(value.ToString("c", CultureInfo.InvariantCulture));
}
