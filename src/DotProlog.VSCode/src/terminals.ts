import { spawn } from "node:child_process";
import * as path from "node:path";
import * as vscode from "vscode";
import {
    activeFile,
    checkTrust,
    host,
    saveSources,
    startupProject,
} from "./execution";

// Both the DAP process and the query host need complete lines, even when the
// terminal sends a paste, a history key or half a UTF-8 character at a time.
class LineTerminal implements vscode.Pseudoterminal {
    private readonly writes = new vscode.EventEmitter<string>();
    private readonly closes = new vscode.EventEmitter<number>();
    readonly onDidWrite = this.writes.event;
    readonly onDidClose = this.closes.event;
    private pending: string[] | undefined = [];
    private history: string[] = [];
    private index = 0;
    private line = "";
    private ended = false;
    completions: string[] = [];
    constructor(
        private submit: (line: string) => void,
        private interrupt: () => void,
    ) {}
    open() {
        for (const text of this.pending ?? []) this.writes.fire(text);
        this.pending = undefined;
    }
    write(text: string) {
        text = text.replace(/\r?\n/g, "\r\n");
        if (this.pending) this.pending.push(text);
        else this.writes.fire(text);
    }
    close() {
        if (!this.ended) this.interrupt();
    }
    end(code = 0) {
        if (this.ended) return;
        this.ended = true;
        this.closes.fire(code);
        this.writes.dispose();
        this.closes.dispose();
    }
    handleInput(data: string) {
        if (this.ended) return;
        if (data === "\x1b[A" || data === "\x1b[B") {
            this.index = Math.max(
                0,
                Math.min(
                    this.history.length,
                    this.index + (data.endsWith("A") ? -1 : 1),
                ),
            );
            this.write("\b \b".repeat(Array.from(this.line).length));
            this.line = this.history[this.index] ?? "";
            this.write(this.line);
            return;
        }
        if (data === "\t") {
            const word = /[a-z]\w*$/.exec(this.line)?.[0];
            if (!word) return;
            const matches = this.completions.filter((name) =>
                name.startsWith(word),
            );
            if (matches.length === 1)
                this.handleInput(matches[0].slice(word.length));
            else if (matches.length > 1)
                this.write("\n" + matches.join("  ") + "\n?- " + this.line);
            return;
        }
        if (data.startsWith("\x1b")) return;
        for (const key of data.replace(/\r\n/g, "\r")) {
            if (key === "\x03" || key === "\x04") {
                this.interrupt();
                return;
            }
            if (key === "\r" || key === "\n") {
                this.write("\r\n");
                if (this.line) this.history.push(this.line);
                if (this.history.length > 200) this.history.shift();
                this.index = this.history.length;
                this.submit(this.line);
                this.line = "";
            } else if (key === "\x7f" || key === "\b") {
                if (!this.line) continue;
                this.line = Array.from(this.line).slice(0, -1).join("");
                this.write("\b \b");
            } else if (key >= " ") {
                this.line += key;
                this.write(key);
            }
        }
    }
}

// Treat comma, disjunction and the clause neck as boundaries only outside
// argument lists and quoted atoms. Select text explicitly for multiline goals.
function goalAt(line: string, column: number) {
    let start = 0,
        depth = 0,
        quote = "";
    for (let i = 0; i < line.length; i++) {
        const c = line[i];
        if (quote) {
            if (c === "\\") i++;
            else if (c === quote) quote = "";
        } else if ("'\"".includes(c) || c === "\x60") quote = c;
        else if (c === "%") return line.slice(start, i);
        else if ("([{".includes(c)) depth++;
        else if (")]}".includes(c)) depth--;
        else if (depth === 0) {
            const width =
                line.startsWith(":-", i) || line.startsWith("->", i)
                    ? 2
                    : ",;".includes(c)
                      ? 1
                      : 0;
            if (width === 0) continue;
            if (column <= i) return line.slice(start, i);
            start = i + width;
            i += width - 1;
        }
    }
    return line.slice(start);
}

export function registerTerminals(context: vscode.ExtensionContext) {
    let current:
        | { terminal: vscode.Terminal; pty: LineTerminal; file?: string }
        | undefined;
    async function open(file?: string, reset = false) {
        checkTrust();
        if (current && !reset && (!file || current.file === file)) {
            current.terminal.show();
            return current;
        }
        const start = await host(context);
        const config = vscode.workspace.getConfiguration("dotprolog");
        const project = file ? await startupProject(context, file) : undefined;
        if (project) await saveSources(project);
        if (file) await saveSources(file);
        const args = [...start.args, "--repl"];
        if (project)
            args.push(
                "--project",
                project,
                "--configuration",
                config.get("configuration", "Debug"),
            );
        else {
            args.push("--mode", config.get("mode", "modern"));
            if (file) args.push("--file", file);
        }
        current?.terminal.dispose();
        const processHost = spawn(start.command, args, {
            cwd: file
                ? path.dirname(file)
                : vscode.workspace.workspaceFolders?.[0]?.uri.fsPath,
            env: {
                ...process.env,
                DOTPROLOG_DOTNET_PATH:
                    config.get("dotnetPath", "dotnet") || "dotnet",
            },
        });
        const pty = new LineTerminal(
            (line) => processHost.stdin.write(line + "\n"),
            () => processHost.kill(),
        );
        pty.completions = [
            "member",
            "append",
            "findall",
            "assertz",
            "retract",
            "write",
            "writeln",
            "true",
            "fail",
        ];
        if (file)
            void vscode.commands
                .executeCommand<vscode.DocumentSymbol[]>(
                    "vscode.executeDocumentSymbolProvider",
                    vscode.Uri.file(file),
                )
                .then(
                    (symbols) => {
                        for (const symbol of symbols ?? []) {
                            const name = symbol.name
                                .split(":")
                                .pop()!
                                .split("/")[0];
                            if (!pty.completions.includes(name))
                                pty.completions.push(name);
                        }
                    },
                    () => {},
                );
        const terminal = vscode.window.createTerminal({
            name: "DotProlog REPL",
            pty,
        });
        current = { terminal, pty, file };
        processHost.stdout
            .setEncoding("utf8")
            .on("data", (text) => pty.write(text));
        processHost.stderr
            .setEncoding("utf8")
            .on("data", (text) => pty.write(text));
        processHost.stdin.on("error", (error) => pty.write(error.message));
        processHost.on(
            "error",
            (error) => void vscode.window.showErrorMessage(error.message),
        );
        processHost.on("close", (code) => {
            if (current?.pty === pty) current = undefined;
            pty.end(code ?? 130);
        });
        terminal.show();
        return current;
    }

    async function execute(selection: boolean) {
        checkTrust();
        const file = activeFile();
        const editor = vscode.window.activeTextEditor!;
        const doc = editor.document;
        const goal = (
            selection
                ? doc.getText(editor.selection)
                : goalAt(
                      doc.lineAt(editor.selection.active.line).text,
                      editor.selection.active.character,
                  )
        )
            .trim()
            .replace(/^\?-\s*/, "")
            .replace(/[,;]\s*$/, "")
            .replace(/\r?\n/g, " ");
        if (!goal) throw new Error("Select a Prolog goal first.");
        const { pty } = await open(file, doc.isDirty);
        pty.handleInput(goal + "\r");
    }
    context.subscriptions.push(
        { dispose: () => current?.terminal.dispose() },
        vscode.commands.registerCommand("dotprolog.repl", () =>
            open().then(() => {}),
        ),
        vscode.commands.registerCommand("dotprolog.consult", () =>
            open(activeFile(), true).then(() => {}),
        ),
        vscode.commands.registerCommand("dotprolog.querySelection", () =>
            execute(true),
        ),
        vscode.commands.registerCommand("dotprolog.queryLine", () =>
            execute(false),
        ),
        vscode.commands.registerCommand("dotprolog.reload", () =>
            open(current?.file, true).then(() => {}),
        ),
        vscode.debug.registerDebugAdapterTrackerFactory("dotprolog", {
            createDebugAdapterTracker(session) {
                if (
                    session.configuration.console !== "integratedTerminal" ||
                    !vscode.workspace.isTrusted
                )
                    return;
                const pty = new LineTerminal(
                    (line) => {
                        void session
                            .customRequest("dotprolog/input", { line })
                            .then(undefined, (error) =>
                                pty.write(String(error) + "\n"),
                            );
                    },
                    () => void vscode.debug.stopDebugging(session),
                );
                const terminal = vscode.window.createTerminal({
                    name: session.name,
                    pty,
                });
                terminal.show();
                return {
                    onDidSendMessage(message) {
                        if (
                            message.event === "output" &&
                            message.body.category !== "console"
                        )
                            pty.write(message.body.output);
                        if (message.event === "exited")
                            pty.end(message.body.exitCode);
                    },
                    onExit() {
                        pty.end();
                    },
                };
            },
        }),
    );
}
