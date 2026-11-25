using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler.Tests;

public sealed class LintSourceProviderTests
{
    [Fact]
    public void CancellationBeforeLoadingDoesNotReadSources()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            PrologLintSourceLoader.Load(
                Path.Combine(Path.GetTempPath(), "root.pl"),
                ":- include('child.pl').",
                new BytecodeProgram(),
                _ => throw new InvalidOperationException("Must not read"),
                cancellation.Token
            )
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData("child. :- include('next.pl').")]
    public void CancellationDuringIncludeReadPropagatesInsteadOfBecomingDiagnostic(string text)
    {
        using var cancellation = new CancellationTokenSource();
        var reads = 0;
        Assert.Throws<OperationCanceledException>(() =>
            PrologLintSourceLoader.Load(
                Path.Combine(Path.GetTempPath(), "root.pl"),
                ":- include('child.pl'). root.",
                new BytecodeProgram(),
                _ =>
                {
                    reads++;
                    cancellation.Cancel();
                    return text;
                },
                cancellation.Token
            )
        );
        Assert.Equal(1, reads);
    }

    [Fact]
    public void ProviderReceivesAbsoluteNestedPathsAndPreservesReaderStateAndOwnership()
    {
        var root = Path.Combine(Path.GetTempPath(), "DotProlog-provider", "root.pl");
        List<string> reads = [];
        var loaded = PrologLintSourceLoader.Load(
            root,
            ":- include('sub/ops.pl').\nalice likes bob.",
            new BytecodeProgram(),
            path =>
            {
                reads.Add(path);
                return path.EndsWith("ops.pl", StringComparison.Ordinal)
                    ? ":- include('../declarations.pl')."
                    : ":- op(500, xfy, likes).";
            },
            TestContext.Current.CancellationToken
        );
        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(Path.Combine(Path.GetDirectoryName(root)!, "sub", "ops.pl"), reads[0]);
        Assert.Equal(Path.Combine(Path.GetDirectoryName(root)!, "declarations.pl"), reads[1]);
        Assert.Equal(reads[1], loaded.Source.FileForClause(0));
        Assert.Equal(root, loaded.Source.FileForClause(1));
        Assert.Equal("likes", Assert.IsType<CompoundTerm>(loaded.Source.Clauses[1]).Name);
    }

    [Fact]
    public void IncludeExpansionPreservesDoubleQuotesAcrossPhysicalFileBoundaries()
    {
        var root = Path.Combine(Path.GetTempPath(), "DotProlog-provider", "root.pl");
        var loaded = PrologLintSourceLoader.Load(
            root,
            ":- set_prolog_flag(double_quotes, codes).\n"
                + ":- include('child.pl').\n"
                + "after_include :- number_codes(_, \"2\").",
            new BytecodeProgram(),
            _ => "included :- number_codes(_, \"1\").\n:- set_prolog_flag(double_quotes, chars).",
            TestContext.Current.CancellationToken
        );

        var diagnostics = PrologLinter.AnalyzeProgram([loaded.Source]);

        var diagnostic = Assert.Single(
            diagnostics,
            diagnostic => diagnostic.Id == LintDiagnosticIds.DoubleQuotedListKindMismatch
        );
        Assert.Equal(root, diagnostic.FileName);
        Assert.Contains("double_quotes=chars", diagnostic.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(
            diagnostics,
            diagnostic => diagnostic.FileName?.EndsWith("child.pl", StringComparison.Ordinal) == true
        );
    }

    [Fact]
    public void ProviderFailureBecomesResolutionDiagnosticAtIncludeSite()
    {
        var root = Path.Combine(Path.GetTempPath(), "root.pl");
        var loaded = PrologLintSourceLoader.Load(
            root,
            ":- include('missing.pl').",
            new BytecodeProgram(),
            _ => throw new FileNotFoundException("Missing overlay"),
            TestContext.Current.CancellationToken
        );
        var diagnostic = Assert.Single(loaded.Diagnostics);
        Assert.Equal(LintDiagnosticIds.UnresolvedLintSource, diagnostic.Id);
        Assert.Equal(root, diagnostic.FileName);
        Assert.True(diagnostic.Span.Length > 0);
    }

    [Fact]
    public void ProviderExpansionKeepsDepthLimit()
    {
        var root = Path.Combine(Path.GetTempPath(), "root.pl");
        var count = 0;
        var loaded = PrologLintSourceLoader.Load(
            root,
            ":- include('next.pl').",
            new BytecodeProgram(),
            _ => $":- include('next{++count}.pl').",
            TestContext.Current.CancellationToken
        );
        Assert.Equal(63, count);
        Assert.Contains(loaded.Diagnostics, diagnostic => diagnostic.Id == LintDiagnosticIds.UnresolvedLintSource);
    }

    // The text of a source names the files it includes, and these tools read source rather than run
    // it. An include is followed only inside the analysis root, and expansion is bounded.
    [Fact]
    public void AnIncludeOutsideTheRootIsReportedAndNotRead()
    {
        var root = Path.Combine(Path.GetTempPath(), "DotProlog-contained", "root.pl");
        var loaded = PrologLintSourceLoader.Load(
            root,
            ":- include('../secret.pl'). q(1).",
            new BytecodeProgram(),
            _ => throw new InvalidOperationException("Must not read"),
            TestContext.Current.CancellationToken
        );

        var diagnostic = Assert.Single(loaded.Diagnostics);
        Assert.Equal(LintDiagnosticIds.UnresolvedLintSource, diagnostic.Id);
        Assert.Contains("outside the analysis root", diagnostic.Message, StringComparison.Ordinal);
        Assert.Single(loaded.Source.Clauses, clause => clause is CompoundTerm { Name: "q" });
    }

    [Fact]
    public void AnIncludeAnAbsolutePathNamesIsReportedAndNotRead()
    {
        var root = Path.Combine(Path.GetTempPath(), "DotProlog-contained", "root.pl");
        var reads = 0;
        PrologLintSourceLoader.Load(
            root,
            ":- include('/etc/hosts').",
            new BytecodeProgram(),
            _ =>
            {
                reads++;
                return string.Empty;
            },
            TestContext.Current.CancellationToken
        );

        Assert.Equal(0, reads);
    }

    [Fact]
    public void AnIncludeReachingBackIntoAWiderRootIsRead()
    {
        var directory = Path.Combine(Path.GetTempPath(), "DotProlog-contained");
        var root = Path.Combine(directory, "sub", "root.pl");
        var loaded = PrologLintSourceLoader.LoadBounded(
            root,
            ":- include('../rules.pl').",
            new BytecodeProgram(),
            (_, _) => "rule(1).",
            directory,
            TestContext.Current.CancellationToken
        );

        Assert.Empty(loaded.Diagnostics);
        Assert.Single(loaded.Source.Clauses, clause => clause is CompoundTerm { Name: "rule" });
    }

    // The root check compares names. A directory inside the root that is itself a symbolic link
    // leads wherever it points, so a path may stay inside the root by name and leave it on disk.
    [Fact]
    public void AnIncludeThroughADirectoryThatIsASymbolicLinkIsReportedAndNotRead()
    {
        Assert.SkipWhen(
            OperatingSystem.IsWindows(),
            "Creating a symbolic link needs a privilege Windows does not grant by default."
        );
        using var directory = new SymbolicLinkDirectory();
        var reads = 0;
        var loaded = PrologLintSourceLoader.Load(
            directory.Root,
            ":- include('link/deeper/secret.pl').",
            new BytecodeProgram(),
            _ =>
            {
                reads++;
                return "secret(1).";
            },
            TestContext.Current.CancellationToken
        );

        Assert.Equal(0, reads);
        var diagnostic = Assert.Single(loaded.Diagnostics);
        Assert.Equal(LintDiagnosticIds.UnresolvedLintSource, diagnostic.Id);
        Assert.Contains("symbolic link", diagnostic.Message, StringComparison.Ordinal);
        Assert.Empty(loaded.Source.Clauses);
    }

    [Fact]
    public void AnIncludeOfAFileThatIsASymbolicLinkIsReportedAndNotRead()
    {
        Assert.SkipWhen(
            OperatingSystem.IsWindows(),
            "Creating a symbolic link needs a privilege Windows does not grant by default."
        );
        using var directory = new SymbolicLinkDirectory();
        var reads = 0;
        var loaded = PrologLintSourceLoader.Load(
            directory.Root,
            ":- include('file-link.pl').",
            new BytecodeProgram(),
            _ =>
            {
                reads++;
                return "secret(1).";
            },
            TestContext.Current.CancellationToken
        );

        Assert.Equal(0, reads);
        var diagnostic = Assert.Single(loaded.Diagnostics);
        Assert.Contains("it is a symbolic link", diagnostic.Message, StringComparison.Ordinal);
    }

    // A real directory inside the root that is not a link is followed as usual.
    [Fact]
    public void AnIncludeThroughARealDirectoryIsRead()
    {
        using var directory = new SymbolicLinkDirectory();
        var loaded = PrologLintSourceLoader.Load(
            directory.Root,
            ":- include('real/inner.pl').",
            new BytecodeProgram(),
            _ => "inner(1).",
            TestContext.Current.CancellationToken
        );

        Assert.Empty(loaded.Diagnostics);
        Assert.Single(loaded.Source.Clauses, clause => clause is CompoundTerm { Name: "inner" });
    }

    // <base>/proj is the root's directory: link -> <base>/outside, file-link.pl -> <base>/outside/secret.pl
    // and real/inner.pl; the files outside are secret.pl and deeper/secret.pl.
    private sealed class SymbolicLinkDirectory : IDisposable
    {
        private readonly string _base = Path.Combine(Path.GetTempPath(), "DotProlog-links-" + Guid.NewGuid().ToString("N"));

        internal SymbolicLinkDirectory()
        {
            Directory.CreateDirectory(Path.Combine(_base, "outside", "deeper"));
            Directory.CreateDirectory(Path.Combine(_base, "proj", "real"));
            File.WriteAllText(Path.Combine(_base, "outside", "secret.pl"), "secret(1).\n");
            File.WriteAllText(Path.Combine(_base, "outside", "deeper", "secret.pl"), "secret(1).\n");
            File.WriteAllText(Path.Combine(_base, "proj", "real", "inner.pl"), "inner(1).\n");
            File.CreateSymbolicLink(Path.Combine(_base, "proj", "link"), Path.Combine(_base, "outside"));
            File.CreateSymbolicLink(Path.Combine(_base, "proj", "file-link.pl"), Path.Combine(_base, "outside", "secret.pl"));
        }

        internal string Root => Path.Combine(_base, "proj", "root.pl");

        public void Dispose() => Directory.Delete(_base, recursive: true);
    }

    [Fact]
    public void ExpansionIsBounded()
    {
        // Every included file includes two more, so the work doubles with each level while the depth
        // stays far below its own limit.
        var reads = 0;
        var loaded = PrologLintSourceLoader.Load(
            Path.Combine(Path.GetTempPath(), "root.pl"),
            ":- include('left.pl'). :- include('right.pl').",
            new BytecodeProgram(),
            _ =>
            {
                reads++;
                return $":- include('left{reads}.pl'). :- include('right{reads}.pl').";
            },
            TestContext.Current.CancellationToken
        );

        Assert.Equal(PrologLintSourceLoader.MaxIncludeExpansions, reads);
        Assert.Contains(
            loaded.Diagnostics,
            diagnostic => diagnostic.Message.Contains("exceeds the maximum of", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void TextPastTheCharacterBudgetIsAWarningAndReadsNoFurther()
    {
        var budget = PrologLintSourceLoader.MaxIncludeCharacters;
        var limits = new List<int>();
        var loaded = PrologLintSourceLoader.LoadBounded(
            Path.Combine(Path.GetTempPath(), "root.pl"),
            ":- include('huge.pl'). :- include('after.pl').",
            new BytecodeProgram(),
            (_, limit) =>
            {
                limits.Add(limit);
                return new string('a', limit + 1);
            },
            null,
            TestContext.Current.CancellationToken
        );

        // The second include is offered nothing, so it too is refused without a real read.
        Assert.Equal([budget, 0], limits);
        Assert.Equal(
            2,
            loaded.Diagnostics.Count(diagnostic => diagnostic.Message.Contains($"{budget} characters", StringComparison.Ordinal))
        );
    }

    [Fact]
    public void ReadBoundedStopsOneCharacterPastTheLimit()
    {
        var path = Path.Combine(Path.GetTempPath(), "DotProlog-bounded-" + Guid.NewGuid().ToString("N") + ".pl");
        File.WriteAllText(path, new string('x', 300));

        try
        {
            Assert.Equal(300, PrologLintSourceLoader.ReadBounded(path, 300).Length);
            Assert.Equal(11, PrologLintSourceLoader.ReadBounded(path, 10).Length);
            Assert.Equal(1, PrologLintSourceLoader.ReadBounded(path, 0).Length);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
