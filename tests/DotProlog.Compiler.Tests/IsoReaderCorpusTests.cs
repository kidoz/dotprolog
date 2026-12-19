using DotProlog.Runtime;

namespace DotProlog.Compiler.Tests;

public sealed class IsoReaderCorpusTests
{
    public static TheoryData<string, PrologLanguageMode> Inputs
    {
        get
        {
            TheoryData<string, PrologLanguageMode> rows = new();
            foreach (var id in IsoReaderCorpus.Ids)
            {
                rows.Add(id, PrologLanguageMode.StrictIso);
                rows.Add(id, PrologLanguageMode.Modern);
            }
            return rows;
        }
    }

    [Fact]
    public void InventoryHasDistinctInputs() => IsoReaderCorpus.CheckInventory();

    [Theory]
    [MemberData(nameof(Inputs))]
    public void SourceFollowsTheGrammar(string id, PrologLanguageMode mode)
    {
        IsoReaderCorpus.CheckSource(id, mode);
        ConformanceEvidence.Passed("reader", mode, "source", id);
    }

    [Theory]
    [MemberData(nameof(Inputs))]
    public void StreamFollowsTheGrammar(string id, PrologLanguageMode mode)
    {
        IsoReaderCorpus.CheckStream(id, mode);
        ConformanceEvidence.Passed("reader", mode, "stream", id);
    }
}
