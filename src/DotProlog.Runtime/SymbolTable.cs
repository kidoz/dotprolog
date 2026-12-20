using System.Numerics;

namespace DotProlog.Runtime;

/// <summary>
/// Interns the atoms, functors, floats, and big integers a program refers to, so that cells can
/// carry small integer identifiers instead of object references. Identifiers are dense and
/// allocated in order, which lets the runtime index tables by identifier rather than hashing.
/// </summary>
public sealed class SymbolTable
{
    private readonly Dictionary<string, int> _atomIds = new(StringComparer.Ordinal);
    private readonly List<string> _atomNames = [];
    private readonly Dictionary<int, int[]> _supplementary = [];
    private readonly Dictionary<Functor, int> _functorIds = [];
    private readonly List<Functor> _functors = [];
    private readonly Dictionary<double, int> _floatIds = [];
    private readonly List<double> _floats = [];
    private readonly Dictionary<BigInteger, int> _bigIds = [];
    private readonly List<BigInteger> _bigs = [];
    private readonly Dictionary<(BigInteger, BigInteger), int> _rationalIds = [];
    private readonly List<(BigInteger Numerator, BigInteger Denominator)> _rationals = [];

    /// <summary>Creates a table pre-populated with the atoms the runtime itself refers to.</summary>
    public SymbolTable()
        : this(codePoints: true) { }

    /// <summary>
    /// Creates a table whose characters are Unicode code points when <paramref name="codePoints"/> is
    /// set, and UTF-16 code units otherwise. Both language modes use code points.
    /// </summary>
    public SymbolTable(bool codePoints)
    {
        CodePoints = codePoints;
        EmptyList = InternAtom("[]");
        ListName = InternAtom(".");
        True = InternAtom("true");
        Fail = InternAtom("fail");
        Curly = InternAtom("{}");
        ListFunctor = InternFunctor(ListName, 2);
    }

    /// <summary>Identifier of the empty list atom <c>[]</c>.</summary>
    public int EmptyList { get; }

    /// <summary>Identifier of the list constructor name <c>'.'</c>.</summary>
    public int ListName { get; }

    /// <summary>Identifier of the atom <c>true</c>.</summary>
    public int True { get; }

    /// <summary>Identifier of the atom <c>fail</c>.</summary>
    public int Fail { get; }

    /// <summary>Identifier of the atom <c>{}</c>.</summary>
    public int Curly { get; }

    /// <summary>Identifier of the list constructor <c>'.'/2</c>.</summary>
    public int ListFunctor { get; }

    /// <summary>Whether a character is a Unicode code point rather than a UTF-16 code unit.</summary>
    public bool CodePoints { get; }

    /// <summary>Number of distinct atom and string texts retained for this program's lifetime.</summary>
    public int AtomCount => _atomNames.Count;

    /// <summary>Number of distinct floating-point values retained for this program's lifetime.</summary>
    public int FloatCount => _floats.Count;

    /// <summary>Number of distinct big integers retained for this program's lifetime.</summary>
    public int BigIntegerCount => _bigs.Count;

    /// <summary>Number of distinct rationals retained for this program's lifetime.</summary>
    public int RationalCount => _rationals.Count;

    /// <summary>Number of distinct functors interned so far.</summary>
    public int FunctorCount => _functors.Count;

    internal void EnsureAtomAndFunctorCapacity(int atomCapacity, int functorCapacity)
    {
        // Keep the reverse lookups on their normal doubling sequence.
        static int ListCapacity(int count) => (int)Math.Min(BitOperations.RoundUpToPowerOf2((uint)count), (uint)Array.MaxLength);

        _atomIds.EnsureCapacity(atomCapacity);
        _atomNames.EnsureCapacity(ListCapacity(atomCapacity));
        _functorIds.EnsureCapacity(functorCapacity);
        _functors.EnsureCapacity(ListCapacity(functorCapacity));
    }

    // Bytecode and index keys contain dense IDs. Recreate them in the original order,
    // including the numeric tables, without retaining a reference to the first engine.
    internal sealed class LibrarySymbols(SymbolTable source)
    {
        private readonly string[] _atoms = [.. source._atomNames];
        private readonly Functor[] _functors = [.. source._functors];
        private readonly double[] _floats = [.. source._floats];
        private readonly BigInteger[] _bigs = [.. source._bigs];
        private readonly (BigInteger Numerator, BigInteger Denominator)[] _rationals = [.. source._rationals];

        internal void Install(SymbolTable target)
        {
            // Core builtins have already interned a common prefix. Check their IDs
            // in order without looking each name and functor up in a dictionary.
            var atoms = Math.Min(target.AtomCount, _atoms.Length);
            var functors = Math.Min(target.FunctorCount, _functors.Length);
            for (var i = 0; i < atoms; i++)
                if (target.AtomName(i) != _atoms[i])
                    throw RegistrationOrderMismatch();
            for (var i = 0; i < functors; i++)
                if (target.GetFunctor(i) != _functors[i])
                    throw RegistrationOrderMismatch();

            for (var i = atoms; i < _atoms.Length; i++)
                CheckId(i, target.InternAtom(_atoms[i]));
            for (var i = functors; i < _functors.Length; i++)
                CheckId(i, target.InternFunctor(_functors[i].NameAtom, _functors[i].Arity));
            for (var i = 0; i < _floats.Length; i++)
                CheckId(i, target.InternFloat(_floats[i]));
            for (var i = 0; i < _bigs.Length; i++)
                CheckId(i, target.InternBig(_bigs[i]));
            for (var i = 0; i < _rationals.Length; i++)
                CheckId(i, target.InternRational(_rationals[i].Numerator, _rationals[i].Denominator));
        }

        private static void CheckId(int expected, int actual)
        {
            if (actual != expected)
                throw RegistrationOrderMismatch();
        }

        private static InvalidOperationException RegistrationOrderMismatch() =>
            new("The bundled library requires the original symbol registration order.");
    }

    /// <summary>
    /// Returns the identifier for <paramref name="name"/>, interning it if necessary. When characters
    /// are code points, interned text is well-formed: an unpaired surrogate becomes U+FFFD, and the
    /// positions of the text's supplementary characters are recorded once, here.
    /// </summary>
    public int InternAtom(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (_atomIds.TryGetValue(name, out var id))
        {
            return id;
        }

        int[]? supplementary = null;
        if (CodePoints && name.AsSpan().ContainsAnyInRange('\uD800', '\uDFFF'))
        {
            (name, supplementary) = CodePointText.WellFormed(name);
            if (_atomIds.TryGetValue(name, out id))
            {
                return id;
            }
        }

        id = _atomNames.Count;
        _atomNames.Add(name);
        _atomIds[name] = id;
        if (supplementary is not null)
        {
            _supplementary[id] = supplementary;
        }

        return id;
    }

    /// <summary>Returns the text of atom <paramref name="atomId"/>.</summary>
    public string AtomName(int atomId) => _atomNames[atomId];

    /// <summary>The text of atom <paramref name="atomId"/>, indexed by character.</summary>
    internal CodePointText TextOf(int atomId) => new(_atomNames[atomId], _supplementary.GetValueOrDefault(atomId));

    /// <summary>Returns the identifier for a functor, interning it if necessary.</summary>
    public int InternFunctor(int nameAtom, int arity)
    {
        var functor = new Functor(nameAtom, arity);
        if (_functorIds.TryGetValue(functor, out var id))
        {
            return id;
        }

        id = _functors.Count;
        _functors.Add(functor);
        _functorIds[functor] = id;
        return id;
    }

    /// <summary>Returns the identifier for a functor named <paramref name="name"/>, interning it if necessary.</summary>
    public int InternFunctor(string name, int arity) => InternFunctor(InternAtom(name), arity);

    /// <summary>Returns the functor with identifier <paramref name="functorId"/>.</summary>
    public Functor GetFunctor(int functorId) => _functors[functorId];

    /// <summary>Returns the arity of functor <paramref name="functorId"/>.</summary>
    public int ArityOf(int functorId) => _functors[functorId].Arity;

    /// <summary>Returns a display form of a functor, such as <c>append/3</c>.</summary>
    public string DescribeFunctor(int functorId)
    {
        var functor = _functors[functorId];
        return $"{_atomNames[functor.NameAtom]}/{functor.Arity}";
    }

    /// <summary>
    /// Returns the identifier for <paramref name="value"/>, interning it if necessary. Interning by
    /// value keeps cell equality usable as float identity. Both signed zeros canonicalize to positive zero.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is NaN or infinite.</exception>
    public int InternFloat(double value)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "Prolog floats must be finite.");
        }

        if (value == 0)
        {
            value = 0.0;
        }

        if (_floatIds.TryGetValue(value, out var id))
        {
            return id;
        }

        id = _floats.Count;
        _floats.Add(value);
        _floatIds[value] = id;
        return id;
    }

    /// <summary>Returns the float with identifier <paramref name="floatId"/>.</summary>
    public double GetFloat(int floatId) => _floats[floatId];

    /// <summary>
    /// Returns the identifier for <paramref name="value"/>, interning it if necessary. The value
    /// must be outside the fixnum range — values that fit a cell stay <see cref="CellTag.Integer"/>
    /// cells, which keeps cell equality usable as integer value identity.
    /// </summary>
    public int InternBig(BigInteger value)
    {
        if (_bigIds.TryGetValue(value, out var id))
        {
            return id;
        }

        id = _bigs.Count;
        _bigs.Add(value);
        _bigIds[value] = id;
        return id;
    }

    /// <summary>Returns the big integer with identifier <paramref name="bigId"/>.</summary>
    public BigInteger GetBig(int bigId) => _bigs[bigId];

    /// <summary>
    /// Returns the identifier for the canonical rational <paramref name="numerator"/> over
    /// <paramref name="denominator"/>, interning it if necessary. The pair must already be
    /// canonical — gcd 1 and denominator greater than 1 — because values with denominator 1 stay
    /// integer cells, which keeps cell equality usable as number identity.
    /// </summary>
    public int InternRational(BigInteger numerator, BigInteger denominator)
    {
        if (_rationalIds.TryGetValue((numerator, denominator), out var id))
        {
            return id;
        }

        id = _rationals.Count;
        _rationals.Add((numerator, denominator));
        _rationalIds[(numerator, denominator)] = id;
        return id;
    }

    /// <summary>Returns the rational with identifier <paramref name="rationalId"/>.</summary>
    public (BigInteger Numerator, BigInteger Denominator) GetRational(int rationalId) => _rationals[rationalId];
}
