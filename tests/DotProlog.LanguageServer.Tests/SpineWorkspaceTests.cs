using DotProlog.Compiler;
using DotProlog.Runtime;

namespace DotProlog.LanguageServer.Tests;

/// <summary>
/// A document may hold one long spine: a list, quoted text, a sequence of goals, a ladder of
/// if-then-elses. Diagnostics and every language feature must follow it without a frame per link;
/// a stack overflow would end the editor's server process.
/// </summary>
public sealed class SpineWorkspaceTests
{
    // Far below the default thread stack, so a walk that recursed per link would overflow here.
    private const int SmallStackBytes = 512 * 1024;

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "DotProlog LSP spine tests",
        Guid.NewGuid().ToString("N")
    );

    [Fact]
    public void DiagnosticsAndEveryFeatureFollowLongSpines()
    {
        const int length = 20_000;
        var goals = string.Concat(Enumerable.Repeat("step, ", length));
        var rungs = string.Join(" ; ", Enumerable.Range(1, length).Select(i => $"X = {i} -> R = r{i}"));
        var list = "[" + string.Join(",", Enumerable.Repeat("a", length)) + "]";

        var text = $"table({list}).\n";
        text += $"text(\"{new string('a', 50_000)}\").\n";
        text += "step.\ndone.\n";
        text += $"long_body :- {goals}done.\n";
        text += $"ladder(X, R) :- ({rungs} ; R = none).\n";
        text += "caller :- table(L), ladder(1, R).\n";
        var uri = new Uri(Path.Combine(_directory, "spine.pl")).AbsoluteUri;

        // The last clause is `caller :- table(L), ladder(1, R).`: `table` starts at column 10.
        var line = text.Count(c => c == '\n') - 1;

        var outcome = OnSmallStack(() =>
        {
            var workspace = new DocumentWorkspace(PrologLanguageMode.Modern);
            var publications = workspace.Update(new DocumentSnapshot(uri, text, 1));
            var published = Assert.Single(publications, publication => publication.Uri == uri);
            return (
                Published: published.Diagnostics.Count,
                Definitions: workspace.Definition(uri, line, 12, false).Count,
                References: workspace.References(uri, line, 12, true).Count,
                Hover: workspace.Hover(uri, line, 12, false) is not null,
                Completion: workspace.Completion(uri, line, 9).Count,
                Rename: workspace.Rename(uri, line, 12, "renamed") is not null,
                Symbols: workspace.Symbols(uri, true).Count
            );
        });

        Assert.True(outcome.Definitions > 0);
        Assert.True(outcome.References > 0);
        Assert.True(outcome.Rename);
        Assert.True(outcome.Symbols > 0);
    }

    // An exception on the small-stack thread is handed back as the failure of the test; letting it
    // escape would end the test process instead.
    private static T OnSmallStack<T>(Func<T> action)
    {
        T result = default!;
        Exception? failure = null;
        var worker = new Thread(
            () =>
            {
                try
                {
                    result = action();
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
            },
            SmallStackBytes
        );
        worker.Start();
        worker.Join();

        Assert.Null(failure);
        return result;
    }
}
