using DotProlog.Runtime;

namespace DotProlog.Compiler.Tests;

public sealed class SourceDebuggerTests
{
    [Fact]
    public void BacktrackingRestoresTheCallerAndBindingsAndSkipsMismatchedHeads()
    {
        using var engine = new PrologEngine();
        List<string> observed = [];
        SourceDebugger? debugger = null;
        debugger = new SourceDebugger(
            engine,
            (_, _) => { },
            (point, frame) =>
            {
                if (point.Name != "accept/1")
                    return;
                var stack = debugger!.Frames(point, frame).ToArray();
                Assert.Equal("main/0", stack[1].Point.Name);
                var (name, slot) = Assert.Single(stack[1].Point.Slots);
                Assert.Equal("X", name);
                observed.Add($"{point.Line}:{debugger.Value(stack[1].Frame, slot)}");
            }
        );
        engine.ConsultOrThrow(
            """
            :- initialization(main).
            main :- pick(X), accept(X).
            pick(a).
            pick(b).
            accept(c).
            accept(a) :- fail.
            accept(b).
            """,
            "branches.pl"
        );
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal(["6:a", "6:a", "7:b"], observed);
    }

    [Fact]
    public void NamedSlotsBecomeVisibleOnlyAfterInitializationAndLargeTermsAreBounded()
    {
        using var engine = new PrologEngine();
        List<string> observed = [];
        SourceDebugger? debugger = null;
        debugger = new SourceDebugger(
            engine,
            (_, _) => { },
            (point, frame) =>
            {
                if (point.Name != "main/0")
                    return;
                observed.Add(string.Join(",", point.Slots.Select(pair => pair.Key)));
                if (point.Line == 5)
                {
                    var slot = point.Slots.Single(pair => pair.Key == "X").Value;
                    var text = debugger!.Value(frame, slot);
                    Assert.EndsWith("…", text);
                    Assert.True(text.Length <= 4097);
                }
            }
        );
        engine.ConsultOrThrow(
            $"""
            :- initialization(main).
            main :-
                X = {new string('a', 5000)},
                Y = ok,
                Y == ok.
            """,
            "values.pl"
        );
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Equal(["", "", "X", "X,Y"], observed);
    }

    [Theory]
    [InlineData("winning_path.txt")]
    [InlineData("mercy_path.txt")]
    public void GreymerePlaysThroughWithSourcePointsAndInteractiveInput(string route)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "GreymereAdventure");
        using var input = File.OpenText(Path.Combine(folder, route));
        using var output = new StringWriter();
        using var engine = new PrologEngine { Input = input, Output = output };
        var hits = 0;
        var modules = new HashSet<string>();
        _ = new SourceDebugger(
            engine,
            (file, _) => modules.Add(Path.GetFileName(file)),
            (point, _) =>
            {
                if (point.Entry && point.Name == "greymere_adventure:handle_command/1")
                    hits++;
            }
        );
        Assert.True(engine.ConsultFile(Path.Combine(folder, "greymere_adventure.pl")).Success);
        Assert.Equal(RunResult.Success, engine.RunPendingGoals());
        Assert.Contains("*** YOU ARE VICTORIOUS ***", output.ToString());
        Assert.Contains("greymere_art.pl", modules);
        Assert.True(hits > 10);
    }
}
