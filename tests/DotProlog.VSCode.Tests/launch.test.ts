import assert from "node:assert/strict";
import { test } from "node:test";
import { mkdtempSync, rmSync, writeFileSync } from "node:fs";
import path from "node:path";
import { launch, Settings } from "../../src/DotProlog.VSCode/src/launch";

const settings: Settings = {
    serverPath: "",
    dotnetPath: "dotnet",
    project: "",
    configuration: "Debug",
    mode: "modern",
};
const dll = path.resolve("folder with spaces/dotprolog-lsp.dll");
const serverOptions = (dotnetPath: string) => ({
    env: { ...process.env, DOTPROLOG_DOTNET_PATH: dotnetPath },
});

test("managed loose files use an argument array and the selected mode", () => {
    const start = launch({ ...settings, mode: "strict-iso" }, dll, []);
    assert.ok(path.isAbsolute(start.command));
    assert.deepEqual(start.args, [dll, "--mode", "strict-iso"]);
    assert.deepEqual(start.options, serverOptions(start.command));
});

test("bare dotnet names require an absolute PATH entry even for native project evaluation", () => {
    const original = process.env.PATH;
    const project = path.resolve("App.dplproj");
    const server = path.resolve("dotprolog-lsp");
    const dir = mkdtempSync(path.resolve("lookup test "));
    const filename = process.platform === "win32" ? "custom.EXE" : "custom";
    const executable = path.join(dir, filename);
    try {
        writeFileSync(executable, "", { mode: 0o700 });
        process.env.PATH = ["", ".", path.relative(".", dir)].join(
            path.delimiter,
        );
        const dotnetPath = "custom";
        for (const file of [dll, server]) {
            assert.throws(
                () => launch({ ...settings, dotnetPath, project }, file, []),
                /PATH/,
            );
        }
        assert.equal(launch(settings, server, []).command, server);
        process.env.PATH += path.delimiter + dir;
        for (const name of [dotnetPath, filename]) {
            const start = launch(
                { ...settings, dotnetPath: name, project },
                dll,
                [],
            );
            assert.equal(start.command.toLowerCase(), executable.toLowerCase());
            assert.equal(
                start.options.env.DOTPROLOG_DOTNET_PATH,
                start.command,
            );
        }
    } finally {
        if (original === undefined) delete process.env.PATH;
        else process.env.PATH = original;
        rmSync(dir, { recursive: true, force: true });
    }
});

test("project arguments omit mode and resolve paths against the workspace", () => {
    const folder = path.resolve("workspace with spaces");
    const dotnetPath = path.resolve("custom dotnet/dotnet");
    assert.deepEqual(
        launch(
            {
                ...settings,
                dotnetPath,
                project: "App.dplproj",
                configuration: "Release",
            },
            dll,
            [folder],
        ),
        {
            command: dotnetPath,
            args: [
                dll,
                "--project",
                path.join(folder, "App.dplproj"),
                "--configuration",
                "Release",
            ],
            options: serverOptions(dotnetPath),
        },
    );
});

test("native overrides launch directly without a stdio switch or shell interpolation", () => {
    const server = path.resolve("native server/dotprolog-lsp");
    const project = path.resolve("literal $(name)/App.dplproj");
    const dotnetPath = path.resolve("custom dotnet/dotnet");
    assert.deepEqual(
        launch(
            { ...settings, dotnetPath, serverPath: server, project },
            dll,
            [],
        ),
        {
            command: server,
            args: ["--project", project, "--configuration", "Debug"],
            options: serverOptions(dotnetPath),
        },
    );
});

test("relative projects resolve against the current workspace folder", () => {
    const first = path.resolve("first workspace");
    const second = path.resolve("second workspace");
    const project = "App.dplproj";
    assert.equal(
        launch({ ...settings, project }, dll, [first]).args[2],
        path.join(first, project),
    );
    assert.equal(
        launch({ ...settings, project }, dll, [second]).args[2],
        path.join(second, project),
    );
});

test("relative projects are rejected when workspace resolution is ambiguous", () => {
    for (const folders of [[], [path.resolve("one"), path.resolve("two")]]) {
        assert.throws(
            () => launch({ ...settings, project: "App.dplproj" }, dll, folders),
            /absolute project path/,
        );
    }
});

test("invalid launch settings produce actionable failures", () => {
    assert.throws(
        () => launch({ ...settings, serverPath: "relative.dll" }, dll, []),
        /absolute path/,
    );
    assert.throws(
        () => launch({ ...settings, mode: "extended" }, dll, []),
        /modern or strict-iso/,
    );
    assert.throws(
        () =>
            launch(
                { ...settings, project: path.resolve("App.csproj") },
                dll,
                [],
            ),
        /dplproj/,
    );
    assert.throws(
        () =>
            launch(
                {
                    ...settings,
                    project: path.resolve("App.dplproj"),
                    configuration: "-target:Build",
                },
                dll,
                [],
            ),
        /configuration/,
    );
});
