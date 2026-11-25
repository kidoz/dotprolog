using DotProlog.Compiler;
using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.Compiler.Tests;

/// <summary>
/// A file that another source of a program includes is part of that source's text. Compiling it a
/// second time on its own would define its clauses and run its initialization goals twice. Neither
/// the order of the sources nor the way the include spells the name may change that.
/// </summary>
public sealed class CompiledSourceOrderTests : IDisposable
{
    private const string Helper = ":- dynamic p/1.\np(1).\n:- initialization(true).\n";
    private const string Main = "main :- findall(X, p(X), L), length(L, N), N == 1, write(ok).\n:- initialization(main).\n";

    private readonly string _directory = Directory.CreateTempSubdirectory("dotprolog-order-").FullName;

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Theory]
    [InlineData(":- include('helpers.pl').", true)]
    [InlineData(":- include('helpers.pl').", false)]
    // The compiler also takes the name without the extension, which a reading of the text alone does not find.
    [InlineData(":- include(helpers).", true)]
    [InlineData(":- include(helpers).", false)]
    public void AnIncludedSourceIsCompiledOnceHoweverTheIncludeSpellsItsName(string directive, bool mainFirst)
    {
        Write("helpers.pl", Helper);
        Write(mainFirst ? "a_main.pl" : "z_main.pl", directive + "\n" + Main);

        AssertCompiledOnce(Compile());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnIncludedSourceInAnotherDirectoryIsCompiledOnce(bool mainFirst)
    {
        Write("lib/b.pl", Helper);
        Write(mainFirst ? "a_app/main.pl" : "z_app/main.pl", ":- include('../lib/b.pl').\n" + Main);

        AssertCompiledOnce(Compile());
    }

    // A volume that does not tell letter cases apart makes 'HELPERS.pl' and helpers.pl one file,
    // and what one load records about it must answer to either spelling.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnIncludedSourceIsCompiledOnceUnderAnotherLetterCase(bool mainFirst)
    {
        Assert.SkipUnless(
            VolumeIgnoresCase(_directory),
            "This volume tells letter cases apart, so the two spellings are two files."
        );
        Write("helpers.pl", Helper);
        Write(mainFirst ? "a_main.pl" : "z_main.pl", ":- include('HELPERS.pl').\n" + Main);

        AssertCompiledOnce(Compile());
    }

    // A file that is not a source of the program brings the included source in; the order of the
    // program's own sources still must not compile it twice.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnIncludedSourceReachedThroughAFileThatIsNotASourceIsCompiledOnce(bool mainFirst)
    {
        Write("a_mid.pl", ":- include('helpers.pl').\nmid(1).\n");
        Write("helpers.pl", Helper);
        var main = Write(mainFirst ? "b_main.pl" : "z_main.pl", ":- include('a_mid.pl').\n" + Main);

        AssertCompiledOnce(Compile(main, Path.Combine(_directory, "helpers.pl")));
    }

    // A directory of the project that is a symbolic link is another name for where it leads. A
    // source included through it is the source the program already lists.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnIncludedSourceNamedThroughASymbolicLinkIsCompiledOnce(bool mainFirst)
    {
        Assert.SkipWhen(
            OperatingSystem.IsWindows(),
            "Creating a symbolic link needs a privilege Windows does not grant by default."
        );
        Write("helpers.pl", Helper);
        var main = Write(mainFirst ? "a_main.pl" : "z_main.pl", ":- include('loop/helpers.pl').\n" + Main);
        File.CreateSymbolicLink(Path.Combine(_directory, "loop"), _directory);

        AssertCompiledOnce(Compile(main, Path.Combine(_directory, "helpers.pl")));
    }

    [Fact]
    public void ASourceThatIncludesItselfIsReported()
    {
        Write("a.pl", ":- include('a.pl').\nq(1).\n");

        var model = CompiledProgramBuilder.Compile(
            Sources(),
            [],
            PrologLanguageMode.Modern,
            PrologFlagOverrides.None,
            out var diagnostics
        );

        Assert.Null(model);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == CompilerDiagnosticIds.IncludeCycle);
    }

    [Fact]
    public void FilesReadNamesWhatTheSourcesReadBesidesThemselves()
    {
        // extra.pl is not a source of the program: only the include brings it in.
        var main = Write("a_main.pl", ":- include('helpers.pl').\n:- include('extra.pl').\n" + Main);
        Write("helpers.pl", Helper);
        Write("extra.pl", "extra(1).\n");

        var read = PrologSourceDependencies.FilesRead(
            Sources(main, Path.Combine(_directory, "helpers.pl")),
            PrologLanguageMode.Modern,
            PrologFlagOverrides.None
        );

        var extra = Assert.Single(read);
        Assert.Equal(Path.Combine(_directory, "extra.pl"), extra);
    }

    private string Write(string name, string text)
    {
        var path = Path.Combine(_directory, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    // The program's sources in the order a build lists them: by path. With names, only those.
    private List<(string Name, string Text)> Sources(params string[] only)
    {
        List<(string Name, string Text)> sources =
        [
            .. Directory
                .EnumerateFiles(_directory, "*.pl", SearchOption.AllDirectories)
                .OrderBy(path => path, StringComparer.Ordinal)
                .Select(path => (path, File.ReadAllText(path))),
        ];

        return only.Length == 0 ? sources : [.. sources.Where(source => only.Contains(source.Name, StringComparer.Ordinal))];
    }

    private CompiledProgramModel? Compile(params string[] only) =>
        CompiledProgramBuilder.Compile(
            Sources(only),
            [],
            PrologLanguageMode.Modern,
            PrologFlagOverrides.None,
            out var diagnostics
        );

    // One clause of p/1, and one initialization goal from each file.
    private static void AssertCompiledOnce(CompiledProgramModel? model)
    {
        Assert.True(model is not null, "The program did not compile.");
        var functor = model!.Functors.IndexOf(("p", 1));
        Assert.True(functor >= 0, "p/1 is not in the program.");
        var predicate = Assert.Single(model.DynamicPredicates, predicate => predicate.Functor == functor);
        Assert.Single(predicate.Clauses);
        Assert.Equal(2, model.Initialization.Count);
    }

    // Whether the volume under <paramref name="directory"/> tells Name.tmp and NAME.tmp apart.
    internal static bool VolumeIgnoresCase(string directory)
    {
        var path = Path.Combine(directory, "DotProlog-case-probe.tmp");
        File.WriteAllText(path, string.Empty);
        try
        {
            return File.Exists(Path.Combine(directory, "DOTPROLOG-CASE-PROBE.TMP"));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
