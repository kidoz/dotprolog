import { randomUUID } from "node:crypto";
import * as path from "node:path";
import * as vscode from "vscode";
import { checkTrust, startupProject } from "./execution";

type Coverage = Map<string, Map<number, boolean>>;

async function execute(
    item: vscode.TestItem,
    run: vscode.TestRun,
    kind: vscode.TestRunProfileKind,
    token: vscode.CancellationToken,
    coverage: Coverage,
    project?: string,
) {
    const debug = kind === vscode.TestRunProfileKind.Debug;
    const id = randomUUID();
    let finish!: (code: number) => void;
    const result = new Promise<number>((resolve) => {
        finish = resolve;
    });
    let active: vscode.DebugSession | undefined;
    let errors = "";
    const tracker = vscode.debug.registerDebugAdapterTrackerFactory(
        "dotprolog",
        {
            createDebugAdapterTracker(session) {
                if (session.configuration.testRunId !== id) return;
                active = session;
                return {
                    onDidSendMessage(message) {
                        const body = message.body;
                        if (message.event === "output") {
                            run.appendOutput(
                                body.output.replace(/\r?\n/g, "\r\n"),
                                undefined,
                                item,
                            );
                            if (body.category === "stderr")
                                errors += body.output;
                        }
                        if (message.event === "dotprolog/coverage") {
                            const map =
                                coverage.get(body.path) ??
                                new Map<number, boolean>();
                            for (const { line, hit } of body.lines)
                                map.set(line, hit || !!map.get(line));
                            coverage.set(body.path, map);
                        }
                        if (message.event === "exited") finish(body.exitCode);
                    },
                    onError(error) {
                        errors += error.message;
                        finish(70);
                    },
                    onExit() {
                        finish(130);
                    },
                };
            },
        },
    );
    const cancel = () => {
        if (active) void vscode.debug.stopDebugging(active);
        finish(130);
    };
    const cancellation = token.onCancellationRequested(cancel);
    const termination = vscode.debug.onDidTerminateDebugSession((session) => {
        if (session.id === active?.id) finish(130);
    });
    const timeout = debug
        ? undefined
        : setTimeout(() => {
              errors += "Test timed out after 60 seconds.";
              cancel();
          }, 60000);
    try {
        const started = await vscode.debug.startDebugging(
            vscode.workspace.getWorkspaceFolder(item.uri!),
            {
                type: "dotprolog",
                request: "launch",
                name: item.label,
                testRunId: id,
                test: item.label.slice(0, -2),
                ...(project ? { project } : { program: item.uri!.fsPath }),
                coverage: kind === vscode.TestRunProfileKind.Coverage,
                console: "internalConsole",
                internalConsoleOptions: debug
                    ? "openOnSessionStart"
                    : "neverOpen",
            },
            {
                noDebug: !debug,
                testRun: run,
                suppressDebugToolbar: !debug,
                suppressDebugView: !debug,
                suppressDebugStatusbar: !debug,
            },
        );
        if (!started) throw new Error("Could not launch " + item.label);
        if (token.isCancellationRequested) cancel();
        return { code: await result, errors };
    } finally {
        clearTimeout(timeout);
        termination.dispose();
        tracker.dispose();
        cancellation.dispose();
    }
}

export function registerTests(context: vscode.ExtensionContext) {
    const controller = vscode.tests.createTestController(
        "dotprolog",
        "DotProlog",
    );
    const details = new WeakMap<
        vscode.FileCoverage,
        vscode.StatementCoverage[]
    >();
    const lenses = new vscode.EventEmitter<void>();
    // Ask the language service for actual predicates, so a comment, call or
    // test with arguments cannot turn into a runnable test.
    async function discover(uri: vscode.Uri) {
        if (
            !vscode.workspace.isTrusted ||
            uri.scheme !== "file" ||
            !uri.fsPath.endsWith(".pl")
        )
            return;
        const id = uri.toString();
        const doc = vscode.workspace.textDocuments.find(
            (doc) => doc.uri.toString() === id,
        );
        const text =
            doc?.getText() ??
            Buffer.from(await vscode.workspace.fs.readFile(uri)).toString();
        if (!text.includes("test_")) {
            controller.items.delete(id);
            return;
        }
        const symbols = await vscode.commands.executeCommand<
            vscode.DocumentSymbol[]
        >("vscode.executeDocumentSymbolProvider", uri);
        const tests = (symbols ?? []).filter(
            (symbol) =>
                /(^|:)test_.*\/0$/.test(symbol.name) &&
                !symbol.name.endsWith("//0"),
        );
        if (!tests.length) {
            controller.items.delete(id);
            return;
        }
        const file =
            controller.items.get(id) ??
            controller.createTestItem(id, path.basename(uri.fsPath), uri);
        file.children.replace(
            tests.map((symbol) => {
                const item = controller.createTestItem(
                    symbol.name,
                    symbol.name,
                    uri,
                );
                item.range = symbol.selectionRange ?? symbol.range;
                return item;
            }),
        );
        controller.items.add(file);
    }

    async function refresh(token?: vscode.CancellationToken) {
        if (!vscode.workspace.isTrusted) return;
        for (const uri of await vscode.workspace.findFiles(
            "**/*.pl",
            "**/{bin,obj,node_modules,.git}/**",
        )) {
            if (token?.isCancellationRequested) return;
            await discover(uri).catch(() =>
                controller.items.delete(uri.toString()),
            );
        }
        lenses.fire();
    }
    controller.resolveHandler = async (item) => {
        if (!item) await refresh();
    };
    controller.refreshHandler = refresh;

    async function runTests(
        request: vscode.TestRunRequest,
        token: vscode.CancellationToken,
    ) {
        checkTrust();
        const run = controller.createTestRun(request);
        const combined = new vscode.CancellationTokenSource();
        const cancelled = token.onCancellationRequested(() =>
            combined.cancel(),
        );
        const stopped = run.token.onCancellationRequested(() =>
            combined.cancel(),
        );
        if (token.isCancellationRequested || run.token.isCancellationRequested)
            combined.cancel();
        token = combined.token;
        const selected: vscode.TestItem[] = [];
        const coverage: Coverage = new Map();
        const collect = (item: vscode.TestItem) => {
            if (request.exclude?.includes(item)) return;
            if (item.children.size) item.children.forEach(collect);
            else if (item.parent) selected.push(item);
        };
        try {
            if (!request.include && !controller.items.size)
                await refresh(token);
            (request.include ?? controller.items).forEach(collect);
            for (const item of selected) run.enqueued(item);
            for (const item of selected) {
                if (token.isCancellationRequested) {
                    run.skipped(item);
                    continue;
                }
                run.started(item);
                const start = Date.now();
                try {
                    const project = await startupProject(
                        context,
                        item.uri!.fsPath,
                    );
                    const { code, errors } = await execute(
                        item,
                        run,
                        request.profile!.kind,
                        token,
                        coverage,
                        project,
                    );
                    const duration = Date.now() - start;
                    if (token.isCancellationRequested) run.skipped(item);
                    else if (code === 0) run.passed(item, duration);
                    else {
                        const message = new vscode.TestMessage(
                            errors ||
                                item.label + " failed (exit " + code + ").",
                        );
                        if (item.range)
                            message.location = new vscode.Location(
                                item.uri!,
                                item.range,
                            );
                        run.failed(item, message, duration);
                    }
                } catch (error) {
                    run.errored(
                        item,
                        new vscode.TestMessage(String(error)),
                        Date.now() - start,
                    );
                }
            }
            for (const [file, lines] of coverage) {
                const statements = Array.from(
                    lines,
                    ([line, hit]) =>
                        new vscode.StatementCoverage(
                            hit,
                            new vscode.Position(line - 1, 0),
                        ),
                );
                const summary = vscode.FileCoverage.fromDetails(
                    vscode.Uri.file(file),
                    statements,
                );
                details.set(summary, statements);
                run.addCoverage(summary);
            }
        } finally {
            stopped.dispose();
            cancelled.dispose();
            combined.dispose();
            run.end();
        }
    }
    const profiles = ["Run", "Debug", "Coverage"].map((title, index) => {
        const kind = [
            vscode.TestRunProfileKind.Run,
            vscode.TestRunProfileKind.Debug,
            vscode.TestRunProfileKind.Coverage,
        ][index];
        const profile = controller.createRunProfile(
            "DotProlog " + title,
            kind,
            runTests,
            true,
        );
        if (index === 2)
            profile.loadDetailedCoverage = async (_, file) =>
                details.get(file) ?? [];
        return profile;
    });
    const watcher = vscode.workspace.createFileSystemWatcher("**/*.pl");
    const update = (uri: vscode.Uri) =>
        void discover(uri).then(
            () => lenses.fire(),
            () => {},
        );
    context.subscriptions.push(
        controller,
        lenses,
        watcher,
        watcher.onDidCreate(update),
        watcher.onDidChange(update),
        watcher.onDidDelete((uri) => controller.items.delete(uri.toString())),
        vscode.workspace.onDidOpenTextDocument((doc) => {
            if (
                doc.languageId === "dotprolog" &&
                doc.getText().includes("test_")
            )
                update(doc.uri);
        }),
        vscode.languages.registerCodeLensProvider("dotprolog", {
            onDidChangeCodeLenses: lenses.event,
            async provideCodeLenses(doc) {
                if (!doc.getText().includes("test_")) return [];
                await discover(doc.uri);
                const result: vscode.CodeLens[] = [];
                controller.items
                    .get(doc.uri.toString())
                    ?.children.forEach((item) => {
                        for (const [index, title] of [
                            "Run Test",
                            "Debug Test",
                        ].entries())
                            result.push(
                                new vscode.CodeLens(item.range!, {
                                    title,
                                    command: "dotprolog.runTest",
                                    arguments: [
                                        doc.uri.toString(),
                                        item.id,
                                        index,
                                    ],
                                }),
                            );
                    });
                return result;
            },
        }),
        vscode.commands.registerCommand(
            "dotprolog.runTest",
            async (file: string, id: string, index: number) => {
                checkTrust();
                const item = controller.items.get(file)?.children.get(id);
                if (!item || !profiles[index])
                    throw new Error("Refresh DotProlog tests first.");
                const source = new vscode.CancellationTokenSource();
                try {
                    await runTests(
                        new vscode.TestRunRequest(
                            [item],
                            undefined,
                            profiles[index],
                        ),
                        source.token,
                    );
                } finally {
                    source.dispose();
                }
            },
        ),
    );
}
