using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Json.Nodes;
using DotProlog.Runtime;
using StreamJsonRpc;

namespace DotProlog.LanguageServer;

internal sealed class LanguageServer(
    PrologLanguageMode mode = PrologLanguageMode.Modern,
    ProjectConfiguration? project = null,
    Func<CancellationToken, Task<ProjectConfiguration>>? reloadProject = null,
    TimeSpan? debounce = null
)
{
    private AnalysisScheduler? _analysis;

    internal Task WaitForAnalysisAsync() => _analysis?.WaitForIdleAsync() ?? Task.CompletedTask;

    private readonly FileWatchRegistration _fileWatchRegistration = new();
    private bool _hierarchicalSymbols;
    private bool _markdownHover;
    private bool _completionSnippets;
    private bool _signatureLabelOffsets;
    private bool _inlayHintRefresh;
    private ReferenceLenses _lenses;
    private bool _codeLensRefresh;
    private bool _interactiveHints;
    private long _refreshId;
    private bool _definitionLinks;
    private bool _versionedEdits;
    private bool _quickFixes;
    private bool _initialized;
    private bool _shutdown;

    internal async Task<int> RunAsync(Stream input, Stream output, CancellationToken cancellationToken = default)
    {
        // A direct stream writer makes each awaited flush reach stdout before exit. The stream
        // overload uses a background pipe pump whose completion can outlive RunAsync.
        using var transport = new HeaderDelimitedMessageHandler(
            PipeWriter.Create(output, new StreamPipeWriterOptions(leaveOpen: true)),
            PipeReader.Create(Stream.Null),
            new LspMessageFormatter()
        );
        var reader = new LspMessageReader(input);
        await using var readerLifetime = reader.ConfigureAwait(false);
        var analysis = new AnalysisScheduler(
            mode,
            project,
            reloadProject,
            async (publications, log, type) =>
            {
                if (log is not null)
                    await LogAsync(type, log).ConfigureAwait(false);
                foreach (var publication in publications)
                    await PublishAsync(publication.Uri, publication.Version, publication.Diagnostics).ConfigureAwait(false);
            },
            debounce ?? TimeSpan.FromMilliseconds(150),
            project is null ? null : () => _inlayHintRefresh ? RefreshAsync("inlayHint") : ValueTask.CompletedTask,
            project is null ? null : () => RefreshAsync("codeLens")
        );
        await using var analysisLifetime = analysis.ConfigureAwait(false);
        _analysis = analysis;
        while (true)
        {
            LspMessage? message;
            try
            {
                message = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                await SendAsync(Error(null, -32700, "Parse error.")).ConfigureAwait(false);
                continue;
            }
            catch (InvalidDataException)
            {
                await SendAsync(Error(null, -32700, "Invalid or oversized LSP frame.")).ConfigureAwait(false);
                return 1;
            }
            if (message is null)
                return _shutdown ? 0 : 1;
            // Registration and hint refresh requests receive ordinary JSON-RPC responses.
            // Ignore unknown responses rather than replying and creating an error-response loop.
            if (
                message.Body is JsonObject response
                && !response.ContainsKey("method")
                && TryString(response["jsonrpc"], out var responseVersion)
                && responseVersion == "2.0"
                && ValidId(response["id"])
                && (response.ContainsKey("result") ^ response.ContainsKey("error"))
            )
            {
                var log = _fileWatchRegistration.Complete(response);
                if (log is not null && !_shutdown)
                    await SendAsync(log).ConfigureAwait(false);
                continue;
            }
            if (
                message.Body is not JsonObject body
                || !TryString(body["method"], out var method)
                || !TryString(body["jsonrpc"], out var version)
                || version != "2.0"
                || (body.ContainsKey("id") && !ValidId(body["id"]))
            )
            {
                await SendAsync(Error(null, -32600, "Invalid request.")).ConfigureAwait(false);
                continue;
            }
            var request = body.ContainsKey("id");
            var id = body["id"];
            if (method == "exit" && !request)
                return _shutdown ? 0 : 1;
            if (_shutdown)
            {
                if (request)
                    await SendAsync(Error(id, -32600, "Server has shut down.")).ConfigureAwait(false);
                continue;
            }
            if (!_initialized && method != "initialize")
            {
                if (request)
                    await SendAsync(Error(id, -32002, "Server not initialized.")).ConfigureAwait(false);
                continue;
            }
            try
            {
                switch (method)
                {
                    case "initialize" when request:
                        if (_initialized)
                        {
                            await SendAsync(Error(id, -32600, "Server already initialized.")).ConfigureAwait(false);
                            break;
                        }
                        var capabilities = RequireObject(RequireObject(body["params"])["capabilities"]);
                        _fileWatchRegistration.Configure(capabilities);
                        _interactiveHints =
                            capabilities["textDocument"] is JsonObject hintText && hintText["inlayHint"] is JsonObject;
                        _inlayHintRefresh = SupportsRefresh(capabilities, "inlayHint");
                        // Clients opt into each command they implement.
                        if (project is not null && body["params"]!["initializationOptions"] is JsonObject options)
                        {
                            if (Enabled(options["fieldReferenceCodeLens"]))
                                _lenses |= ReferenceLenses.Fields;
                            if (Enabled(options["predicateReferenceCodeLens"]))
                                _lenses |= ReferenceLenses.Predicates;
                            if (Enabled(options["recordReferenceCodeLens"]))
                                _lenses |= ReferenceLenses.Records;
                            if (Enabled(options["constructorReferenceCodeLens"]))
                                _lenses |= ReferenceLenses.Constructors;
                        }
                        _codeLensRefresh = SupportsRefresh(capabilities, "codeLens");
                        _versionedEdits =
                            capabilities["workspace"] is JsonObject editWorkspace
                            && editWorkspace["workspaceEdit"] is JsonObject editCapabilities
                            && editCapabilities["documentChanges"] is JsonValue documentChanges
                            && documentChanges.TryGetValue<bool>(out var supportsChanges)
                            && supportsChanges;
                        _quickFixes =
                            _versionedEdits
                            && capabilities["textDocument"] is JsonObject actionText
                            && actionText["codeAction"] is JsonObject actionSupport
                            && actionSupport["codeActionLiteralSupport"] is JsonObject literals
                            && literals["codeActionKind"] is JsonObject kinds
                            && kinds["valueSet"] is JsonArray values
                            && values.Any(item => TryString(item, out var kind) && kind is "quickfix" or "");
                        var prepareRename =
                            capabilities["textDocument"] is JsonObject renameText
                            && renameText["rename"] is JsonObject renameCapabilities
                            && renameCapabilities["prepareSupport"] is JsonValue prepareSupport
                            && prepareSupport.TryGetValue<bool>(out var supportsPrepare)
                            && supportsPrepare;
                        _completionSnippets =
                            capabilities["textDocument"] is JsonObject completionText
                            && completionText["completion"] is JsonObject completion
                            && completion["completionItem"] is JsonObject completionItem
                            && completionItem["snippetSupport"] is JsonValue snippetSupport
                            && snippetSupport.TryGetValue<bool>(out var snippets)
                            && snippets;
                        _signatureLabelOffsets =
                            capabilities["textDocument"] is JsonObject signatureText
                            && signatureText["signatureHelp"] is JsonObject signatureHelp
                            && signatureHelp["signatureInformation"] is JsonObject signatureInfo
                            && signatureInfo["parameterInformation"] is JsonObject parameterInfo
                            && parameterInfo["labelOffsetSupport"] is JsonValue offsetSupport
                            && offsetSupport.TryGetValue<bool>(out var labelOffsets)
                            && labelOffsets;
                        _definitionLinks =
                            capabilities["textDocument"] is JsonObject definitionText
                            && definitionText["definition"] is JsonObject definitionCapabilities
                            && definitionCapabilities["linkSupport"] is JsonValue linkSupport
                            && linkSupport.TryGetValue<bool>(out var links)
                            && links;
                        _hierarchicalSymbols =
                            capabilities["textDocument"] is JsonObject textCapabilities
                            && textCapabilities["documentSymbol"] is JsonObject symbolCapabilities
                            && symbolCapabilities["hierarchicalDocumentSymbolSupport"] is JsonValue support
                            && support.TryGetValue<bool>(out var supported)
                            && supported;
                        if (
                            capabilities["textDocument"] is JsonObject hoverText
                            && hoverText["hover"] is JsonObject hoverCapabilities
                            && hoverCapabilities["contentFormat"] is JsonArray formats
                        )
                        {
                            foreach (var format in formats)
                            {
                                if (TryString(format, out var kind) && kind is "markdown" or "plaintext")
                                {
                                    _markdownHover = kind == "markdown";
                                    break;
                                }
                            }
                        }
                        var serverCapabilities = new JsonObject
                        {
                            ["positionEncoding"] = "utf-16",
                            ["documentSymbolProvider"] = true,
                            ["hoverProvider"] = true,
                            ["inlayHintProvider"] = project is not null,
                            ["definitionProvider"] = true,
                            ["implementationProvider"] = project is not null,
                            ["referencesProvider"] = true,
                            ["codeActionProvider"] = _quickFixes
                                ? new JsonObject { ["codeActionKinds"] = new JsonArray("quickfix") }
                                : JsonValue.Create(false),
                            ["renameProvider"] =
                                _versionedEdits && prepareRename
                                    ? new JsonObject { ["prepareProvider"] = true }
                                    : JsonValue.Create(_versionedEdits),
                            ["completionProvider"] = new JsonObject
                            {
                                ["resolveProvider"] = false,
                                ["triggerCharacters"] = project is null ? new JsonArray(":") : new JsonArray(":", "(", ",", "["),
                            },
                            ["signatureHelpProvider"] = new JsonObject
                            {
                                ["triggerCharacters"] = new JsonArray("(", ","),
                                ["retriggerCharacters"] = new JsonArray(")", "]", "}"),
                            },
                            ["textDocumentSync"] = new JsonObject { ["openClose"] = true, ["change"] = 1 },
                        };
                        if (_lenses != ReferenceLenses.None)
                            serverCapabilities["codeLensProvider"] = new JsonObject { ["resolveProvider"] = false };
                        _initialized = true;
                        await SendAsync(
                                Result(
                                    id,
                                    new JsonObject
                                    {
                                        ["capabilities"] = serverCapabilities,
                                        ["serverInfo"] = new JsonObject { ["name"] = "DotProlog" },
                                    }
                                )
                            )
                            .ConfigureAwait(false);
                        break;
                    case "initialized" when !request:
                        await analysis.StartProjectAsync(_codeLensRefresh ? _lenses : ReferenceLenses.None).ConfigureAwait(false);
                        var registration = _fileWatchRegistration.CreateRequest();
                        if (registration is not null)
                            await SendAsync(registration).ConfigureAwait(false);
                        break;
                    case "workspace/didChangeWatchedFiles" when !request:
                        var fileChanges =
                            RequireObject(body["params"])["changes"] as JsonArray ?? throw new InvalidParametersException();
                        List<string> changedUris = [];
                        // Validate the entire batch before applying any changes.
                        foreach (var change in fileChanges)
                        {
                            var item = RequireObject(change);
                            var changedUri = RequireString(item["uri"]);
                            DocumentSnapshot.Key(changedUri);
                            if (RequireInteger(item["type"]) is < 1 or > 3)
                                throw new InvalidParametersException();
                            changedUris.Add(changedUri);
                        }
                        await analysis.DiskChangedAsync(changedUris).ConfigureAwait(false);
                        break;
                    case "textDocument/inlayHint" when request:
                    case "textDocument/codeAction" when request:
                        var rangeParams = RequireObject(body["params"]);
                        var rangeUri = RequireString(RequireObject(rangeParams["textDocument"])["uri"]);
                        DocumentSnapshot.Key(rangeUri);
                        var range = RequireObject(rangeParams["range"]);
                        var start = RequirePosition(range["start"]);
                        var end = RequirePosition(range["end"]);
                        if (start.CompareTo(end) > 0)
                            throw new InvalidParametersException();
                        Func<DocumentWorkspace, JsonNode?> readRange;
                        if (method == "textDocument/inlayHint")
                            readRange = workspace =>
                                workspace.InlayHints(
                                    rangeUri,
                                    start.Line,
                                    start.Character,
                                    end.Line,
                                    end.Character,
                                    _interactiveHints
                                );
                        else
                        {
                            var context = RequireObject(rangeParams["context"]);
                            if (context["diagnostics"] is not JsonArray)
                                throw new InvalidParametersException();
                            // Diagnostics supplied by the editor can be stale. Use only the current snapshot.
                            var enabled = _quickFixes && IncludesQuickFix(context);
                            readRange = workspace =>
                                enabled
                                    ? workspace.CodeActions(rangeUri, start.Line, start.Character, end.Line, end.Character)
                                    : new JsonArray();
                        }
                        await analysis
                            .RequestAsync(
                                new PendingAnalysisRequest(
                                    id!.ToJsonString(),
                                    readRange,
                                    (result, error) => ReplyAnalysisAsync(id, result, error),
                                    InvalidateOnChange: true
                                )
                            )
                            .ConfigureAwait(false);
                        break;
                    case "textDocument/codeLens" when request && _lenses != ReferenceLenses.None:
                    case "textDocument/documentSymbol" when request:
                        var lenses = method == "textDocument/codeLens";
                        var symbolUri = RequireString(RequireObject(RequireObject(body["params"])["textDocument"])["uri"]);
                        DocumentSnapshot.Key(symbolUri);
                        await analysis
                            .RequestAsync(
                                new PendingAnalysisRequest(
                                    id!.ToJsonString(),
                                    workspace =>
                                        lenses
                                            ? workspace.CodeLenses(symbolUri, _lenses)
                                            : workspace.Symbols(symbolUri, _hierarchicalSymbols),
                                    (symbols, error) => ReplyAnalysisAsync(id, symbols, error),
                                    InvalidateOnChange: lenses
                                )
                            )
                            .ConfigureAwait(false);
                        break;
                    case "dotprolog/clrMethods" when request:
                    case "dotprolog/prepareClrImport" when request:
                        var queryParams = RequireObject(body["params"]);
                        var origin = RequireString(RequireObject(queryParams["textDocument"])["uri"]);
                        DocumentSnapshot.Key(origin);
                        var query = RequireString(queryParams["query"]);
                        var selectedAssembly = queryParams["assembly"] is { } assemblyNode ? RequireString(assemblyNode) : "";
                        var selectedReturn = queryParams["returnType"] is { } returnNode ? RequireString(returnNode) : "";
                        var predicate = queryParams["predicate"] is { } predicateNode ? RequireString(predicateNode) : "";
                        var typeChoices = queryParams["types"] is JsonArray chosen ? chosen.Select(RequireString).ToArray() : [];
                        var build = Enabled(queryParams["build"]);
                        var framework = Enabled(queryParams["framework"]);
                        await analysis
                            .RequestAsync(
                                new PendingAnalysisRequest(
                                    id!.ToJsonString(),
                                    workspace =>
                                        workspace.ClrMethods(
                                            origin,
                                            query,
                                            build,
                                            framework,
                                            method == "dotprolog/prepareClrImport",
                                            selectedAssembly,
                                            selectedReturn,
                                            predicate,
                                            typeChoices
                                        ),
                                    (result, error) => ReplyAnalysisAsync(id, result, error),
                                    InvalidateOnChange: true,
                                    ReplyError: (code, message) => SendAsync(Error(id, code, message)).AsTask()
                                )
                            )
                            .ConfigureAwait(false);
                        break;
                    case "textDocument/prepareRename" when request:
                    case "textDocument/rename" when request:
                    case "textDocument/references" when request:
                    case "textDocument/implementation" when request:
                    case "textDocument/definition" when request:
                    case "textDocument/completion" when request:
                    case "textDocument/signatureHelp" when request:
                    case "textDocument/hover" when request:
                        var positionParameters = RequireObject(body["params"]);
                        var positionUri = RequireString(RequireObject(positionParameters["textDocument"])["uri"]);
                        DocumentSnapshot.Key(positionUri);
                        var (line, character) = RequirePosition(positionParameters["position"]);
                        var argumentTrigger =
                            method == "textDocument/completion"
                            && positionParameters["context"] is JsonObject completionContext
                            && TryString(completionContext["triggerCharacter"], out var trigger)
                            && trigger is "(" or "," or "[";
                        var newName = method == "textDocument/rename" ? RequireString(positionParameters["newName"]) : null;
                        if (method is "textDocument/rename" or "textDocument/prepareRename" && !_versionedEdits)
                        {
                            await SendAsync(Error(id, -32803, "Rename requires workspace.workspaceEdit.documentChanges support."))
                                .ConfigureAwait(false);
                            break;
                        }
                        var includeDeclaration = false;
                        if (method == "textDocument/references")
                        {
                            var declaration = RequireObject(positionParameters["context"])["includeDeclaration"];
                            if (declaration is not JsonValue value || !value.TryGetValue(out includeDeclaration))
                                throw new InvalidParametersException();
                        }
                        await analysis
                            .RequestAsync(
                                new PendingAnalysisRequest(
                                    id!.ToJsonString(),
                                    workspace =>
                                        method switch
                                        {
                                            "textDocument/prepareRename" => workspace.PrepareRename(positionUri, line, character),
                                            "textDocument/rename" => workspace.Rename(positionUri, line, character, newName!),
                                            "textDocument/references" => workspace.References(
                                                positionUri,
                                                line,
                                                character,
                                                includeDeclaration
                                            ),
                                            "textDocument/implementation" => workspace.Implementation(
                                                positionUri,
                                                line,
                                                character
                                            ),
                                            "textDocument/definition" => workspace.Definition(
                                                positionUri,
                                                line,
                                                character,
                                                _definitionLinks
                                            ),
                                            "textDocument/signatureHelp" => workspace.SignatureHelp(
                                                positionUri,
                                                line,
                                                character,
                                                _signatureLabelOffsets
                                            ),
                                            "textDocument/completion" => workspace.Completion(
                                                positionUri,
                                                line,
                                                character,
                                                _completionSnippets,
                                                argumentTrigger
                                            ),
                                            _ => workspace.Hover(positionUri, line, character, _markdownHover),
                                        },
                                    (result, error) => ReplyAnalysisAsync(id, result, error),
                                    InvalidateOnChange: true,
                                    ReplyError: (code, message) => SendAsync(Error(id, code, message)).AsTask()
                                )
                            )
                            .ConfigureAwait(false);
                        break;
                    case "$/cancelRequest" when !request:
                        var cancelledId = RequireObject(body["params"])["id"];
                        if (!ValidId(cancelledId))
                            throw new InvalidParametersException();
                        await analysis.CancelRequestAsync(cancelledId!.ToJsonString()).ConfigureAwait(false);
                        break;
                    case "shutdown" when request:
                        _shutdown = true;
                        await analysis.StopAsync().ConfigureAwait(false);
                        await SendAsync(Result(id, null)).ConfigureAwait(false);
                        break;
                    case "textDocument/didOpen" when !request:
                    case "textDocument/didChange" when !request:
                    case "textDocument/didClose" when !request:
                        var parameters = RequireObject(body["params"]);
                        var document = RequireObject(parameters["textDocument"]);
                        var uri = RequireString(document["uri"]);
                        if (!Uri.TryCreate(uri, UriKind.Absolute, out _))
                            throw new InvalidParametersException();
                        if (method == "textDocument/didClose")
                        {
                            await analysis.CloseAsync(uri).ConfigureAwait(false);
                            break;
                        }
                        var documentVersion = RequireInteger(document["version"]);
                        string text;
                        if (method == "textDocument/didOpen")
                            text = RequireString(document["text"]);
                        else
                        {
                            var changes = parameters["contentChanges"] as JsonArray ?? throw new InvalidParametersException();
                            if (changes.Count == 0)
                            {
                                await analysis.UpdateVersionAsync(uri, documentVersion).ConfigureAwait(false);
                                break;
                            }
                            if (changes.Any(change => change is not JsonObject item || item.ContainsKey("range")))
                                throw new InvalidParametersException();
                            text = RequireString(changes[^1]!["text"]);
                        }
                        await analysis
                            .UpdateAsync(new DocumentSnapshot(uri, text, documentVersion), method == "textDocument/didChange")
                            .ConfigureAwait(false);
                        break;
                    default:
                        if (request)
                            await SendAsync(Error(id, -32601, "Method not found.")).ConfigureAwait(false);
                        break;
                }
            }
            catch (InvalidParametersException)
            {
                if (request)
                    await SendAsync(Error(id, -32602, "Invalid parameters.")).ConfigureAwait(false);
            }
        }

        async Task ReplyAnalysisAsync(JsonNode? id, JsonNode? symbols, int? error)
        {
            await SendAsync(
                    error is { } code
                        ? Error(
                            id,
                            code,
                            code == -32801 ? "Content modified; retry the request."
                                : code == -32800 ? "Request cancelled."
                                : code == -32600 ? "Duplicate request id."
                                : "Analysis failed."
                        )
                        : Result(id, symbols)
                )
                .ConfigureAwait(false);
        }

        ValueTask LogAsync(int type, string message) =>
            SendAsync(
                new JsonObject
                {
                    ["jsonrpc"] = "2.0",
                    ["method"] = "window/logMessage",
                    ["params"] = new JsonObject { ["type"] = type, ["message"] = message },
                }
            );

        ValueTask SendAsync(JsonObject body) => transport.WriteAsync(new LspMessage(body), cancellationToken);

        static bool Enabled(JsonNode? value) => value is JsonValue flag && flag.TryGetValue<bool>(out var enabled) && enabled;

        static bool SupportsRefresh(JsonObject capabilities, string feature) =>
            capabilities["workspace"] is JsonObject workspace
            && workspace[feature] is JsonObject options
            && Enabled(options["refreshSupport"]);

        ValueTask RefreshAsync(string feature) =>
            SendAsync(
                new JsonObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = $"dotprolog/{feature}/{++_refreshId}",
                    ["method"] = $"workspace/{feature}/refresh",
                }
            );

        ValueTask PublishAsync(string uri, int? version, JsonArray diagnostics)
        {
            var parameters = new JsonObject { ["uri"] = uri, ["diagnostics"] = diagnostics };
            if (version is not null)
                parameters["version"] = version.Value;
            return SendAsync(
                new JsonObject
                {
                    ["jsonrpc"] = "2.0",
                    ["method"] = "textDocument/publishDiagnostics",
                    ["params"] = parameters,
                }
            );
        }
    }

    private static JsonObject RequireObject(JsonNode? node) => node as JsonObject ?? throw new InvalidParametersException();

    private static string RequireString(JsonNode? node) =>
        TryString(node, out var value) ? value : throw new InvalidParametersException();

    private static (int Line, int Character) RequirePosition(JsonNode? node)
    {
        var position = RequireObject(node);
        var line = RequireInteger(position["line"]);
        var character = RequireInteger(position["character"]);
        if (line < 0 || character < 0)
            throw new InvalidParametersException();
        return (line, character);
    }

    private static bool IncludesQuickFix(JsonObject context)
    {
        if (!context.ContainsKey("only"))
            return true;
        var kinds = context["only"] as JsonArray ?? throw new InvalidParametersException();
        var include = false;
        foreach (var kind in kinds)
            include |= RequireString(kind) is "quickfix" or "";
        return include;
    }

    private static int RequireInteger(JsonNode? node) =>
        node is JsonValue json && json.TryGetValue<int>(out var value) ? value : throw new InvalidParametersException();

    private static bool TryString(JsonNode? node, out string value)
    {
        value = string.Empty;
        return node is JsonValue json && json.TryGetValue(out value!);
    }

    private static bool ValidId(JsonNode? node) =>
        node is JsonValue value && (value.TryGetValue<string>(out _) || value.TryGetValue<long>(out _));

    private static JsonObject Result(JsonNode? id, JsonNode? result) =>
        new()
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id?.DeepClone(),
            ["result"] = result,
        };

    private static JsonObject Error(JsonNode? id, int code, string message) =>
        new()
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id?.DeepClone(),
            ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
        };
}
