import * as vscode from "vscode";
import { LanguageClient } from "vscode-languageclient/node";

interface Candidate {
    identity: string;
    assembly: string;
    returnType: string;
    predicate: string;
    types: string[][];
    reason?: string;
}

interface Proposal {
    uri: string;
    text: string;
    create: boolean;
    module: string;
}

export async function importClrMethod(
    current: () => LanguageClient | undefined,
    uri?: string,
    version?: number,
    name?: string,
    arity?: number,
) {
    const client = current();
    const source = vscode.window.activeTextEditor?.document;
    if (
        !vscode.workspace.isTrusted ||
        !client ||
        !source ||
        source.uri.scheme !== "file"
    )
        return;
    if (uri && (source.uri.toString() !== uri || source.version !== version))
        return;
    const initial = source.version;
    const destination = await vscode.window.showQuickPick(
        ["Insert into contract", "Generate on build"],
        {
            placeHolder: "Where should the CLR import be declared?",
        },
    );
    if (!destination) return;
    const build = destination === "Generate on build";
    const query = await vscode.window.showInputBox({
        prompt: "Search by assembly, type or method. Start with + to include framework assemblies.",
        value: name?.replaceAll("_", "") ?? "",
    });
    if (query === undefined) return;
    const request = {
        textDocument: { uri: source.uri.toString() },
        query: query.replace(/^\+/, "").trim(),
        framework: query.startsWith("+"),
        build,
    };
    const methods = await client.sendRequest<Candidate[]>(
        "dotprolog/clrMethods",
        request,
    );
    const items = methods
        .filter((m) => !arity || m.types.length === arity)
        .map((method) => ({
            label: method.identity,
            description: method.returnType,
            detail: [method.assembly, method.reason]
                .filter(Boolean)
                .join(" · "),
            method,
        }));
    if (!items.length)
        throw new Error(
            "No matching CLR overloads. Check the reference and rebuild the project.",
        );
    const choice = await vscode.window.showQuickPick(items, {
        placeHolder: "Select an exact CLR signature",
        matchOnDetail: true,
    });
    if (!choice) return;
    const method = choice.method;
    if (method.reason) throw new Error(method.reason);
    const predicate = await vscode.window.showInputBox({
        prompt: "Prolog predicate name",
        value: name ?? method.predicate,
        validateInput: (value) =>
            /^\p{Ll}[\p{L}\p{Nd}_]*$/u.test(value)
                ? undefined
                : "Start with a lowercase letter.",
    });
    if (!predicate) return;
    const types: string[] = [];
    for (const [i, choices] of method.types.entries()) {
        const type =
            choices.length === 1
                ? choices[0]
                : await vscode.window.showQuickPick(choices, {
                      placeHolder:
                          i === method.types.length - 1
                              ? "Return value mapping"
                              : "Mapping for argument " + (i + 1),
                  });
        if (!type) return;
        types.push(type);
    }
    const prepare = () =>
        client.sendRequest<Proposal>("dotprolog/prepareClrImport", {
            ...request,
            query: method.identity,
            assembly: method.assembly,
            returnType: method.returnType,
            predicate,
            types,
        });
    const proposal = await prepare();
    const target = vscode.Uri.parse(proposal.uri);
    const document = proposal.create
        ? undefined
        : await vscode.workspace.openTextDocument(target);
    const original = document?.version;
    const text = document?.getText() ?? "";
    const eol =
        (document ?? source).eol === vscode.EndOfLine.CRLF ? "\r\n" : "\n";
    const edit = new vscode.WorkspaceEdit();
    let insertion: string;
    let position: vscode.Position;
    if (build && document) {
        if (document.isDirty)
            throw new Error(
                "Save the project file before generating a build import.",
            );
        const match = /<\/Project\s*>\s*$/u.exec(text);
        if (!match) throw new Error("Cannot find the closing Project element.");
        position = document.positionAt(match.index);
        insertion = [
            "    <ItemGroup>",
            "        " + proposal.text,
            "    </ItemGroup>",
            "",
        ].join(eol);
    } else if (document) {
        position = document.positionAt(text.length);
        insertion = (text.endsWith("\n") ? "" : eol) + proposal.text + eol;
    } else {
        const module = await vscode.window.showInputBox({
            prompt: "Module name for the new contract",
            value: proposal.module.replace(/[^A-Za-z0-9_]/g, "_"),
            validateInput: (value) =>
                /^[A-Za-z][A-Za-z0-9_]*$/.test(value)
                    ? undefined
                    : "Enter a valid module name.",
        });
        if (!module) return;
        edit.createFile(target, { overwrite: false, ignoreIfExists: false });
        position = new vscode.Position(0, 0);
        insertion =
            ":- clr_module('" + module + "')." + eol + proposal.text + eol;
    }
    if (
        (await vscode.window.showInformationMessage(
            "Import into " + vscode.workspace.asRelativePath(target) + "?",
            { modal: true, detail: insertion },
            "Insert",
        )) !== "Insert"
    )
        return;
    const updated = await prepare();
    if (
        current() !== client ||
        source.isClosed ||
        initial !== source.version ||
        document?.isClosed ||
        original !== document?.version ||
        updated.uri !== proposal.uri ||
        updated.create !== proposal.create ||
        updated.text !== proposal.text
    )
        throw new Error(
            "The project or document changed. Select the method again.",
        );
    edit.insert(target, position, insertion);
    if (!(await vscode.workspace.applyEdit(edit)))
        throw new Error("Could not apply the CLR import edit.");
    await vscode.window.showTextDocument(target, {
        selection: new vscode.Range(position, position),
    });
}
