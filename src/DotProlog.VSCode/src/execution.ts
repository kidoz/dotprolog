import * as fs from "node:fs/promises";
import * as path from "node:path";
import * as vscode from "vscode";

export async function bundledServer(context: vscode.ExtensionContext) {
    const native = context.asAbsolutePath(
        path.join(
            "bin",
            "server",
            process.platform === "win32"
                ? "dotprolog-lsp.exe"
                : "dotprolog-lsp",
        ),
    );
    return fs.access(native).then(
        () => native,
        () => context.asAbsolutePath("bin/server/dotprolog-lsp.dll"),
    );
}

function checkTrust() {
    if (!vscode.workspace.isTrusted)
        throw new Error(
            "Trust this workspace before running or debugging Prolog.",
        );
}

function activeFile() {
    const doc = vscode.window.activeTextEditor?.document;
    if (doc?.languageId !== "dotprolog" || doc.uri.scheme !== "file")
        throw new Error("Open a saved Prolog source file first.");
    return doc.uri.fsPath;
}

async function saveSources(file: string) {
    for (const doc of vscode.workspace.textDocuments) {
        if (
            doc.isDirty &&
            doc.uri.scheme === "file" &&
            (doc.fileName === file ||
                (file.toLowerCase().endsWith(".dplproj") &&
                    doc.fileName.startsWith(path.dirname(file) + path.sep) &&
                    /\.(pl|dpli|dplmap)$/i.test(doc.fileName))) &&
            !(await doc.save())
        )
            throw new Error(`Could not save ${doc.fileName}.`);
    }
}

async function projectPath(config: vscode.WorkspaceConfiguration) {
    const selected = config.get("project", "");
    if (selected) {
        if (path.isAbsolute(selected)) return selected;
        const folders = vscode.workspace.workspaceFolders;
        if (folders?.length !== 1)
            throw new Error("Select an absolute DotProlog project path.");
        return path.resolve(folders[0].uri.fsPath, selected);
    }
    const projects = await vscode.workspace.findFiles(
        "**/*.dplproj",
        "**/{bin,obj,node_modules,.git}/**",
    );
    if (projects.length === 0)
        throw new Error("Open a folder containing a .dplproj project.");
    if (projects.length === 1) return projects[0].fsPath;
    return vscode.window.showQuickPick(projects.map((p) => p.fsPath).sort(), {
        placeHolder: "Run DotProlog project",
    });
}

// Launch the shipped binary independently of the configurable language server.
// Native VSIXs can run and debug source files without an installed .NET tool.
async function host(context: vscode.ExtensionContext) {
    const file = await bundledServer(context);
    const dotnet =
        vscode.workspace
            .getConfiguration("dotprolog")
            .get("dotnetPath", "dotnet") || "dotnet";
    return file.endsWith(".dll")
        ? { command: dotnet, args: [file] }
        : { command: file, args: [] };
}

async function run(context: vscode.ExtensionContext, project: boolean) {
    checkTrust();
    const config = vscode.workspace.getConfiguration("dotprolog");
    const file = project ? await projectPath(config) : activeFile();
    if (!file) return;
    if (
        !file.toLowerCase().endsWith(project ? ".dplproj" : ".pl") ||
        !(await fs.stat(file)).isFile()
    )
        throw new Error("Choose a DotProlog source file or project.");
    await saveSources(file);
    const mode = config.get("mode", "modern");
    const configuration = config.get("configuration", "Debug");
    if (
        !/^[A-Za-z0-9_.-]+$/.test(configuration) ||
        !["modern", "strict-iso"].includes(mode)
    )
        throw new Error("Invalid DotProlog configuration or mode.");
    const start = project
        ? {
              command: config.get("dotnetPath", "dotnet") || "dotnet",
              args: [
                  "run",
                  "--project",
                  file,
                  "--configuration",
                  configuration,
              ],
          }
        : await host(context);
    if (!project) start.args.push("--run-file", file, "--mode", mode);
    const task = new vscode.Task(
        { type: "dotprolog", file },
        vscode.workspace.getWorkspaceFolder(vscode.Uri.file(file)) ??
            vscode.TaskScope.Global,
        `Run ${path.basename(file)}`,
        "DotProlog",
        new vscode.ProcessExecution(start.command, start.args, {
            cwd: path.dirname(file),
        }),
    );
    task.presentationOptions = {
        focus: true,
        reveal: vscode.TaskRevealKind.Always,
        panel: vscode.TaskPanelKind.Dedicated,
    };
    await vscode.tasks.executeTask(task);
}

export function registerExecution(context: vscode.ExtensionContext) {
    context.subscriptions.push(
        vscode.commands.registerCommand("dotprolog.runFile", () =>
            run(context, false),
        ),
        vscode.commands.registerCommand("dotprolog.runProject", () =>
            run(context, true),
        ),
        vscode.debug.registerDebugConfigurationProvider("dotprolog", {
            resolveDebugConfiguration(_folder, config) {
                checkTrust();
                if (!config.type) {
                    config.type = "dotprolog";
                    config.request = "launch";
                    config.name = "DotProlog: Current File";
                }
                config.program ??= activeFile();
                config.mode ??= vscode.workspace
                    .getConfiguration("dotprolog")
                    .get("mode", "modern");
                config.internalConsoleOptions ??= "openOnSessionStart";
                return config;
            },
            async resolveDebugConfigurationWithSubstitutedVariables(
                folder,
                config,
            ) {
                checkTrust();
                if (
                    typeof config.program !== "string" ||
                    !config.program.toLowerCase().endsWith(".pl")
                )
                    throw new Error("Set program to a .pl entry file.");
                if (!path.isAbsolute(config.program)) {
                    if (!folder)
                        throw new Error("Use an absolute .pl file path.");
                    config.program = path.resolve(
                        folder.uri.fsPath,
                        config.program,
                    );
                }
                await saveSources(config.program);
                return config;
            },
        }),
        vscode.debug.registerDebugAdapterDescriptorFactory("dotprolog", {
            async createDebugAdapterDescriptor(session) {
                checkTrust();
                const start = await host(context);
                return new vscode.DebugAdapterExecutable(
                    start.command,
                    [...start.args, "--debug-adapter"],
                    {
                        cwd: path.dirname(session.configuration.program),
                    },
                );
            },
        }),
    );
}
