import * as fs from "node:fs/promises";
import * as path from "node:path";
import * as vscode from "vscode";
import { LanguageClient, ReferencesRequest } from "vscode-languageclient/node";
import { launch, Settings } from "./launch";
import { importClrMethod } from "./clrImports";

let client: LanguageClient | undefined;
let pending: Promise<void> = Promise.resolve();
let disposed = false;
let relativeProjectClient = false;
let output: vscode.LogOutputChannel;

async function showContractReferences(
    uri: string,
    version: number,
    position: { line: number; character: number },
) {
    const active = client;
    if (!active || !vscode.workspace.isTrusted) return;
    const document = vscode.workspace.textDocuments.find(
        (doc) =>
            doc.languageId === "dotprolog-contract" &&
            doc.uri.scheme === "file" &&
            doc.uri.toString() === uri,
    );
    if (
        !document ||
        document.version !== version ||
        !Number.isSafeInteger(position?.line) ||
        !Number.isSafeInteger(position?.character) ||
        position.line < 0 ||
        position.character < 0
    )
        return;
    const origin = new vscode.Position(position.line, position.character);
    if (!document.validatePosition(origin).isEqual(origin)) return;

    // Query the current sources on click, even when an edit left the count unchanged.
    const uses = await active.sendRequest(ReferencesRequest.type, {
        textDocument: { uri },
        position,
        context: { includeDeclaration: false },
    });
    if (client !== active || document.isClosed || document.version !== version)
        return;
    const locations = (uses ?? []).map((use) =>
        active.protocol2CodeConverter.asLocation(use),
    );
    await vscode.commands.executeCommand(
        "editor.action.showReferences",
        document.uri,
        origin,
        locations,
    );
    return locations.length;
}

export function activate(context: vscode.ExtensionContext) {
    disposed = false;
    output = vscode.window.createOutputChannel("DotProlog", { log: true });
    context.subscriptions.push(output);

    async function start() {
        const previous = client;
        client = undefined;
        relativeProjectClient = false;
        if (previous) {
            await previous.dispose();
        }
        if (disposed || !vscode.workspace.isTrusted) {
            output.appendLine(
                "Language services require a trusted workspace. Syntax highlighting remains available.",
            );
            return;
        }
        const config = vscode.workspace.getConfiguration("dotprolog");
        const settings: Settings = {
            serverPath: config.get("serverPath", ""),
            dotnetPath: config.get("dotnetPath", "dotnet"),
            project: config.get("project", ""),
            configuration: config.get("configuration", "Debug"),
            mode: config.get("mode", "modern"),
        };
        relativeProjectClient =
            !!settings.project && !path.isAbsolute(settings.project);
        const native = context.asAbsolutePath(
            path.join(
                "bin",
                "server",
                process.platform === "win32"
                    ? "dotprolog-lsp.exe"
                    : "dotprolog-lsp",
            ),
        );
        const bundled = await fs.access(native).then(
            () => native,
            () => context.asAbsolutePath("bin/server/dotprolog-lsp.dll"),
        );
        const command = launch(
            settings,
            bundled,
            (vscode.workspace.workspaceFolders ?? []).map(
                (folder) => folder.uri.fsPath,
            ),
        );
        const server = settings.serverPath || bundled;
        await fs.access(server);
        output.appendLine(
            `Starting ${server}${settings.project ? ` for ${settings.project}` : ` (${settings.mode})`}`,
        );
        const next = new LanguageClient(
            "dotprolog",
            "DotProlog",
            // Omitted transport uses stdio without appending the unsupported --stdio switch.
            { ...command, options: { ...command.options, shell: false } },
            {
                initializationOptions: {
                    fieldReferenceCodeLens: !!settings.project,
                    predicateReferenceCodeLens: !!settings.project,
                    recordReferenceCodeLens: !!settings.project,
                    constructorReferenceCodeLens: !!settings.project,
                },
                documentSelector: [
                    { scheme: "file", language: "dotprolog" },
                    { scheme: "untitled", language: "dotprolog" },
                    // Only the evaluated project knows which declarations belong together.
                    ...(settings.project
                        ? [{ scheme: "file", language: "dotprolog-contract" }]
                        : []),
                ],
                middleware: {
                    async provideImplementation(
                        document,
                        position,
                        token,
                        next,
                    ) {
                        const targets = await next(document, position, token);
                        if (!targets) return targets;
                        for (const target of Array.isArray(targets)
                            ? targets
                            : [targets]) {
                            const uri =
                                "targetUri" in target
                                    ? target.targetUri
                                    : target.uri;
                            if (
                                vscode.workspace.textDocuments.some(
                                    (doc) =>
                                        doc.uri.toString() === uri.toString() &&
                                        doc.isDirty,
                                )
                            )
                                return [];
                        }
                        return targets;
                    },
                },
                outputChannel: output,
                traceOutputChannel: output,
                connectionOptions: { maxRestartCount: 3 },
            },
        );
        client = next;
        try {
            await next.start();
        } catch (error) {
            client = undefined;
            await next
                .dispose()
                .catch((cleanup) =>
                    output.error("Server cleanup failed", cleanup),
                );
            throw error;
        }
    }

    function restart(): Promise<void> {
        // Serialize configuration changes and commands so old processes cannot outlive new ones.
        pending = pending
            .catch(() => {})
            .then(start)
            .catch((error) => {
                const message = `DotProlog could not start: ${error instanceof Error ? error.message : String(error)}. Check the server path and .NET installation.`;
                output.appendLine(message);
                console.error(message);
                void vscode.window
                    .showErrorMessage(message, "Show Output")
                    .then((action) => {
                        if (action) {
                            output.show();
                        }
                    });
                throw error;
            });
        return pending;
    }

    context.subscriptions.push(
        vscode.commands.registerCommand(
            "dotprolog.showFieldReferences",
            showContractReferences,
        ),
        vscode.commands.registerCommand(
            "dotprolog.showPredicateReferences",
            showContractReferences,
        ),
        vscode.commands.registerCommand(
            "dotprolog.showRecordReferences",
            showContractReferences,
        ),
        vscode.commands.registerCommand(
            "dotprolog.showConstructorReferences",
            showContractReferences,
        ),
        vscode.commands.registerCommand(
            "dotprolog.importClrMethod",
            async (
                uri?: string,
                version?: number,
                name?: string,
                arity?: number,
            ) => {
                try {
                    await importClrMethod(
                        () => client,
                        uri,
                        version,
                        name,
                        arity,
                    );
                } catch (error) {
                    void vscode.window.showErrorMessage(
                        error instanceof Error ? error.message : String(error),
                    );
                }
            },
        ),
        vscode.commands.registerCommand("dotprolog.restartServer", restart),
        vscode.commands.registerCommand("dotprolog.showOutput", () =>
            output.show(),
        ),
        vscode.commands.registerCommand("dotprolog.selectProject", async () => {
            if (!vscode.workspace.isTrusted) {
                void vscode.window.showInformationMessage(
                    "Trust this workspace before selecting a DotProlog project.",
                );
                return;
            }
            const projects = await vscode.workspace.findFiles(
                "**/*.dplproj",
                "**/{bin,obj,node_modules,.git}/**",
            );
            const selected = await vscode.window.showQuickPick(
                [
                    {
                        label: "Loose files",
                        description: "Use the configured language mode",
                        project: "",
                    },
                    ...projects
                        .sort((a, b) => a.fsPath.localeCompare(b.fsPath))
                        .map((uri) => ({
                            label: path.basename(uri.fsPath),
                            description: vscode.workspace.asRelativePath(uri),
                            project: uri.fsPath,
                        })),
                ],
                { placeHolder: "Select one project for this window" },
            );
            if (selected) {
                await vscode.workspace
                    .getConfiguration("dotprolog")
                    .update(
                        "project",
                        selected.project,
                        vscode.workspace.workspaceFolders
                            ? vscode.ConfigurationTarget.Workspace
                            : vscode.ConfigurationTarget.Global,
                    );
            }
        }),
        vscode.workspace.onDidChangeConfiguration((event) => {
            if (event.affectsConfiguration("dotprolog")) {
                void restart().catch(() => {});
            }
        }),
        vscode.workspace.onDidChangeWorkspaceFolders(() => {
            if (relativeProjectClient) {
                void restart().catch(() => {});
            }
        }),
        vscode.workspace.onDidGrantWorkspaceTrust(() => {
            void restart().catch(() => {});
        }),
    );
    void restart().catch(() => {});
    return {
        ready: () => pending,
        serverPid: () => client?.serverProcess?.pid,
    };
}

export async function deactivate() {
    disposed = true;
    await pending.catch(() => {});
    const previous = client;
    client = undefined;
    await previous?.dispose();
}
