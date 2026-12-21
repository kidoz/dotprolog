import assert from "node:assert/strict";
import * as fs from "node:fs/promises";
import * as path from "node:path";
import * as vscode from "vscode";

const folder = process.env.DOTPROLOG_TEST_WORKSPACE!;
let ready: () => Promise<void>;
let serverPid: () => number | undefined;

async function eventually<T>(
    read: () => T | PromiseLike<T>,
    accept: (value: T) => boolean,
): Promise<T> {
    const end = Date.now() + 35000;
    while (Date.now() < end) {
        const value = await read();
        if (accept(value)) {
            return value;
        }
        await new Promise((resolve) => setTimeout(resolve, 100));
    }
    const diagnostics = vscode.languages
        .getDiagnostics()
        .map(([uri, items]) => ({
            uri: uri.toString(),
            diagnostics: items.map((item) => ({
                code: item.code,
                severity: item.severity,
                message: item.message,
            })),
        }));
    throw new Error(
        `Timed out waiting for editor state. Published diagnostics: ${JSON.stringify(diagnostics)}`,
    );
}

const samePath = (left: string, right: string) =>
    process.platform === "win32"
        ? left.toLowerCase() === right.toLowerCase()
        : left === right;

async function document(name: string, text: string) {
    const uri = vscode.Uri.file(path.join(folder, name));
    await fs.writeFile(uri.fsPath, text);
    const doc = await vscode.workspace.openTextDocument(uri);
    await vscode.window.showTextDocument(doc);
    assert.equal(doc.languageId, "dotprolog");
    return doc;
}

async function replace(doc: vscode.TextDocument, text: string) {
    const edit = new vscode.WorkspaceEdit();
    edit.replace(
        doc.uri,
        new vscode.Range(
            doc.positionAt(0),
            doc.positionAt(doc.getText().length),
        ),
        text,
    );
    assert.ok(await vscode.workspace.applyEdit(edit));
}

suite("DotProlog in VS Code", () => {
    suiteSetup(async () => {
        const extension = vscode.extensions.getExtension("kidoz.dotprolog");
        assert.ok(extension);
        const api = await extension.activate();
        ready = api.ready;
        serverPid = api.serverPid;
        await ready();
    });

    teardown(async () => {
        for (const doc of vscode.workspace.textDocuments.filter(
            (doc) => doc.isDirty && doc.uri.scheme === "file",
        )) {
            await vscode.window.showTextDocument(doc);
            await vscode.commands.executeCommand(
                "workbench.action.files.revert",
            );
        }
        await vscode.commands.executeCommand(
            "workbench.action.closeAllEditors",
        );
    });

    test("Direct IL preserves clause bindings and returns through a compiled choice point", async () => {
        const doc = await document(
            "compiled test.pl",
            [
                ":- initialization(main).",
                "main :- pick(X), report(X), X == b.",
                "pick(a).",
                "pick(b).",
                "report(Value) :- writeln(Value).",
            ].join("\n"),
        );
        const bp = new vscode.SourceBreakpoint(
            new vscode.Location(doc.uri, new vscode.Position(4, 0)),
        );
        let stops = 0,
            exit: number | undefined,
            output = "";
        const tracker = vscode.debug.registerDebugAdapterTrackerFactory(
            "dotprolog",
            {
                createDebugAdapterTracker() {
                    return {
                        onDidSendMessage(message) {
                            if (message.event === "stopped") stops++;
                            if (message.event === "exited")
                                exit = message.body.exitCode;
                            if (message.event === "output")
                                output += message.body.output;
                        },
                    };
                },
            },
        );
        vscode.debug.addBreakpoints([bp]);
        try {
            assert.ok(
                await vscode.commands.executeCommand("dotprolog.debug.il"),
            );
            for (const [index, answer] of ["a", "b"].entries()) {
                await eventually(
                    () => stops,
                    (n) => n === index + 1,
                );
                const session = vscode.debug.activeDebugSession!;
                assert.equal(session.configuration.target, "il");
                const { stackFrames } = await session.customRequest(
                    "stackTrace",
                    { threadId: 1 },
                );
                assert.equal(stackFrames[0].name, "report/1");
                assert.equal(stackFrames[1].name, "main/0");
                for (const [frame, variable] of ["Value", "X"].entries()) {
                    const { result } = await session.customRequest("evaluate", {
                        frameId: stackFrames[frame].id,
                        expression: variable,
                        context: "watch",
                    });
                    assert.equal(result, answer);
                }
                await session.customRequest("continue", { threadId: 1 });
            }
            await eventually(
                () => exit,
                (value) => value !== undefined,
            );
            assert.equal(exit, 0);
            assert.match(output, /a\s+b/);
            await eventually(
                () => vscode.debug.activeDebugSession,
                (value) => !value,
            );
            // VS Code 1.91 refreshes the Variables tree 400 ms after a frame
            // change. Let it clear the old scopes before the next test starts F5.
            if (vscode.version.startsWith("1.91."))
                await new Promise((resolve) => setTimeout(resolve, 500));
        } finally {
            tracker.dispose();
            vscode.debug.removeBreakpoints([bp]);
            if (vscode.debug.activeDebugSession)
                await vscode.debug.stopDebugging(
                    vscode.debug.activeDebugSession,
                );
        }
    });

    test("F5 resolves the active file and exposes caller variables, stepping and interactive input", async () => {
        const doc = await document(
            "debug session.pl",
            [
                ":- initialization(main).",
                "main :-",
                "    X = hello,",
                "    speak(X),",
                "    read(Y),",
                "    writeln(Y).",
                "speak(Message) :-",
                "    writeln(Message).",
            ].join("\n"),
        );
        const bp = new vscode.SourceBreakpoint(
            new vscode.Location(doc.uri, new vscode.Position(3, 0)),
        );
        const stops: string[] = [];
        let output = "";
        let exit: number | undefined;
        const tracker = vscode.debug.registerDebugAdapterTrackerFactory(
            "dotprolog",
            {
                createDebugAdapterTracker() {
                    return {
                        onDidSendMessage(message) {
                            if (message.event === "stopped")
                                stops.push(message.body.reason);
                            if (message.event === "output")
                                output += message.body.output;
                            if (message.event === "exited")
                                exit = message.body.exitCode;
                        },
                    };
                },
            },
        );
        vscode.debug.addBreakpoints([bp]);
        try {
            await vscode.commands.executeCommand(
                "workbench.action.debug.start",
            );
            await eventually(
                () => stops.length,
                (count) => count === 1,
            );
            const session = (await eventually(
                () => vscode.debug.activeDebugSession,
                (value) => value?.type === "dotprolog",
            ))!;
            assert.equal(session.type, "dotprolog");
            assert.equal(stops[0], "breakpoint");
            const stack = async () =>
                (await session.customRequest("stackTrace", { threadId: 1 }))
                    .stackFrames;
            const initial = await stack();
            assert.equal(initial[0].line, 4);
            assert.equal(initial[0].name, "main/0");
            const step = async (command: string) => {
                const before = stops.length;
                await session.customRequest(command, { threadId: 1 });
                await eventually(
                    () => stops.length,
                    (n) => n > before,
                );
                return stack();
            };
            const inside = await step("stepIn");
            assert.equal(inside[0].name, "speak/1");
            assert.equal(inside[1].name, "main/0");
            const { scopes } = await session.customRequest("scopes", {
                frameId: inside[0].id,
            });
            const { variables } = await session.customRequest("variables", {
                variablesReference: scopes[0].variablesReference,
            });
            assert.equal(variables[0].name, "Message");
            assert.equal(variables[0].value, "hello");
            assert.equal(
                (
                    await session.customRequest("evaluate", {
                        context: "watch",
                        frameId: inside[1].id,
                        expression: "X",
                    })
                ).result,
                "hello",
            );
            assert.equal((await step("next"))[0].line, 8);
            assert.equal((await step("stepOut"))[0].line, 5);
            await session.customRequest("continue", { threadId: 1 });
            await session.customRequest("evaluate", {
                context: "repl",
                expression: "goodbye.",
            });
            await eventually(
                () => exit,
                (value) => value !== undefined,
            );
            assert.equal(exit, 0);
            assert.match(output, /hello\s+goodbye/);
            // After exited, VS Code still needs to finish the disconnect handshake
            // before removing breakpoints or starting another session.
            await eventually(
                () => vscode.debug.activeDebugSession,
                (value) => value?.id !== session.id,
            );
        } finally {
            tracker.dispose();
            vscode.debug.removeBreakpoints([bp]);
            if (
                exit === undefined &&
                vscode.debug.activeDebugSession?.type === "dotprolog"
            )
                await vscode.debug.stopDebugging(
                    vscode.debug.activeDebugSession,
                );
        }
    });

    test("F5 from a helper launches the project and accepts terminal input", async () => {
        const project = path.join(folder, "launch.dplproj");
        const entry = path.join(folder, "start.pl");
        await fs.writeFile(
            entry,
            ":- initialization(main).\nmain :- writeln(ready), read(X), echo(X).",
        );
        await fs.writeFile(
            project,
            '<Project><PropertyGroup><DotPrologLanguageMode>modern</DotPrologLanguageMode></PropertyGroup><ItemGroup><PrologCompile Include="start.pl"/><PrologCompile Include="helper.pl"/></ItemGroup></Project>',
        );
        let output = "",
            exit: number | undefined;
        const tracker = vscode.debug.registerDebugAdapterTrackerFactory(
            "dotprolog",
            {
                createDebugAdapterTracker() {
                    return {
                        onDidSendMessage(message) {
                            if (message.event === "output")
                                output += message.body.output;
                            if (message.event === "exited")
                                exit = message.body.exitCode;
                        },
                    };
                },
            },
        );
        try {
            await document("helper.pl", "echo(X) :- writeln(X).");
            await vscode.commands.executeCommand(
                "workbench.action.debug.start",
            );
            await eventually(
                () => output,
                (text) => text.includes("ready"),
            );
            const session = vscode.debug.activeDebugSession!;
            assert.ok(
                samePath(session.configuration.project, project),
                `${session.configuration.project} should match ${project}`,
            );
            const terminal = await eventually(
                () =>
                    vscode.window.terminals.find(
                        (t) => t.name === session.name,
                    ),
                Boolean,
            );
            terminal!.sendText("héllo.");
            await eventually(
                () => exit,
                (value) => value !== undefined,
            );
            assert.equal(exit, 0);
            assert.match(output, /héllo/);
            await eventually(
                () => vscode.debug.activeDebugSession,
                (value) => !value,
            );
            const tasks = await vscode.tasks.fetchTasks({ type: "dotprolog" });
            const projectTasks = tasks.filter((t) =>
                samePath(t.definition.file, project),
            );
            for (const task of projectTasks) {
                assert.ok(task.execution instanceof vscode.ProcessExecution);
                assert.ok(path.isAbsolute(task.execution.process));
            }
            assert.deepEqual(
                projectTasks.map((t) => t.definition.action).sort(),
                ["build", "clean", "rebuild", "restore"],
            );
        } finally {
            tracker.dispose();
            await fs.unlink(project);
            if (vscode.debug.activeDebugSession)
                await vscode.debug.stopDebugging(
                    vscode.debug.activeDebugSession,
                );
        }
    });

    test("Conditional predicate stops expose choices, list tails, logpoints, retries and uncaught exceptions", async () => {
        const doc = await document(
            "ports.pl",
            [
                ":- dynamic state/1.",
                "state(ready).",
                ":- initialization(main).",
                "main :- pick(X), report(X, foo([a,b|X], X)), X == 2, throw(oops).",
                "pick(1).",
                "pick(2).",
                "report(N, T) :-",
                "    nonvar(T),",
                "    nonvar(N).",
            ].join("\n"),
        );
        const stops: string[] = [];
        let output = "";
        const tracker = vscode.debug.registerDebugAdapterTrackerFactory(
            "dotprolog",
            {
                createDebugAdapterTracker() {
                    return {
                        onDidSendMessage(message) {
                            if (message.event === "output")
                                output += message.body.output;
                            if (message.event === "stopped")
                                stops.push(message.body.reason);
                        },
                    };
                },
            },
        );
        const loc = (line: number) =>
            new vscode.Location(doc.uri, new vscode.Position(line - 1, 0));
        const points = [
            new vscode.FunctionBreakpoint("report/2", true, "N == 1"),
            new vscode.SourceBreakpoint(loc(8), true, "N >= 2", "2"),
            new vscode.SourceBreakpoint(
                loc(9),
                true,
                undefined,
                undefined,
                "N={N}",
            ),
        ];
        vscode.debug.addBreakpoints(points);
        try {
            assert.ok(
                await vscode.debug.startDebugging(
                    vscode.workspace.workspaceFolders![0],
                    {
                        name: "Ports",
                        type: "dotprolog",
                        request: "launch",
                        program: doc.fileName,
                        breakOnException: true,
                        traceBacktracking: true,
                    },
                ),
            );
            const session = (await eventually(
                () => vscode.debug.activeDebugSession,
                (value) => value?.name === "Ports",
            ))!;
            await eventually(
                () => stops.length,
                (n) => n === 1,
            );
            const step = async (command: string) => {
                const n = stops.length;
                await session.customRequest(command, { threadId: 1 });
                await eventually(
                    () => stops.length,
                    (count) => count > n,
                );
            };
            const scopes = async () => {
                const { stackFrames } = await session.customRequest(
                    "stackTrace",
                    { threadId: 1 },
                );
                return (
                    await session.customRequest("scopes", {
                        frameId: stackFrames[0].id,
                    })
                ).scopes;
            };
            const vars = async (ref: { variablesReference: number }) =>
                (
                    await session.customRequest("variables", {
                        variablesReference: ref.variablesReference,
                    })
                ).variables;
            const first = await scopes();
            assert.ok((await vars(first[1])).length);
            assert.equal((await vars(first[2]))[0].value, "state(ready)");
            await step("nextSolution");
            await step("nextRedo");
            await step("continue");
            const variables = await vars((await scopes())[0]);
            const args = await vars(variables[1]);
            assert.deepEqual(
                (await vars(args[0])).map((v: { value: string }) => v.value),
                ["a", "b", "2"],
            );
            await step("continue");
            assert.match(
                (await session.customRequest("exceptionInfo", { threadId: 1 }))
                    .description,
                /oops/,
            );
            assert.deepEqual(stops, [
                "function breakpoint",
                "step",
                "step",
                "breakpoint",
                "exception",
            ]);
            assert.match(output, /N=1[\s\S]*Redo[\s\S]*N=2/);
            await session.customRequest("continue", { threadId: 1 });
            await eventually(
                () => vscode.debug.activeDebugSession,
                (value) => !value,
            );
        } finally {
            tracker.dispose();
            vscode.debug.removeBreakpoints(points);
            if (vscode.debug.activeDebugSession)
                await vscode.debug.stopDebugging(
                    vscode.debug.activeDebugSession,
                );
        }
    });

    test("Selected and cursor goals execute in a shared REPL without starting initialization", async () => {
        const doc = await document(
            "prompt.pl",
            [
                ":- initialization(halt(17)).",
                ":- dynamic saved/1.",
                "setup :- assertz(saved(ok)).",
                "finish :- saved(ok), open('repl.txt', write, S), write(S, ok), close(S).",
                "example :- fail, finish.",
            ].join("\n"),
        );
        const editor = vscode.window.activeTextEditor!;
        editor.selection = new vscode.Selection(
            2,
            9,
            2,
            doc.lineAt(2).text.length,
        );
        await vscode.commands.executeCommand("dotprolog.querySelection");
        const terminal = await eventually(
            () =>
                vscode.window.terminals.find(
                    (t) => t.name === "DotProlog REPL",
                ),
            Boolean,
        );
        try {
            editor.selection = new vscode.Selection(4, 19, 4, 19);
            await vscode.commands.executeCommand("dotprolog.queryLine");
            await eventually(
                () =>
                    fs
                        .readFile(path.join(folder, "repl.txt"), "utf8")
                        .catch(() => ""),
                (text) => text === "ok",
            );
        } finally {
            terminal!.dispose();
        }
    });

    test("Test Explorer lenses run, debug and cover zero-arity predicates", async () => {
        const doc = await document(
            "checks.pl",
            "% test_comment.\ntest_yes :- answer(42).\nanswer(42).\ntest_no :- fail.\ntest_arg(_).",
        );
        const lenses = await eventually(
            () =>
                vscode.commands.executeCommand<vscode.CodeLens[]>(
                    "vscode.executeCodeLensProvider",
                    doc.uri,
                ),
            (items) =>
                items?.some((item) => item.command?.title === "Run Test"),
        );
        assert.equal(
            lenses.filter((item) => item.command?.title === "Run Test").length,
            2,
        );
        const codes: number[] = [];
        let covered = false;
        const tracker = vscode.debug.registerDebugAdapterTrackerFactory(
            "dotprolog",
            {
                createDebugAdapterTracker() {
                    return {
                        onDidSendMessage(message) {
                            if (message.event === "exited")
                                codes.push(message.body.exitCode);
                            if (message.event === "dotprolog/coverage")
                                covered = message.body.lines.some(
                                    (item: { line: number; hit: boolean }) =>
                                        item.line === 3 && item.hit,
                                );
                        },
                    };
                },
            },
        );
        try {
            for (const [id, index] of [
                ["test_yes/0", 0],
                ["test_no/0", 0],
                ["test_yes/0", 1],
                ["test_yes/0", 2],
            ]) {
                await vscode.commands.executeCommand(
                    "dotprolog.runTest",
                    doc.uri.toString(),
                    id,
                    index,
                );
                await eventually(
                    () => vscode.debug.activeDebugSession,
                    (value) => !value,
                );
            }
            assert.deepEqual(codes, [0, 66, 0, 0]);
            assert.ok(covered);
        } finally {
            tracker.dispose();
        }
    });

    test("Run File and Run Project create working terminal processes", async () => {
        await document("terminal file.pl", ":- initialization(writeln(ok)).\n");
        const project = path.join(folder, "terminal project.dplproj");
        // Use the real .dplproj language target selection with a tiny pre-generated entry point.
        await fs.copyFile(
            path.resolve(__dirname, "../../../DotProlog.Sdk/Sdk/Sdk.props"),
            path.join(folder, "Sdk.props"),
        );
        await fs.writeFile(
            project,
            '<Project Sdk="Microsoft.NET.Sdk"><Import Project="Sdk.props" /><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><EnableDefaultItems>false</EnableDefaultItems></PropertyGroup><ItemGroup><Compile Include="Program.cs" /></ItemGroup></Project>',
        );
        await fs.writeFile(
            path.join(folder, "Program.cs"),
            "System.Console.WriteLine(123);",
        );
        const codes: (number | undefined)[] = [];
        const listener = vscode.tasks.onDidEndTaskProcess((event) => {
            if (event.execution.task.source === "DotProlog")
                codes.push(event.exitCode);
        });
        try {
            for (const command of [
                "dotprolog.runFile",
                "dotprolog.runProject",
            ]) {
                const before = codes.length;
                await vscode.commands.executeCommand(command);
                await eventually(
                    () => codes.length,
                    (n) => n > before,
                );
                assert.equal(codes[before], 0, command);
            }
        } finally {
            listener.dispose();
            await fs.rm(project);
        }
    });

    test("unsaved diagnostics update and clear without changing disk", async () => {
        const original = "valid(a).\n";
        const doc = await document("diagnostics.pl", original);
        await replace(doc, "broken(.\n");
        await eventually(
            () => vscode.languages.getDiagnostics(doc.uri),
            (diagnostics) =>
                diagnostics.some(
                    (diagnostic) =>
                        diagnostic.severity ===
                            vscode.DiagnosticSeverity.Error &&
                        String(diagnostic.code).startsWith("DPL0"),
                ),
        );
        assert.equal(await fs.readFile(doc.uri.fsPath, "utf8"), original);
        await replace(doc, original);
        await eventually(
            () => vscode.languages.getDiagnostics(doc.uri),
            (diagnostics) =>
                !diagnostics.some(
                    (diagnostic) =>
                        diagnostic.severity === vscode.DiagnosticSeverity.Error,
                ),
        );
    });

    test("builtin hover, outline, completion, definitions, references and rename use editor providers", async () => {
        const doc = await document(
            "navigation.pl",
            "item(a).\nrun :- item(a), member(a, [a]).\n",
        );
        const hover = await eventually(
            () =>
                vscode.commands.executeCommand<vscode.Hover[]>(
                    "vscode.executeHoverProvider",
                    doc.uri,
                    new vscode.Position(1, 18),
                ),
            (result) => !!result?.length,
        );
        assert.match(
            hover
                .flatMap((item) =>
                    item.contents.map((content) =>
                        typeof content === "string" ? content : content.value,
                    ),
                )
                .join("\n"),
            /member/,
        );
        const symbols = await vscode.commands.executeCommand<
            vscode.DocumentSymbol[]
        >("vscode.executeDocumentSymbolProvider", doc.uri);
        assert.ok(symbols.some((symbol) => symbol.name.includes("item/1")));
        const definitions = await vscode.commands.executeCommand<
            Array<vscode.Location | vscode.LocationLink>
        >(
            "vscode.executeDefinitionProvider",
            doc.uri,
            new vscode.Position(1, 8),
        );
        assert.ok(definitions.length > 0);
        const references = await vscode.commands.executeCommand<
            vscode.Location[]
        >(
            "vscode.executeReferenceProvider",
            doc.uri,
            new vscode.Position(0, 1),
        );
        assert.ok(references.length >= 1);
        const edits =
            await vscode.commands.executeCommand<vscode.WorkspaceEdit>(
                "vscode.executeDocumentRenameProvider",
                doc.uri,
                new vscode.Position(0, 1),
                "entry",
            );
        assert.ok(edits.size > 0);
        assert.ok(await vscode.workspace.applyEdit(edits));
        assert.match(doc.getText(), /^entry\(a\)\.\nrun :- entry\(a\)/);
        await replace(doc, "item(a).\nrun :- ite");
        const completions = await eventually(
            () =>
                vscode.commands.executeCommand<vscode.CompletionList>(
                    "vscode.executeCompletionItemProvider",
                    doc.uri,
                    new vscode.Position(1, 10),
                ),
            (result) =>
                !!result?.items.some((item) =>
                    JSON.stringify(item.label).includes("item"),
                ),
        );
        assert.ok(completions.items.length);
    });

    test("client file watchers refresh includes with arbitrary extensions", async () => {
        const include = path.join(folder, "included.source");
        await fs.writeFile(include, "included(ok).\n");
        const doc = await document(
            "includes.pl",
            ":- include('included.source').\nrun :- included(ok).\n",
        );
        await eventually(
            () =>
                vscode.commands.executeCommand<vscode.DocumentSymbol[]>(
                    "vscode.executeDocumentSymbolProvider",
                    doc.uri,
                ),
            (result) => !!result?.length,
        );
        await fs.writeFile(include, "included(.\n");
        await eventually(
            () => vscode.languages.getDiagnostics(vscode.Uri.file(include)),
            (diagnostics) =>
                diagnostics.some(
                    (diagnostic) =>
                        diagnostic.severity === vscode.DiagnosticSeverity.Error,
                ),
        );
        await fs.writeFile(include, "included(ok).\n");
        await eventually(
            () => vscode.languages.getDiagnostics(vscode.Uri.file(include)),
            (diagnostics) =>
                !diagnostics.some(
                    (diagnostic) =>
                        diagnostic.severity === vscode.DiagnosticSeverity.Error,
                ),
        );
    });

    test("server restart restores open unsaved buffers", async () => {
        const doc = await document("restart.pl", "run :- write(ok).\n");
        await replace(doc, "run :- member(ok, [ok]).\n");
        await vscode.commands.executeCommand("dotprolog.restartServer");
        await eventually(
            () =>
                vscode.commands.executeCommand<vscode.Hover[]>(
                    "vscode.executeHoverProvider",
                    doc.uri,
                    new vscode.Position(0, 9),
                ),
            (result) => !!result?.length,
        );
        assert.equal(
            await fs.readFile(doc.uri.fsPath, "utf8"),
            "run :- write(ok).\n",
        );
    });

    test("project configuration analyzes unopened sources and reloads saved imports", async () => {
        const source = path.join(folder, "project-source.pl");
        const project = path.join(folder, "Editor.dplproj");
        const props = path.join(folder, "editor.props");
        await fs.writeFile(source, "project_source(.\n");
        await fs.writeFile(
            props,
            "<Project><PropertyGroup><DotPrologLanguageMode>modern</DotPrologLanguageMode></PropertyGroup></Project>",
        );
        await fs.writeFile(
            project,
            '<Project><Import Project="editor.props"/><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup><PrologCompile Include="project-source.pl"/></ItemGroup></Project>',
        );
        const config = vscode.workspace.getConfiguration("dotprolog");
        await config.update(
            "project",
            project,
            vscode.ConfigurationTarget.Workspace,
        );
        await eventually(
            async () => {
                await ready();
                return vscode.languages.getDiagnostics(vscode.Uri.file(source));
            },
            (diagnostics) =>
                diagnostics.some(
                    (diagnostic) =>
                        diagnostic.severity === vscode.DiagnosticSeverity.Error,
                ),
        );
        await fs.writeFile(source, "project_source(ok).\n");
        await eventually(
            () => vscode.languages.getDiagnostics(vscode.Uri.file(source)),
            (diagnostics) =>
                !diagnostics.some(
                    (diagnostic) =>
                        diagnostic.severity === vscode.DiagnosticSeverity.Error,
                ),
        );
        await fs.writeFile(source, "project_source(1_000).\n");
        await fs.writeFile(
            props,
            "<Project><PropertyGroup><DotPrologLanguageMode>strict-iso</DotPrologLanguageMode></PropertyGroup></Project>",
        );
        await eventually(
            () => vscode.languages.getDiagnostics(vscode.Uri.file(source)),
            (diagnostics) =>
                diagnostics.some(
                    (diagnostic) =>
                        diagnostic.severity === vscode.DiagnosticSeverity.Error,
                ),
        );
        await fs.writeFile(
            props,
            "<Project><PropertyGroup><DotPrologLanguageMode>modern</DotPrologLanguageMode></PropertyGroup></Project>",
        );
        await eventually(
            () => vscode.languages.getDiagnostics(vscode.Uri.file(source)),
            (diagnostics) =>
                !diagnostics.some(
                    (diagnostic) =>
                        diagnostic.severity === vscode.DiagnosticSeverity.Error,
                ),
        );
        await config.update(
            "project",
            "",
            vscode.ConfigurationTarget.Workspace,
        );
        await vscode.commands.executeCommand("dotprolog.restartServer");
    });

    test("configured dotnet evaluates projects with managed or native servers when PATH is empty", async () => {
        const dotnetPath = process.env.DOTPROLOG_TEST_DOTNET_PATH;
        assert.ok(dotnetPath);
        const source = path.join(folder, "configured-dotnet-source.pl");
        const project = path.join(folder, "ConfiguredDotnet.dplproj");
        const emptyPath = path.join(folder, "empty-path");
        await fs.mkdir(emptyPath);
        await fs.writeFile(source, "configured_dotnet_source(.\n");
        await fs.writeFile(
            project,
            '<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework><DotPrologLanguageMode>modern</DotPrologLanguageMode></PropertyGroup><ItemGroup><PrologCompile Include="configured-dotnet-source.pl"/></ItemGroup></Project>',
        );
        const config = vscode.workspace.getConfiguration("dotprolog");
        const originalPath = process.env.PATH;
        try {
            await config.update(
                "dotnetPath",
                dotnetPath,
                vscode.ConfigurationTarget.Workspace,
            );
            process.env.PATH = emptyPath;
            await config.update(
                "project",
                project,
                vscode.ConfigurationTarget.Workspace,
            );
            await eventually(
                async () => {
                    await ready();
                    return vscode.languages.getDiagnostics(
                        vscode.Uri.file(source),
                    );
                },
                (diagnostics) =>
                    diagnostics.some(
                        (diagnostic) =>
                            diagnostic.severity ===
                            vscode.DiagnosticSeverity.Error,
                    ),
            );
        } finally {
            await config.update(
                "project",
                "",
                vscode.ConfigurationTarget.Workspace,
            );
            if (originalPath === undefined) {
                delete process.env.PATH;
            } else {
                process.env.PATH = originalPath;
            }
            await config.update(
                "dotnetPath",
                "dotnet",
                vscode.ConfigurationTarget.Workspace,
            );
            await vscode.commands.executeCommand("dotprolog.restartServer");
        }
    });

    test("net11 projects evaluate when a stable .NET 11 SDK or later is installed", async function () {
        const sdk = process.env.DOTPROLOG_TEST_NET11_SDK;
        if (!sdk) {
            this.skip();
            return;
        }
        const source = path.join(folder, "net11-source.pl");
        const project = path.join(folder, "Net11.dplproj");
        const globalJson = path.join(folder, "global.json");
        await fs.writeFile(source, "net11_source(.\n");
        await fs.writeFile(
            project,
            '<Project><PropertyGroup><TargetFramework>net11.0</TargetFramework><DotPrologLanguageMode>modern</DotPrologLanguageMode></PropertyGroup><ItemGroup><PrologCompile Include="net11-source.pl"/></ItemGroup></Project>',
        );
        await fs.writeFile(
            globalJson,
            JSON.stringify({
                sdk: {
                    version: sdk,
                    rollForward: "major",
                    allowPrerelease: false,
                },
            }),
        );
        const config = vscode.workspace.getConfiguration("dotprolog");
        try {
            await config.update(
                "project",
                project,
                vscode.ConfigurationTarget.Workspace,
            );
            await eventually(
                async () => {
                    await ready();
                    return vscode.languages.getDiagnostics(
                        vscode.Uri.file(source),
                    );
                },
                (diagnostics) =>
                    diagnostics.some(
                        (diagnostic) =>
                            diagnostic.severity ===
                            vscode.DiagnosticSeverity.Error,
                    ),
            );
        } finally {
            await config.update(
                "project",
                "",
                vscode.ConfigurationTarget.Workspace,
            );
            await fs.rm(globalJson, { force: true });
            await vscode.commands.executeCommand("dotprolog.restartServer");
        }
    });

    test("unsaved mappings support shared record rename and diagnostics across restarts", async () => {
        const project = vscode.Uri.file(path.join(folder, "Shop.dplproj"));
        const mapping = vscode.Uri.file(
            path.join(folder, "shared models.dplmap"),
        );
        const contract = vscode.Uri.file(path.join(folder, "stock.dpli"));
        const model =
            ":- clr_record(item, 'Shop.Item', item, [field('Units', int32)]).\n";
        const api =
            ":- clr_module('Stock').\n" +
            ":- clr_import('Shop.Stock', 'Units', units/2, [in(atom), out(integer)]).\n" +
            ":- clr_export(stock/1, det, [out(value, record(item))]).\n";
        await fs.writeFile(mapping.fsPath, model);
        await fs.writeFile(contract.fsPath, api);
        await fs.writeFile(
            path.join(folder, "stock.pl"),
            ":- module(stock, [stock/1]).\nstock(item(N)) :- units(book, N).\n",
        );
        await fs.writeFile(
            project.fsPath,
            `<Project>
            <PropertyGroup><TargetFramework>net10.0</TargetFramework><DotPrologLanguageMode>modern</DotPrologLanguageMode></PropertyGroup>
            <ItemGroup>
                <PrologCompile Include="stock.pl"/>
                <PrologContract Include="stock.dpli"/>
                <PrologMapping Include="shared models.dplmap"/>
            </ItemGroup>
        </Project>`,
        );
        assert.equal(
            (await vscode.workspace.openTextDocument(project)).languageId,
            "xml",
        );
        const models = await vscode.workspace.openTextDocument(mapping);
        assert.equal(models.languageId, "dotprolog-contract");
        await vscode.window.showTextDocument(models, { preview: false });
        await replace(
            models,
            model.replace("clr_record(item", "clr_record(product"),
        );
        const config = vscode.workspace.getConfiguration("dotprolog");
        const check = (uri: vscode.Uri, code?: string) =>
            eventually(
                () => vscode.languages.getDiagnostics(uri),
                (items) =>
                    code
                        ? items.some((item) => item.code === code)
                        : items.length === 0,
            );
        try {
            // Opening the project must pick up the existing dirty buffer and update a closed contract.
            await config.update(
                "project",
                project.fsPath,
                vscode.ConfigurationTarget.Workspace,
            );
            await check(contract, "DPL2021");
            const stock = await vscode.workspace.openTextDocument(contract);
            assert.equal(stock.languageId, "dotprolog-contract");
            await vscode.window.showTextDocument(stock, { preview: false });
            const partial =
                api.slice(0, api.indexOf("record(item)") + "record(".length) +
                "pro";
            await replace(stock, partial);
            const product = await eventually(
                async () => {
                    const choices =
                        await vscode.commands.executeCommand<vscode.CompletionList>(
                            "vscode.executeCompletionItemProvider",
                            contract,
                            stock.positionAt(partial.length),
                        );
                    return choices?.items.find(
                        (item) => item.label === "product",
                    );
                },
                (item) => !!item,
            );
            assert.equal(product?.detail, "Shared record Shop.Item");
            const productLayout =
                "Shared record product → Shop.Item\nitem/1 · shared models.dplmap:1\n  Units  int32 → int";
            assert.equal(product?.documentation, productLayout);
            await replace(
                stock,
                api.replace("record(item)", "record(product)"),
            );
            await check(contract);

            const use = stock.positionAt(stock.getText().indexOf("product"));
            const outline = (uri: vscode.Uri) =>
                vscode.commands.executeCommand<vscode.DocumentSymbol[]>(
                    "vscode.executeDocumentSymbolProvider",
                    uri,
                );
            const [module] = await outline(contract);
            assert.equal(module.name, "Stock");
            assert.deepEqual(
                module.children.map((symbol) => symbol.name),
                ["units/2", "stock/1"],
            );
            assert.equal(
                module.children[0].detail,
                "Import · Shop.Stock.Units",
            );
            assert.equal(module.children[1].detail, "Export · det");
            const source = await vscode.workspace.openTextDocument(
                path.join(folder, "stock.pl"),
            );
            const checkDefinition = async (
                from: vscode.TextDocument,
                position: vscode.Position,
                to: vscode.TextDocument,
                name: string,
            ) => {
                const definitions = await vscode.commands.executeCommand<
                    Array<vscode.Location | vscode.LocationLink>
                >("vscode.executeDefinitionProvider", from.uri, position);
                assert.equal(definitions.length, 1);
                const [target] = definitions;
                const destination =
                    "targetUri" in target ? target.targetUri : target.uri;
                const selection =
                    "targetUri" in target
                        ? target.targetSelectionRange
                        : target.range;
                assert.equal(destination.fsPath, to.uri.fsPath);
                assert.ok(selection);
                assert.equal(to.getText(selection), name);
                return selection;
            };
            const hoverText = async (
                document: vscode.TextDocument,
                position: vscode.Position,
                token: string,
            ) => {
                const hovers = await vscode.commands.executeCommand<
                    vscode.Hover[]
                >("vscode.executeHoverProvider", document.uri, position);
                const hover = hovers.find(
                    (candidate) =>
                        candidate.range &&
                        document.getText(candidate.range) === token,
                );
                assert.ok(hover);
                return hover.contents
                    .map((part) =>
                        typeof part === "string" ? part : part.value,
                    )
                    .join("\n");
            };
            const checkPredicates = async (recordName: string) => {
                const head = await checkDefinition(
                    stock,
                    module.children[1].selectionRange.start,
                    source,
                    "stock",
                );
                assert.equal(head.start.line, 1);
                const goal = source.positionAt(
                    source.getText().indexOf("units("),
                );
                const imported = await checkDefinition(
                    source,
                    goal,
                    stock,
                    "units",
                );
                const method = await hoverText(source, goal, "units");
                assert.ok(
                    method.includes("static long Shop.Stock.Units(string)"),
                );
                assert.equal(
                    method,
                    await hoverText(stock, imported.start, "units"),
                );
                const facade = await hoverText(source, head.start, "stock");
                assert.ok(facade.includes("Export stock/1 · det"));
                assert.ok(facade.includes("Shop.Item Stock()"));
                assert.ok(
                    facade.includes(
                        productLayout.replace("product", recordName),
                    ),
                    facade,
                );
                assert.equal(
                    facade,
                    await hoverText(
                        stock,
                        module.children[1].selectionRange.start,
                        "stock",
                    ),
                );
                const sites = await vscode.commands.executeCommand<
                    vscode.Location[]
                >("vscode.executeReferenceProvider", contract, imported.start);
                assert.ok(
                    sites.some(
                        (site) =>
                            site.uri.fsPath === source.uri.fsPath &&
                            site.range.start.isEqual(goal),
                    ),
                );
            };
            await checkPredicates("product");
            const original = source.getText();
            const unitsMethod = "static long Shop.Stock.Units(string)";
            const unitsSignature = "CLR import · " + unitsMethod;
            const signatureAt = (position: vscode.Position) =>
                vscode.commands.executeCommand<vscode.SignatureHelp>(
                    "vscode.executeSignatureHelpProvider",
                    source.uri,
                    position,
                );
            const signatureText = (help: vscode.SignatureHelp) => {
                const info =
                    help.signatures[help.activeSignature].documentation;
                return typeof info === "string" ? info : info?.value;
            };
            const parameterText = (help: vscode.SignatureHelp) => {
                const info =
                    help.signatures[help.activeSignature].parameters[
                        help.activeParameter
                    ].documentation;
                return typeof info === "string" ? info : info?.value;
            };
            const suggestImport = async (
                cursor: vscode.Position,
                label: string,
            ) => {
                const imports =
                    await vscode.commands.executeCommand<vscode.CompletionList>(
                        "vscode.executeCompletionItemProvider",
                        source.uri,
                        cursor,
                    );
                const suggestion = imports.items.find(
                    (item) =>
                        (typeof item.label === "string"
                            ? item.label
                            : item.label.label) === label,
                );
                assert.ok(suggestion, label);
                return suggestion;
            };
            const predicateLenses = async (
                importTitle: string,
                exportTitle: string,
            ) => {
                const lenses = await eventually(
                    () =>
                        vscode.commands.executeCommand<vscode.CodeLens[]>(
                            "vscode.executeCodeLensProvider",
                            contract,
                        ),
                    (items) =>
                        items?.[0]?.command?.title === importTitle &&
                        items[1]?.command?.title === exportTitle,
                );
                assert.deepEqual(
                    lenses.map((lens) => stock.getText(lens.range)),
                    ["units", "stock"],
                );
                for (const lens of lenses) {
                    const name = stock.getText(lens.range);
                    const count = lens.command!.title.split(" · ")[1];
                    const declaration = await hoverText(
                        stock,
                        lens.range.start,
                        name,
                    );
                    assert.ok(
                        declaration.includes(`\n${count}\n`),
                        declaration,
                    );
                    const position = source.positionAt(
                        source.getText().indexOf(name + "("),
                    );
                    assert.equal(
                        await hoverText(source, position, name),
                        declaration,
                    );
                    if (name === "units") {
                        const suggestion = await suggestImport(
                            position.translate(0, 3),
                            "units/2",
                        );
                        assert.equal(
                            suggestion.detail,
                            unitsSignature + " · " + count,
                        );
                        const help = await signatureAt(
                            position.translate(0, "units(".length),
                        );
                        assert.equal(
                            signatureText(help),
                            unitsMethod + "\n" + count,
                        );
                    }
                }
                return lenses;
            };
            const initialLenses = await predicateLenses(
                "units/2 · 1 Prolog call",
                "stock/1 · 0 Prolog calls",
            );
            await replace(
                source,
                original + "probe :- units(tea, _), stock(_), stock(_).\n",
            );
            const updatedLenses = await predicateLenses(
                "units/2 · 2 Prolog calls",
                "stock/1 · 2 Prolog calls",
            );
            // Even a previously rendered lens must query the live source locations on click.
            for (const lens of [initialLenses[0], updatedLenses[1]]) {
                await vscode.window.showTextDocument(stock, { preview: false });
                const command = lens.command!;
                assert.equal(
                    command.command,
                    "dotprolog.showPredicateReferences",
                );
                assert.equal(
                    await vscode.commands.executeCommand(
                        command.command,
                        ...command.arguments!,
                    ),
                    2,
                );
                await vscode.commands.executeCommand("closeReferenceSearch");
            }
            await replace(source, original);
            await predicateLenses(
                "units/2 · 1 Prolog call",
                "stock/1 · 0 Prolog calls",
            );
            const editor = await vscode.window.showTextDocument(source, {
                preview: false,
            });
            await replace(
                source,
                original.replace("units(book, N)", "units(book)"),
            );
            const arity = await check(source.uri, "DPL3057");
            assert.ok(!arity.some((item) => item.code === "DPL3029"));
            const mismatch = arity.find((item) => item.code === "DPL3057")!;
            assert.equal(mismatch.severity, vscode.DiagnosticSeverity.Warning);
            assert.equal(source.getText(mismatch.range), "units");
            assert.ok(
                mismatch.message.includes("units(in(atom), out(integer))"),
            );
            const actions = await vscode.commands.executeCommand<
                vscode.CodeAction[]
            >(
                "vscode.executeCodeActionProvider",
                source.uri,
                mismatch.range,
                vscode.CodeActionKind.QuickFix.value,
            );
            const fix = actions.find(
                (action) =>
                    action.title === "Add missing CLR result argument (_)",
            );
            assert.ok(fix?.edit);
            assert.equal(fix.kind?.value, vscode.CodeActionKind.QuickFix.value);
            assert.equal(fix.edit.size, 1);
            const edits = fix.edit.get(source.uri);
            assert.equal(edits.length, 1);
            assert.equal(edits[0].newText, ", _");
            assert.ok(edits[0].range.isEmpty);
            assert.equal(
                source.offsetAt(edits[0].range.start),
                source.getText().indexOf("units(book)") + "units(book".length,
            );
            assert.ok(await vscode.workspace.applyEdit(fix.edit));
            assert.equal(
                source.getText(),
                original.replace("units(book, N)", "units(book, _)"),
            );
            await eventually(
                () => vscode.languages.getDiagnostics(source.uri),
                (items) => !items.some((item) => item.code === "DPL3057"),
            );
            const collision = original
                .replace("item(N)", "item(Result)")
                .replace("units(book, N)", "units(book)");
            await replace(source, collision);
            const next = (await check(source.uri, "DPL3057")).find(
                (item) => item.code === "DPL3057",
            )!;
            const choicesForResult = await vscode.commands.executeCommand<
                vscode.CodeAction[]
            >(
                "vscode.executeCodeActionProvider",
                source.uri,
                next.range,
                vscode.CodeActionKind.QuickFix.value,
            );
            const capture = choicesForResult.find(
                (action) => action.title === "Capture CLR result in Result2",
            );
            assert.ok(capture?.edit);
            assert.ok(await vscode.workspace.applyEdit(capture.edit));
            const captured = collision.replace(
                "units(book)",
                "units(book, Result2)",
            );
            assert.equal(source.getText(), captured);
            await eventually(
                () => vscode.languages.getDiagnostics(source.uri),
                (items) =>
                    !items.some((item) => item.code === "DPL3057") &&
                    items.some(
                        (item) =>
                            item.code === "DPL3001" &&
                            item.message.includes("Result2"),
                    ),
            );
            await replace(
                source,
                captured.replace("item(Result)", "item(Result2)"),
            );
            await check(source.uri);
            await replace(source, original.replace("units(book", "units(42"));
            const warning = (await check(source.uri, "DPL3056")).find(
                (item) => item.code === "DPL3056",
            )!;
            assert.equal(warning.severity, vscode.DiagnosticSeverity.Warning);
            assert.equal(source.getText(warning.range), "42");
            assert.match(warning.message, /units\/2 expects in\(atom\)/);
            await replace(source, original);
            await check(source.uri);
            await replace(source, original + "probe :- uni");
            const cursor = source.positionAt(source.getText().length);
            const units = await suggestImport(cursor, "units/2");
            assert.equal(units.detail, unitsSignature + " · 1 Prolog call");
            assert.ok(units.insertText instanceof vscode.SnippetString);
            assert.ok(units.range);
            const range =
                units.range instanceof vscode.Range
                    ? units.range
                    : units.range.replacing;
            assert.equal(source.getText(range), "uni");
            assert.ok(await editor.insertSnippet(units.insertText, range));
            assert.equal(
                source.getText(),
                original + "probe :- units(Arg1, Result)",
            );
            const selected = () => source.getText(editor.selection);
            // The keybinding command has no focused code editor in a background
            // Extension Host. Check the actual tab stops in the snippet in either case.
            assert.equal(
                units.insertText.value,
                "units(${1:Arg1}, ${2:Result})$0",
            );
            const nextPlaceholder = async (label = "") => {
                const text = source.getText();
                const offset = label ? text.lastIndexOf(label) : text.length;
                assert.ok(offset >= 0);
                if (vscode.window.state.focused) {
                    await vscode.commands.executeCommand(
                        "jumpToNextSnippetPlaceholder",
                    );
                    await eventually(
                        () => editor.selection,
                        (selection) =>
                            source.offsetAt(selection.start) === offset &&
                            source.getText(selection) === label,
                    );
                }
                return source.positionAt(offset);
            };
            const checkParameter = async (
                index: number,
                mapping: string,
                position: vscode.Position,
            ) => {
                const help = await signatureAt(position);
                assert.ok(help);
                assert.equal(
                    signatureText(help),
                    unitsMethod + "\n1 Prolog call",
                );
                assert.equal(help.activeParameter, index);
                const signature = help.signatures[help.activeSignature];
                assert.equal(signature.label, "units(in(atom), out(integer))");
                const parameter = signature.parameters[index];
                const label =
                    typeof parameter.label === "string"
                        ? parameter.label
                        : signature.label.slice(...parameter.label);
                assert.equal(label, index === 0 ? "in(atom)" : "out(integer)");
                assert.equal(parameterText(help), mapping);
            };
            await eventually(selected, (value) => value === "Arg1");
            await checkParameter(
                0,
                "Input · in(atom) → string",
                editor.selection.start,
            );
            await checkParameter(
                1,
                "Return value · out(integer) → long",
                await nextPlaceholder("Result"),
            );
            await nextPlaceholder();
            // The mapping key is product, but its Prolog functor is item.
            const savedApi = stock.getText();
            await replace(
                stock,
                savedApi +
                    ":- clr_record(parcel, 'Shop.Parcel', parcel, [field('Contents', record(product))]).\n" +
                    ":- clr_import('Shop.Stock', 'Unpack', unpack/2, [in(record(parcel)), out(integer)]).\n",
            );
            const parcel = original + "probe :- unpack(parcel(";
            const partialCall = original + "probe :- unp";
            await replace(source, partialCall);
            const unpackSuggestion = await suggestImport(
                source.positionAt(partialCall.length),
                "unpack/2",
            );
            assert.ok(
                unpackSuggestion.insertText instanceof vscode.SnippetString,
            );
            assert.ok(typeof unpackSuggestion.documentation === "string");
            assert.ok(unpackSuggestion.detail?.endsWith("0 Prolog calls"));
            const contents = "item(2)";
            await replace(source, parcel + contents + "), _).");
            const before = await signatureAt(source.positionAt(parcel.length));
            const contentsPreview = `Shop.Parcel.Contents · record(product) → Shop.Item\n\n${productLayout}\n1 reference`;
            assert.equal(parameterText(before), contentsPreview);
            const unpack = await hoverText(
                source,
                source.positionAt(parcel.indexOf("unpack(")),
                "unpack",
            );
            assert.ok(
                unpack.includes("Local record parcel → Shop.Parcel"),
                unpack,
            );
            assert.ok(
                unpack.includes(
                    unpackSuggestion.documentation + "\n1 Prolog call",
                ),
                unpack,
            );
            assert.ok(
                unpack.includes(
                    "Contents  record(product) → Shop.Item\n    item/1 · shared models.dplmap:1\n      Units  int32 → int\n1 Prolog call",
                ),
                unpack,
            );
            assert.equal(
                unpack,
                await hoverText(
                    stock,
                    stock.positionAt(stock.getText().indexOf("unpack/2")),
                    "unpack",
                ),
            );
            const nested = await signatureAt(
                source.positionAt(parcel.length + "item(".length),
            );
            assert.equal(
                parameterText(nested),
                "Shop.Item.Units · int32 → int\n2 references",
            );
            const after = await signatureAt(
                source.positionAt(parcel.length + contents.length),
            );
            assert.equal(parameterText(after), parameterText(before));
            const propertyInfo = await hoverText(
                stock,
                stock.positionAt(stock.getText().indexOf("'Contents'")),
                "'Contents'",
            );
            assert.ok(propertyInfo.includes(contentsPreview), propertyInfo);
            // A variable exposes the outer property without a nested functor taking precedence.
            await replace(source, parcel + "Goods), _), write(Goods).");
            const goods = source.positionAt(parcel.length);
            assert.equal(await hoverText(source, goods, "Goods"), propertyInfo);
            assert.equal(
                (await suggestImport(goods, "Goods")).documentation,
                productLayout,
            );
            const parcelHints = await vscode.commands.executeCommand<
                vscode.InlayHint[]
            >(
                "vscode.executeInlayHintProvider",
                source.uri,
                new vscode.Range(goods, goods.translate(0, "Goods".length)),
            );
            assert.equal(parcelHints.length, 1);
            const contentsLabel = parcelHints[0].label;
            assert.ok(Array.isArray(contentsLabel));
            assert.equal(contentsLabel[0].value, "Contents:");
            assert.equal(contentsLabel[0].tooltip, contentsPreview);
            await replace(
                stock,
                savedApi +
                    ":- clr_import('Shop.Stock', 'Read', read_item/2, [in(record(product)), out(integer)]).\n",
            );
            const call = original + "probe(Units) :- read_item(";
            await replace(source, call);
            const suggestedConstructor = async () => {
                const typed =
                    await vscode.commands.executeCommand<vscode.CompletionList>(
                        "vscode.executeCompletionItemProvider",
                        source.uri,
                        source.positionAt(call.length),
                        "(",
                    );
                return typed.items.find(
                    (item) =>
                        (typeof item.label === "string"
                            ? item.label
                            : item.label.label) === "item/1",
                );
            };
            const constructor = await suggestedConstructor();
            assert.ok(constructor?.insertText instanceof vscode.SnippetString);
            assert.equal(constructor.documentation, productLayout);
            const constructorDetail =
                "Record constructor · in(record(product)) → Shop.Item · ";
            assert.equal(
                constructor.detail,
                constructorDetail + "1 constructor use",
            );
            assert.ok(constructor.range);
            const insertion =
                constructor.range instanceof vscode.Range
                    ? constructor.range
                    : constructor.range.replacing;
            assert.ok(
                await editor.insertSnippet(constructor.insertText, insertion),
            );
            await eventually(selected, (value) => value === "Units2");
            assert.equal(source.getText(), call + "item(Units2)");
            const inside = await signatureAt(editor.selection.start);
            assert.equal(inside.activeParameter, 0);
            const record = inside.signatures[inside.activeSignature];
            assert.equal(record.label, "item(Units: int32)");
            const recordType = "Input · record(product) → Shop.Item";
            assert.equal(
                signatureText(inside),
                `${recordType}\n1 constructor use`,
            );
            const property = record.parameters[0];
            const fieldLabel = property.label;
            assert.equal(
                typeof fieldLabel === "string"
                    ? fieldLabel
                    : record.label.slice(...fieldLabel),
                "Units: int32",
            );
            const unitsDescription = "Shop.Item.Units · int32 → int";
            const fieldInfo = property.documentation;
            assert.equal(
                typeof fieldInfo === "string" ? fieldInfo : fieldInfo?.value,
                `${unitsDescription}\n1 reference`,
            );
            assert.equal(constructor.insertText.value, "item(${1:Units2})$0");
            const outside = await signatureAt(await nextPlaceholder());
            assert.equal(outside.activeParameter, 0);
            assert.equal(
                outside.signatures[outside.activeSignature].label,
                "read_item(in(record(product)), out(integer))",
            );
            assert.equal(
                signatureText(outside),
                "static long Shop.Stock.Read(Shop.Item)\n0 Prolog calls",
            );
            assert.equal(
                parameterText(outside),
                `Input · in(record(product)) → Shop.Item\n\n${productLayout}`,
            );
            await replace(source, call + "item(Units2), _).");
            const resultPosition = source.positionAt(
                call.length + "item(Units2), ".length,
            );
            const parsed = await signatureAt(resultPosition);
            assert.equal(
                signatureText(parsed),
                "static long Shop.Stock.Read(Shop.Item)\n1 Prolog call",
            );
            assert.equal(
                parameterText(parsed),
                "Return value · out(integer) → long",
            );
            const readApi = stock.getText();
            await replace(
                stock,
                readApi.replace(
                    "in(record(product)), out(integer)",
                    "in(record(product)), out(record(product))",
                ),
            );
            const recordResult = await signatureAt(resultPosition);
            assert.equal(recordResult.activeParameter, 1);
            for (const label of ["Result", "_"]) {
                const choice = await suggestImport(resultPosition, label);
                assert.equal(choice.documentation, productLayout);
                assert.equal(choice.insertText, label);
            }
            assert.equal(
                parameterText(recordResult),
                `Return value · out(record(product)) → Shop.Item\n\n${productLayout}`,
            );
            await replace(stock, readApi);
            assert.equal(
                parameterText(await signatureAt(resultPosition)),
                parameterText(parsed),
            );
            const constructorPosition = source.positionAt(call.length);
            await checkDefinition(
                source,
                constructorPosition,
                models,
                "product",
            );
            const constructorInfo = await hoverText(
                source,
                constructorPosition,
                "item",
            );
            assert.ok(
                constructorInfo.includes("Shared record product → Shop.Item"),
            );
            assert.ok(
                constructorInfo.includes("item/1 · shared models.dplmap:1"),
            );
            assert.ok(constructorInfo.includes("Units  int32 → int"));
            const beforeHints = source.getText();
            const argument = source.positionAt(call.length + "item(".length);
            const hintRange = new vscode.Range(
                constructorPosition,
                source.positionAt(beforeHints.length),
            );
            const hints = await vscode.commands.executeCommand<
                vscode.InlayHint[]
            >("vscode.executeInlayHintProvider", source.uri, hintRange);
            assert.equal(hints.length, 1);
            const parts = hints[0].label;
            assert.ok(Array.isArray(parts));
            assert.equal(parts.length, 1);
            const [unitsLabel] = parts;
            assert.equal(unitsLabel.value, "Units:");
            assert.equal(
                unitsLabel.tooltip,
                `${unitsDescription}\n2 references`,
            );
            const complete = await signatureAt(argument);
            assert.equal(
                signatureText(complete),
                `${recordType}\n2 constructor uses`,
            );
            assert.equal(parameterText(complete), unitsLabel.tooltip);
            assert.ok(unitsLabel.location);
            assert.equal(unitsLabel.location.uri.fsPath, models.uri.fsPath);
            assert.equal(models.getText(unitsLabel.location.range), "'Units'");
            await checkDefinition(
                models,
                unitsLabel.location.range.start,
                models,
                "'Units'",
            );
            const fieldReferences = await vscode.commands.executeCommand<
                vscode.Location[]
            >(
                "vscode.executeReferenceProvider",
                models.uri,
                unitsLabel.location.range.start,
            );
            const argumentsInSource = fieldReferences.filter(
                (site) => site.uri.fsPath === source.uri.fsPath,
            );
            assert.deepEqual(
                argumentsInSource.map((site) => source.getText(site.range)),
                ["N", "Units2"],
            );
            assert.ok(argumentsInSource[1].range.start.isEqual(argument));
            const location = (site: vscode.Location) => [
                site.uri.fsPath,
                site.range,
            ];
            const argumentReferences = async (position: vscode.Position) =>
                vscode.commands.executeCommand<vscode.Location[]>(
                    "vscode.executeReferenceProvider",
                    source.uri,
                    position,
                );
            for (const site of argumentsInSource) {
                const property = await checkDefinition(
                    source,
                    site.range.start,
                    models,
                    "'Units'",
                );
                assert.ok(property.isEqual(unitsLabel.location.range));
                const references = await argumentReferences(site.range.start);
                assert.deepEqual(
                    references.map(location),
                    fieldReferences.map(location),
                );
            }
            const mappingLenses = async (
                record: string,
                recordCount: string,
                uses: number,
            ) => {
                const fieldCount =
                    uses === 1 ? "1 reference" : `${uses} references`;
                const constructorCount =
                    uses === 1
                        ? "1 constructor use"
                        : `${uses} constructor uses`;
                const lenses = await eventually(
                    () =>
                        vscode.commands.executeCommand<vscode.CodeLens[]>(
                            "vscode.executeCodeLensProvider",
                            models.uri,
                        ),
                    (items) =>
                        items?.[0]?.command?.title ===
                            `record(${record}) · ${recordCount}` &&
                        items[1]?.command?.title ===
                            `item/1 · ${constructorCount}` &&
                        items[2]?.command?.title === `Units · ${fieldCount}`,
                );
                assert.equal(lenses.length, 3);
                const [mappingLens, constructorLens, fieldLens] = lenses;
                assert.equal(models.getText(mappingLens.range), record);
                assert.equal(
                    mappingLens.command!.command,
                    "dotprolog.showRecordReferences",
                );
                const recordInfo = await hoverText(
                    models,
                    mappingLens.range.start,
                    record,
                );
                assert.ok(
                    recordInfo.includes(
                        `\n${recordCount}\n${constructorCount}\n`,
                    ),
                    recordInfo,
                );
                assert.equal(await hoverText(stock, use, record), recordInfo);
                if (record === "product") {
                    const suggestions =
                        await vscode.commands.executeCommand<vscode.CompletionList>(
                            "vscode.executeCompletionItemProvider",
                            contract,
                            use.translate(0, 3),
                        );
                    const suggestion = suggestions.items.find(
                        (item) => item.label === record,
                    );
                    assert.equal(
                        suggestion?.detail,
                        `Shared record Shop.Item · ${recordCount} · ${constructorCount}`,
                    );
                    assert.equal(suggestion?.documentation, productLayout);
                }
                const item = source.positionAt(
                    source.getText().indexOf("item("),
                );
                assert.equal(await hoverText(source, item, "item"), recordInfo);
                assert.equal(models.getText(constructorLens.range), "item");
                assert.equal(
                    await hoverText(
                        models,
                        constructorLens.range.start,
                        "item",
                    ),
                    recordInfo,
                );
                assert.equal(
                    constructorLens.command!.command,
                    "dotprolog.showConstructorReferences",
                );
                const constructorSites = await vscode.commands.executeCommand<
                    vscode.Location[]
                >(
                    "vscode.executeReferenceProvider",
                    models.uri,
                    constructorLens.range.start,
                );
                const occurrences = constructorSites.filter(
                    (site) => site.uri.fsPath === source.uri.fsPath,
                );
                assert.equal(occurrences.length, uses);
                assert.ok(occurrences[0].range.start.isEqual(item));
                assert.ok(
                    occurrences.every(
                        (site) => source.getText(site.range) === "item",
                    ),
                );
                const fromSource = await vscode.commands.executeCommand<
                    vscode.Location[]
                >(
                    "vscode.executeReferenceProvider",
                    source.uri,
                    occurrences[uses - 1].range.start,
                );
                assert.deepEqual(
                    fromSource.map(location),
                    constructorSites.map(location),
                );
                assert.equal(
                    fieldLens.command!.command,
                    "dotprolog.showFieldReferences",
                );
                if (record === "product")
                    assert.ok(
                        fieldLens.range.isEqual(unitsLabel.location!.range),
                    );
                const property = await checkDefinition(
                    source,
                    item.translate(0, "item(".length),
                    models,
                    "'Units'",
                );
                assert.ok(property.isEqual(fieldLens.range));
                const fieldUses = await argumentReferences(
                    item.translate(0, "item(".length),
                );
                const fieldInfo = await hoverText(
                    models,
                    fieldLens.range.start,
                    "'Units'",
                );
                const tooltip = `${unitsDescription}\n${fieldCount}`;
                assert.ok(fieldInfo.includes(tooltip), fieldInfo);
                const updatedHints = await vscode.commands.executeCommand<
                    vscode.InlayHint[]
                >(
                    "vscode.executeInlayHintProvider",
                    source.uri,
                    new vscode.Range(
                        new vscode.Position(0, 0),
                        source.positionAt(source.getText().length),
                    ),
                );
                assert.equal(updatedHints.length, uses);
                for (const hint of updatedHints) {
                    assert.ok(Array.isArray(hint.label));
                    assert.equal(hint.label[0].tooltip, tooltip);
                    assert.ok(
                        hint.label[0].location?.range.isEqual(fieldLens.range),
                    );
                }
                const argumentsInFile = fieldUses.filter(
                    (site) => site.uri.fsPath === source.uri.fsPath,
                );
                assert.equal(argumentsInFile.length, uses);
                for (const site of argumentsInFile) {
                    assert.equal(
                        await hoverText(
                            source,
                            site.range.start,
                            source.getText(site.range),
                        ),
                        fieldInfo,
                    );
                }
                return [
                    mappingLens.command!,
                    constructorLens.command!,
                    fieldLens.command!,
                ];
            };
            const [showRecords, showConstructors, showFields] =
                await mappingLenses("product", "2 references", 2);
            const existing = await suggestedConstructor();
            assert.equal(existing?.documentation, productLayout);
            assert.equal(
                existing?.detail,
                constructorDetail + "2 constructor uses",
            );
            for (const command of [showRecords, showConstructors, showFields]) {
                await vscode.window.showTextDocument(models, {
                    preview: false,
                });
                assert.equal(
                    await vscode.commands.executeCommand(
                        command.command,
                        ...command.arguments!,
                    ),
                    2,
                );
                await vscode.commands.executeCommand("closeReferenceSearch");
            }
            assert.equal(hints[0].kind, vscode.InlayHintKind.Parameter);
            assert.ok(hints[0].position.isEqual(argument));
            assert.equal(hints[0].paddingRight, true);
            assert.equal(hints[0].textEdits?.length ?? 0, 0);
            assert.equal(source.getText(), beforeHints);
            await replace(source, original);
            await mappingLenses("product", "2 references", 1);
            await replace(stock, savedApi);
            await vscode.window.showTextDocument(stock, { preview: false });
            const checkMappingOutline = async (name: string) => {
                const [record] = await outline(mapping);
                assert.equal(record.name, name);
                assert.equal(record.kind, vscode.SymbolKind.Class);
                assert.equal(record.children.length, 1);
                const [field] = record.children;
                assert.equal(field.kind, vscode.SymbolKind.Field);
                assert.equal(field.name, "Units");
                assert.equal(field.detail, "int32");
                assert.equal(models.getText(field.selectionRange), "'Units'");
                assert.ok(record.range.contains(field.range));
            };
            await checkMappingOutline("product");
            await mappingLenses("product", "1 reference", 1);
            const checkRecordHover = async (name: string) => {
                const text = await hoverText(stock, use, name);
                assert.ok(text.includes(`Shared record ${name} → Shop.Item`));
                assert.ok(text.includes("shared models.dplmap:1"));
                assert.ok(text.includes("Units  int32 → int"));
            };
            await checkRecordHover("product");
            const selection = await checkDefinition(
                stock,
                use,
                models,
                "product",
            );
            const references = await vscode.commands.executeCommand<
                vscode.Location[]
            >("vscode.executeReferenceProvider", mapping, selection.start);
            assert.ok(
                references.some(
                    (site) =>
                        site.uri.fsPath === contract.fsPath &&
                        stock.getText(site.range) === "product",
                ),
            );

            const rename =
                await vscode.commands.executeCommand<vscode.WorkspaceEdit>(
                    "vscode.executeDocumentRenameProvider",
                    contract,
                    use,
                    "StockItem",
                );
            assert.equal(rename.size, 2);
            assert.ok(await vscode.workspace.applyEdit(rename));
            assert.equal(
                models.getText(),
                model.replace("clr_record(item", "clr_record('StockItem'"),
            );
            assert.equal(
                stock.getText(),
                api.replace("record(item)", "record('StockItem')"),
            );
            // Empty diagnostics can belong to the previous snapshot. Check the new
            // reference range on both sides of the restart before editing again.
            const checkRenamedUse = async () => {
                const sites = await vscode.commands.executeCommand<
                    vscode.Location[]
                >("vscode.executeReferenceProvider", mapping, selection.start);
                const reference = sites.find(
                    (site) => site.uri.fsPath === contract.fsPath,
                );
                assert.ok(reference);
                assert.equal(stock.getText(reference.range), "'StockItem'");
            };
            await checkRenamedUse();
            await check(mapping);
            await check(contract);

            await vscode.commands.executeCommand("dotprolog.restartServer");
            await checkRenamedUse();
            await checkPredicates("'StockItem'");
            await checkRecordHover("'StockItem'");
            await checkMappingOutline("StockItem");
            await mappingLenses("'StockItem'", "1 reference", 1);
            for (const command of [showRecords, showConstructors]) {
                assert.equal(
                    await vscode.commands.executeCommand(
                        command.command,
                        ...command.arguments!,
                    ),
                    undefined,
                );
            }
            await replace(models, model);
            const errors = await check(contract, "DPL2021");
            assert.equal(stock.getText(errors[0].range), "'StockItem'");
            await replace(stock, api);
            await check(contract);
            await replace(models, model + model);
            await check(mapping, "DPL2020");
            await replace(models, model);
            await check(mapping);
            assert.equal(await fs.readFile(mapping.fsPath, "utf8"), model);
            assert.equal(await fs.readFile(contract.fsPath, "utf8"), api);
        } finally {
            await config.update(
                "project",
                "",
                vscode.ConfigurationTarget.Workspace,
            );
            await vscode.commands.executeCommand("dotprolog.restartServer");
        }
    });

    test("a crashed server is replaced and unsaved buffers are restored", async () => {
        const doc = await document("crash.pl", "run :- write(ok).\n");
        await replace(doc, "run :- member(ok, [ok]).\n");
        const pid = serverPid();
        assert.ok(pid);
        process.kill(pid, "SIGKILL");
        await eventually(
            () => serverPid(),
            (next) => !!next && next !== pid,
        );
        await eventually(
            async () => {
                try {
                    return await vscode.commands.executeCommand<vscode.Hover[]>(
                        "vscode.executeHoverProvider",
                        doc.uri,
                        new vscode.Position(0, 9),
                    );
                } catch {
                    return [];
                }
            },
            (result) => !!result?.length,
        );
        assert.equal(
            await fs.readFile(doc.uri.fsPath, "utf8"),
            "run :- write(ok).\n",
        );
    });

    test("a bad server override reports failure and a corrected setting recovers", async () => {
        const config = vscode.workspace.getConfiguration("dotprolog");
        await config.update(
            "serverPath",
            path.join(folder, "missing-server.dll"),
            vscode.ConfigurationTarget.Workspace,
        );
        await assert.rejects(
            Promise.resolve(
                vscode.commands.executeCommand("dotprolog.restartServer"),
            ),
        );
        await config.update(
            "serverPath",
            "",
            vscode.ConfigurationTarget.Workspace,
        );
        await vscode.commands.executeCommand("dotprolog.restartServer");
        const doc = await document("recovered.pl", "run :- write(ok).\n");
        await eventually(
            () =>
                vscode.commands.executeCommand<vscode.Hover[]>(
                    "vscode.executeHoverProvider",
                    doc.uri,
                    new vscode.Position(0, 9),
                ),
            (result) => !!result?.length,
        );
    });
});
