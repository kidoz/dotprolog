import { resolveDotnet, serverCommand } from "./dotnet";
import { descriptor } from "./compiled";
import * as fs from "node:fs/promises";
import * as path from "node:path";
import * as vscode from "vscode";
import { registerTerminals } from "./terminals";
import { registerTests } from "./testing";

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

export function checkTrust() {
    if (!vscode.workspace.isTrusted)
        throw new Error(
            "Trust this workspace before running or debugging Prolog.",
        );
}

export function activeFile() {
    const doc = vscode.window.activeTextEditor?.document;
    if (doc?.languageId !== "dotprolog" || doc.uri.scheme !== "file")
        throw new Error("Open a saved Prolog source file first.");
    return doc.uri.fsPath;
}

export async function saveSources(file: string) {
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

const settings = () => vscode.workspace.getConfiguration("dotprolog");
const projects = async () =>
    (
        await vscode.workspace.findFiles(
            "**/*.dplproj",
            "**/{bin,obj,node_modules,.git}/**",
        )
    )
        .map((uri) => uri.fsPath)
        .sort();

export async function startupProject(
    context: vscode.ExtensionContext,
    source?: string,
    required = false,
) {
    checkTrust();
    if (source?.toLowerCase().endsWith(".dplproj")) return source;
    const selected = settings().get("project", "");
    if (selected) {
        if (path.isAbsolute(selected)) return selected;
        const folders = vscode.workspace.workspaceFolders;
        if (folders?.length !== 1)
            throw new Error("Select an absolute DotProlog project path.");
        return path.resolve(folders[0].uri.fsPath, selected);
    }
    const files = await projects();
    const remembered = context.workspaceState.get<string>("startupProject");
    if (
        remembered &&
        files.includes(remembered) &&
        (required ||
            !source ||
            source.startsWith(path.dirname(remembered) + path.sep))
    )
        return remembered;
    const nearby = source
        ? files.filter((file) =>
              source.startsWith(path.dirname(file) + path.sep),
          )
        : [];
    const closest = nearby.sort(
        (a, b) => path.dirname(b).length - path.dirname(a).length,
    )[0];
    if (
        closest &&
        nearby.filter((file) => path.dirname(file) === path.dirname(closest))
            .length === 1
    )
        return closest;
    if (!required && source && !closest) return;
    const options = nearby.length ? nearby : files;
    if (options.length === 1) return options[0];
    if (!options.length) {
        if (required)
            throw new Error("Open a folder containing a .dplproj project.");
        return;
    }
    const choice = await vscode.window.showQuickPick(options, {
        placeHolder: "Select the startup project for this workspace",
    });
    if (!choice) throw new vscode.CancellationError();
    await context.workspaceState.update("startupProject", choice);
    return choice;
}

// Launch the shipped binary independently of the configurable language server.
// Native VSIXs can run and debug source files without an installed .NET tool.
export async function host(context: vscode.ExtensionContext, project = false) {
    return serverCommand(
        await bundledServer(context),
        settings().get("dotnetPath", "dotnet"),
        project,
    );
}

async function run(context: vscode.ExtensionContext, project: boolean) {
    checkTrust();
    const config = vscode.workspace.getConfiguration("dotprolog");
    const file = project
        ? await startupProject(
              context,
              vscode.window.activeTextEditor?.document.fileName,
              true,
          )
        : activeFile();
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
              command: resolveDotnet(config.get("dotnetPath", "dotnet")),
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

function sdkTask(file: string, action: string, dotnet: string) {
    const config = settings();
    const configuration = config.get("configuration", "Debug");
    const args = [action === "rebuild" ? "build" : action, file];
    if (action !== "restore") args.push("--configuration", configuration);
    if (action === "rebuild") args.push("--no-incremental");
    const task = new vscode.Task(
        { type: "dotprolog", file, action },
        vscode.workspace.getWorkspaceFolder(vscode.Uri.file(file)) ??
            vscode.TaskScope.Global,
        action + " " + path.basename(file),
        "DotProlog",
        new vscode.ProcessExecution(dotnet, args, { cwd: path.dirname(file) }),
        "$msCompile",
    );
    if (action === "build") task.group = vscode.TaskGroup.Build;
    return task;
}

function profile(project: string): vscode.DebugConfiguration {
    return {
        type: "dotprolog",
        request: "launch",
        name: "DotProlog: " + vscode.workspace.asRelativePath(project),
        project,
    };
}

export function registerExecution(context: vscode.ExtensionContext) {
    let last: vscode.DebugConfiguration | undefined;
    const actions = ["build", "rebuild", "clean", "restore"];
    const start = (config: vscode.DebugConfiguration) => {
        checkTrust();
        const file = config.project ?? config.program;
        return vscode.debug.startDebugging(
            file
                ? vscode.workspace.getWorkspaceFolder(vscode.Uri.file(file))
                : undefined,
            config,
        );
    };
    const buildLog = vscode.window.createOutputChannel("DotProlog Build");
    context.subscriptions.push(buildLog);
    registerTerminals(context);
    registerTests(context);
    context.subscriptions.push(
        vscode.commands.registerCommand("dotprolog.runFile", () =>
            run(context, false),
        ),
        vscode.commands.registerCommand("dotprolog.runProject", () =>
            run(context, true),
        ),
        vscode.commands.registerCommand("dotprolog.debugFile", () =>
            start({
                type: "dotprolog",
                request: "launch",
                name: "DotProlog: Current File",
                program: activeFile(),
            }),
        ),
        vscode.commands.registerCommand(
            "dotprolog.debugProject",
            async (uri?: vscode.Uri) => {
                const project = await startupProject(
                    context,
                    uri?.fsPath ??
                        vscode.window.activeTextEditor?.document.fileName,
                    true,
                );
                if (project) return start(profile(project));
            },
        ),
        ...["sdk", "mixed", "il", "native"].map((target) =>
            vscode.commands.registerCommand(
                "dotprolog.debug." + target,
                async () => {
                    checkTrust();
                    const file =
                        vscode.window.activeTextEditor?.document.fileName;
                    const project =
                        target === "il"
                            ? undefined
                            : await startupProject(
                                  context,
                                  file,
                                  target !== "native",
                              );
                    const config = project
                        ? profile(project)
                        : {
                              type: "dotprolog",
                              request: "launch",
                              name: "DotProlog: " + target,
                              program: activeFile(),
                          };
                    return start({
                        ...config,
                        target: target === "mixed" ? "sdk" : target,
                        attachManaged: target === "mixed",
                    });
                },
            ),
        ),
        vscode.commands.registerCommand("dotprolog.runLast", () => {
            if (!last) throw new Error("Start a DotProlog session first.");
            return start({ ...last });
        }),
        ...["nextSolution", "nextFailure", "nextRedo", "nextClause"].map(
            (command) =>
                vscode.commands.registerCommand(
                    "dotprolog." + command,
                    async () => {
                        const session = vscode.debug.activeDebugSession;
                        if (session?.type === "dotprolog") {
                            await session.customRequest(command, {
                                threadId: 1,
                            });
                        }
                    },
                ),
        ),
        vscode.commands.registerCommand("dotprolog.trace", async () => {
            const session = vscode.debug.activeDebugSession;
            if (session?.type !== "dotprolog") return;
            const predicate = await vscode.window.showInputBox({
                prompt: "Enter name/arity, leave blank for all predicates or enter off to stop tracing",
            });
            if (predicate === undefined) return;
            await session.customRequest("dotprolog/trace", {
                enabled: predicate !== "off",
                predicate:
                    predicate === "off"
                        ? undefined
                        : predicate.trim() || undefined,
            });
            if (predicate !== "off")
                await vscode.commands.executeCommand(
                    "workbench.debug.action.focusRepl",
                );
        }),
        vscode.tasks.registerTaskProvider("dotprolog", {
            async provideTasks() {
                if (!vscode.workspace.isTrusted) return [];
                const files = await projects();
                if (!files.length) return [];
                const dotnet = resolveDotnet(
                    settings().get("dotnetPath", "dotnet"),
                );
                return files.flatMap((file) =>
                    actions.map((action) => sdkTask(file, action, dotnet)),
                );
            },
            resolveTask(task) {
                checkTrust();
                const { file, action } = task.definition;
                if (
                    typeof file === "string" &&
                    path.isAbsolute(file) &&
                    file.endsWith(".dplproj") &&
                    actions.includes(action)
                )
                    return sdkTask(
                        file,
                        action,
                        resolveDotnet(settings().get("dotnetPath", "dotnet")),
                    );
            },
        }),
        vscode.debug.registerDebugConfigurationProvider(
            "dotprolog",
            {
                async provideDebugConfigurations(folder) {
                    if (!vscode.workspace.isTrusted) return [];
                    return (await projects())
                        .filter(
                            (file) =>
                                !folder ||
                                vscode.workspace.getWorkspaceFolder(
                                    vscode.Uri.file(file),
                                ) === folder,
                        )
                        .map(profile);
                },
            },
            vscode.DebugConfigurationProviderTriggerKind.Dynamic,
        ),
        vscode.debug.registerDebugConfigurationProvider("dotprolog", {
            async resolveDebugConfiguration(_folder, config) {
                checkTrust();
                if (!config.type) {
                    config.type = "dotprolog";
                    config.request = "launch";
                    config.name = "DotProlog";
                }
                if (
                    !["source", "sdk", "il", "native"].includes(
                        config.target ?? "source",
                    )
                )
                    throw new Error("Unknown DotProlog launch target.");
                if (
                    config.attachManaged &&
                    !["sdk", "il"].includes(config.target)
                )
                    throw new Error(
                        "Managed attach requires an SDK or IL target.",
                    );
                if (config.target === "il" && !config.program)
                    config.program = activeFile();
                if (!config.program && !config.project) {
                    const doc = vscode.window.activeTextEditor?.document;
                    const project = await startupProject(
                        context,
                        doc?.languageId === "dotprolog" ||
                            doc?.fileName.endsWith(".dplproj")
                            ? doc.fileName
                            : undefined,
                    );
                    if (project) {
                        config.project = project;
                        if (config.name === "DotProlog")
                            config.name = profile(project).name;
                    } else config.program = activeFile();
                }
                config.configuration ??= settings().get(
                    "configuration",
                    "Debug",
                );
                config.mode ??= settings().get("mode", "modern");
                config.console ??= settings().get("console", "auto");
                if (config.console === "auto")
                    config.console =
                        config.project && !config.test
                            ? "integratedTerminal"
                            : "internalConsole";
                config.internalConsoleOptions ??=
                    config.console === "integratedTerminal"
                        ? "neverOpen"
                        : "openOnSessionStart";
                return config;
            },
            async resolveDebugConfigurationWithSubstitutedVariables(
                folder,
                config,
            ) {
                checkTrust();
                for (const key of ["program", "project", "cwd", "stdin"]) {
                    const value = config[key];
                    if (value === undefined) continue;
                    if (
                        typeof value !== "string" ||
                        !value ||
                        (!path.isAbsolute(value) && !folder)
                    )
                        throw new Error("Invalid " + key + " path.");
                    config[key] = path.resolve(
                        folder?.uri.fsPath ?? ".",
                        value,
                    );
                }
                if (config.project && !/\.dplproj$/i.test(config.project))
                    throw new Error("Set project to a .dplproj file.");
                if (config.program && !/\.pl$/i.test(config.program))
                    throw new Error("Set program to a .pl entry file.");
                if (config.project) await saveSources(config.project);
                if (config.program) await saveSources(config.program);
                config.cwd ??= path.dirname(config.project ?? config.program);
                if (!config.test) last = { ...config };
                return config;
            },
        }),
        vscode.debug.registerDebugAdapterDescriptorFactory("dotprolog", {
            async createDebugAdapterDescriptor(session) {
                checkTrust();
                const start = await host(
                    context,
                    !!session.configuration.project,
                );
                return descriptor(context, session, start, buildLog);
            },
        }),
        vscode.languages.registerInlineValuesProvider("dotprolog", {
            provideInlineValues(document, range, ctx) {
                const values: vscode.InlineValue[] = [];
                for (
                    let line = range.start.line;
                    line <=
                    Math.min(ctx.stoppedLocation.start.line, range.end.line);
                    line++
                ) {
                    const text = document.lineAt(line).text;
                    for (const match of text.matchAll(/\b[A-Z_]\w*\b/g)) {
                        if (match[0] === "_") continue;
                        values.push(
                            new vscode.InlineValueVariableLookup(
                                new vscode.Range(
                                    line,
                                    match.index!,
                                    line,
                                    match.index! + match[0].length,
                                ),
                                match[0],
                                true,
                            ),
                        );
                    }
                }
                return values;
            },
        }),
    );
}
