import { resolveDotnet } from "./dotnet";
import { spawn } from "node:child_process";
import * as fs from "node:fs/promises";
import * as os from "node:os";
import * as path from "node:path";
import * as vscode from "vscode";
import {
    StreamMessageReader,
    StreamMessageWriter,
    type Message,
} from "vscode-jsonrpc/node";

type Launch = { command: string; args: string[]; temporary?: string };

async function build(
    command: string,
    args: string[],
    cwd: string,
    log: vscode.OutputChannel,
    token: vscode.CancellationToken,
) {
    return new Promise<string>((resolve, reject) => {
        const child = spawn(command, args, {
            cwd,
            windowsHide: true,
            env: {
                ...process.env,
                DOTNET_NOLOGO: "1",
                MSBUILDDISABLENODEREUSE: "1",
            },
        });
        let tail = "";
        child.stdout.setEncoding("utf8").on("data", (chunk: string) => {
            log.append(chunk);
            tail = (tail + chunk).slice(-8192);
        });
        child.stderr.setEncoding("utf8").on("data", (text) => log.append(text));
        child.stdin.end();
        const cancel = token.onCancellationRequested(() => child.kill());
        child.on("error", reject);
        child.on("close", (code) => {
            cancel.dispose();
            if (token.isCancellationRequested)
                reject(new vscode.CancellationError());
            else if (code !== 0) {
                log.show();
                reject(
                    new Error(
                        "DotProlog build failed. See DotProlog Build in Output.",
                    ),
                );
            } else resolve(tail.trim().split(/\r?\n/).pop() ?? "");
        });
    });
}

async function compiled(
    context: vscode.ExtensionContext,
    config: vscode.DebugConfiguration,
    dotnet: string,
    log: vscode.OutputChannel,
): Promise<Launch> {
    const native = config.target === "native";
    if (config.attachManaged && native)
        throw new Error("Managed attach requires an SDK or IL target.");
    if (config.attachManaged) {
        const csharp = vscode.extensions.getExtension("ms-dotnettools.csharp");
        if (!csharp)
            throw new Error(
                "Install Microsoft's C# extension for a mixed session.",
            );
        await csharp.activate();
    }
    if (config.target === "sdk" && !config.project)
        throw new Error("SDK debugging requires an executable .dplproj.");
    if (config.target === "il" && config.project)
        throw new Error(
            "Use program alone for direct IL, or select the SDK target for a project.",
        );
    if (config.project && config.program)
        throw new Error(
            "Compiled projects use the SDK entry point. Remove program.",
        );
    if (!/^[A-Za-z0-9_.-]+$/.test(config.configuration))
        throw new Error("Invalid build configuration.");
    const temp = await fs.mkdtemp(path.join(os.tmpdir(), "dotprolog-"));
    const cwd = path.dirname(config.project ?? config.program);
    try {
        return await vscode.window.withProgress(
            {
                location: vscode.ProgressLocation.Notification,
                title: native
                    ? "Publishing DotProlog NativeAOT application"
                    : "Compiling DotProlog debug application",
                cancellable: true,
            },
            async (_, token) => {
                log.appendLine(
                    "Building " + (config.project ?? config.program),
                );
                let application: string;
                if (config.project) {
                    const result = await build(
                        dotnet,
                        [
                            native ? "publish" : "build",
                            config.project,
                            "-c",
                            config.configuration,
                            "-nr:false",
                            "-p:DotPrologDebug=true",
                            "-getProperty:DotPrologDebugTarget",
                            ...(native
                                ? [
                                      "-t:Publish",
                                      "-p:PublishAot=true",
                                      "-o",
                                      temp,
                                  ]
                                : ["-t:Build"]),
                        ],
                        cwd,
                        log,
                        token,
                    );
                    if (!path.isAbsolute(result) || !result.endsWith(".dll"))
                        throw new Error(
                            "Use a DotProlog SDK with compiled debugging and an executable project.",
                        );
                    application = native
                        ? path.join(temp, path.basename(result, ".dll"))
                        : result;
                } else {
                    const directory = path.join(temp, "il");
                    await build(
                        dotnet,
                        [
                            context.asAbsolutePath("bin/compiler/plc.dll"),
                            config.program,
                            "--debug",
                            "--output",
                            directory,
                            "--mode",
                            config.mode,
                            ...(native ? ["--aot"] : []),
                        ],
                        cwd,
                        log,
                        token,
                    );
                    application = native
                        ? path.join(directory, "native", "PrologProgram")
                        : path.join(directory, "PrologProgram.dll");
                }
                if (native && process.platform === "win32")
                    application += ".exe";
                await fs.access(application);
                return {
                    command: native ? application : dotnet,
                    args: native ? [] : [application],
                    temporary: temp,
                };
            },
        );
    } catch (error) {
        await fs.rm(temp, { recursive: true, force: true });
        throw error;
    }
}

// Hold the Prolog worker at configurationDone until the CLR debugger has
// installed its own breakpoints. Each adapter owns its own stop and resume.
async function attach(session: vscode.DebugSession, pid: number) {
    const ready = new Promise<void>((resolve, reject) => {
        const timeout = setTimeout(
            () => done(new Error("Timed out attaching the C# debugger.")),
            60000,
        );
        const closed = vscode.debug.onDidTerminateDebugSession((ended) => {
            if (ended.id === session.id)
                done(new Error("Prolog session ended during attach."));
        });
        const tracker = vscode.debug.registerDebugAdapterTrackerFactory(
            "coreclr",
            {
                createDebugAdapterTracker(child) {
                    if (child.parentSession?.id !== session.id) return;
                    return {
                        onDidSendMessage(message) {
                            if (message.type !== "response") return;
                            if (
                                message.command === "configurationDone" &&
                                message.success
                            )
                                done();
                            if (
                                ["attach", "configurationDone"].includes(
                                    message.command,
                                ) &&
                                !message.success
                            )
                                done(
                                    new Error(
                                        message.message ??
                                            "Managed attach failed.",
                                    ),
                                );
                        },
                        onExit() {
                            done(
                                new Error(
                                    "Managed debugger exited before attaching.",
                                ),
                            );
                        },
                        onError: done,
                    };
                },
            },
        );
        function done(error?: Error) {
            clearTimeout(timeout);
            closed.dispose();
            tracker.dispose();
            if (error) reject(error);
            else resolve();
        }
        void vscode.debug
            .startDebugging(
                session.workspaceFolder,
                {
                    type: "coreclr",
                    request: "attach",
                    processId: pid,
                    name: session.name + " (.NET)",
                    justMyCode: session.configuration.justMyCode ?? true,
                },
                { parentSession: session, suppressSaveBeforeStart: true },
            )
            .then((started) => {
                if (!started) done(new Error("Managed attach cancelled."));
            }, done);
    });
    await ready;
    await session.customRequest("dotprolog/attached");
}

export async function descriptor(
    context: vscode.ExtensionContext,
    session: vscode.DebugSession,
    source: Launch & { dotnet?: string },
    log: vscode.OutputChannel,
) {
    const config = session.configuration;
    let dotnet = source.dotnet;
    let start: Launch = source;
    if (config.target && config.target !== "source") {
        dotnet ??= resolveDotnet(
            vscode.workspace
                .getConfiguration("dotprolog")
                .get("dotnetPath", "dotnet"),
        );
        start = await compiled(context, config, dotnet, log);
    }
    const options = {
        cwd: config.cwd,
        env: { ...config.env, DOTPROLOG_DOTNET_PATH: dotnet },
    };
    const args = [...start.args, "--debug-adapter"];
    // VS Code 1.91 can report a late $acceptDAExit for an already disposed
    // executable adapter. Own that lifecycle here, just as for mixed sessions.
    if (!start.temporary && !vscode.version.startsWith("1.91."))
        return new vscode.DebugAdapterExecutable(start.command, args, options);
    const child = spawn(start.command, args, {
        cwd: config.cwd,
        env: { ...process.env, ...options.env },
        windowsHide: true,
    });
    const outgoing = new vscode.EventEmitter<vscode.DebugProtocolMessage>();
    const reader = new StreamMessageReader(child.stdout);
    const writer = new StreamMessageWriter(child.stdin);
    let ended = false;
    const fail = (error: unknown) => {
        if (ended) return;
        log.appendLine("Debugger error: " + String(error));
        ended = true;
        void vscode.window.showErrorMessage(
            "DotProlog debugger: " + String(error),
        );
        outgoing.fire({ type: "event", event: "terminated", seq: 0 });
        child.kill();
    };
    child.on("error", fail);
    child.stderr.setEncoding("utf8").on("data", (text) => log.append(text));
    child.on("close", (code) => {
        if (!ended)
            fail(
                new Error(
                    "Debug application closed unexpectedly (exit " +
                        code +
                        ").",
                ),
            );
        if (start.temporary)
            void fs
                .rm(start.temporary, {
                    recursive: true,
                    force: true,
                    maxRetries: 4,
                })
                .catch((error) => log.appendLine(String(error)));
    });
    reader.onError(fail);
    writer.onError(([error]) => fail(error));
    reader.listen((message: Message & { event?: string }) => {
        if (message.event === "terminated") ended = true;
        if (
            message.event === "dotprolog/attach" &&
            child.pid &&
            config.attachManaged
        )
            void attach(session, child.pid).catch(fail);
        outgoing.fire(message);
    });
    return new vscode.DebugAdapterInlineImplementation({
        onDidSendMessage: outgoing.event,
        handleMessage(message) {
            void writer.write(message as Message).catch(fail);
        },
        dispose() {
            ended = true;
            child.stdin.end();
            if (child.exitCode === null)
                setTimeout(() => {
                    if (child.exitCode === null) child.kill();
                }, 1000).unref();
            reader.dispose();
            writer.dispose();
            outgoing.dispose();
        },
    });
}
