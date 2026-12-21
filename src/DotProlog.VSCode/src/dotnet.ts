import { accessSync, constants, statSync } from "node:fs";
import * as path from "node:path";

function extensions(name: string) {
    if (process.platform !== "win32" || path.extname(name)) return [""];
    const values = (process.env.PATHEXT ?? "")
        .split(";")
        .map((value) => value.trim())
        .filter(Boolean)
        .map((value) => (value.startsWith(".") ? value : "." + value));
    return values.length ? values : [".COM", ".EXE", ".BAT", ".CMD"];
}

// Match the managed hosts. Never hand a missing bare name back to a
// launcher, which could resolve it relative to the project directory.
export function resolveDotnet(configured: string) {
    const name = configured || "dotnet";
    if (name.includes("/") || name.includes(path.sep)) return name;
    const suffixes = extensions(name);
    for (const dir of (process.env.PATH ?? "").split(path.delimiter)) {
        // On Windows a single leading slash still depends on the current drive.
        if (
            !path.isAbsolute(dir) ||
            (process.platform === "win32" && path.parse(dir).root.length === 1)
        )
            continue;
        for (const suffix of suffixes) {
            const file = path.join(dir, name + suffix);
            try {
                if (!statSync(file).isFile()) continue;
                accessSync(file, constants.X_OK);
                return file;
            } catch {
                // Missing or inaccessible. Continue in PATH order.
            }
        }
    }
    throw new Error(
        `${name} was not found on PATH. Set dotprolog.dotnetPath or add an absolute directory to PATH.`,
    );
}

export function serverCommand(
    file: string,
    configured: string,
    project: boolean,
): { command: string; args: string[]; dotnet?: string } {
    if (file.toLowerCase().endsWith(".dll")) {
        const dotnet = resolveDotnet(configured);
        return { command: dotnet, args: [file], dotnet };
    }
    // A native loose-file session does not need a .NET installation.
    return {
        command: file,
        args: [],
        dotnet: project ? resolveDotnet(configured) : undefined,
    };
}
