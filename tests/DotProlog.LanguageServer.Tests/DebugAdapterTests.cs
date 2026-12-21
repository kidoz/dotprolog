using System.IO.Pipelines;
using System.Text;
using System.Text.Json.Nodes;
using DotProlog.Compiler;

namespace DotProlog.LanguageServer.Tests;

public sealed class DebugAdapterTests
{
    [Theory]
    [InlineData("main :- writeln('héllo').", true, "output", 0)]
    [InlineData("main :- halt(7).", true, "exited", 7)]
    [InlineData("main :- writeln(waiting), read(_).", false, "output", 130)]
    [InlineData("main :- writeln(waiting), read(_).", false, "stopped", 130)]
    [InlineData("broken(.", false, "output", 65)]
    public async Task FramedLaunchHandlesRunFailuresAndInterrupts(string clause, bool noDebug, string first, int expected)
    {
        var directory = Directory.CreateTempSubdirectory("debug session ");
        var path = Path.Combine(directory.FullName, "entry.pl");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var token = timeout.Token;
        await File.WriteAllTextAsync(path, ":- initialization(main).\n" + clause, token);
        var incoming = new Pipe();
        var outgoing = new Pipe();
        using var input = incoming.Reader.AsStream();
        using var write = incoming.Writer.AsStream();
        using var read = outgoing.Reader.AsStream();
        using var adapter = new DebugAdapter(outgoing.Writer.AsStream()) { RunSource = SourceRunner.Run };
        await using var messages = new LspMessageReader(read);
        var sequence = 0;
        var exchange = ExchangeAsync();
        try
        {
            Assert.Equal(0, await adapter.RunAsync(input));
            await exchange;
        }
        finally
        {
            directory.Delete(recursive: true);
        }

        async Task ExchangeAsync()
        {
            try
            {
                await Send("initialize");
                await Receive("initialize");
                await Send(
                    "launch",
                    new JsonObject
                    {
                        ["program"] = path,
                        ["noDebug"] = noDebug,
                        ["stopOnEntry"] = noDebug || first == "stopped",
                    }
                );
                await Receive("launch");
                await Receive("initialized");
                await Send("configurationDone");
                await Receive("configurationDone");
                var body = await Receive(first);
                if (first == "stopped")
                    Assert.Equal("entry", body["reason"]!.GetValue<string>());
                if (expected == 0)
                    Assert.Equal("héllo", body["output"]!.GetValue<string>().Trim());
                if (expected == 65)
                    Assert.Equal("stderr", body["category"]!.GetValue<string>());
                if (expected == 130)
                {
                    await Send("terminate");
                    await Receive("terminate");
                }
                if (first != "exited")
                {
                    do
                    {
                        body = await Receive(expected == 65 ? null : "exited");
                    } while (body.ContainsKey("output"));
                }
                Assert.Equal(expected, body["exitCode"]!.GetValue<int>());
                await Receive("terminated");
                if (expected != 130)
                {
                    await Send("disconnect");
                    await Receive("disconnect");
                }
            }
            finally
            {
                await write.DisposeAsync();
            }
        }

        async Task Send(string command, JsonObject? args = null)
        {
            var request = new JsonObject
            {
                ["type"] = "request",
                ["seq"] = ++sequence,
                ["command"] = command,
                ["arguments"] = args,
            };
            var bytes = Encoding.UTF8.GetBytes(request.ToJsonString());
            await write.WriteAsync(Encoding.ASCII.GetBytes($"Content-Length: {bytes.Length}\r\n\r\n"), token);
            await write.WriteAsync(bytes, token);
        }

        async Task<JsonObject> Receive(string? name)
        {
            var message = (await messages.ReadAsync(token))!.Body!;
            if (name is not null)
                Assert.Equal(name, (message["event"] ?? message["command"])!.GetValue<string>());
            if (message["type"]!.GetValue<string>() == "response")
            {
                Assert.True(message["success"]!.GetValue<bool>());
                Assert.Equal(sequence, message["request_seq"]!.GetValue<int>());
            }
            return message["body"]!.AsObject();
        }
    }
}
