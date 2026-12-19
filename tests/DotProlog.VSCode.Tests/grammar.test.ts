import assert from "node:assert/strict";
import { test } from "node:test";
import fs from "node:fs/promises";
import path from "node:path";
import { Registry, parseRawGrammar, INITIAL } from "vscode-textmate";
import { loadWASM, OnigScanner, OnigString } from "vscode-oniguruma";

async function createRegistry() {
    const wasm = await fs.readFile(
        require.resolve("vscode-oniguruma/release/onig.wasm"),
    );
    await loadWASM(
        wasm.buffer.slice(wasm.byteOffset, wasm.byteOffset + wasm.byteLength),
    );
    return new Registry({
        onigLib: Promise.resolve({
            createOnigScanner: (patterns) => new OnigScanner(patterns),
            createOnigString: (value) => new OnigString(value),
        }),
        loadGrammar: async (scope) => {
            const name =
                scope === "source.dotprolog.contract"
                    ? "contract"
                    : "dotprolog";
            const file = path.resolve(`syntaxes/${name}.tmLanguage.json`);
            return parseRawGrammar(await fs.readFile(file, "utf8"), file);
        },
    });
}

test("TextMate grammar distinguishes comments, escaped quotes, variables, numbers and DCGs", async () => {
    const registry = await createRegistry();
    const grammar = (await registry.loadGrammar("source.dotprolog"))!;
    const line =
        "rule(X, 0xff, 1.2e-3) --> ['it''s', \"text\"], {X = 0'a}. % note";
    const tokens = grammar.tokenizeLine(line, INITIAL).tokens;
    const has = (text: string, scope: string) =>
        assert.ok(
            tokens.some(
                (token) =>
                    line
                        .slice(token.startIndex, token.endIndex)
                        .includes(text) && token.scopes.includes(scope),
            ),
            `${text}: ${scope}`,
        );
    has("X", "variable.other.dotprolog");
    has("0xff", "constant.numeric.dotprolog");
    has("1.2e-3", "constant.numeric.dotprolog");
    has("-->", "keyword.operator.dotprolog");
    has("it", "string.quoted.single.dotprolog");
    has("text", "string.quoted.double.dotprolog");
    has("0'a", "constant.character.escape.dotprolog");
    has("note", "comment.line.percentage.dotprolog");
    const block = grammar.tokenizeLine("/* comment", INITIAL);
    assert.ok(
        grammar
            .tokenizeLine("continued */ p(X).", block.ruleStack)
            .tokens.some((token) =>
                token.scopes.includes("variable.other.dotprolog"),
            ),
    );
    registry.dispose();
});

test("contract grammar distinguishes directives, modes and nested types from ordinary Prolog", async () => {
    const registry = await createRegistry();
    const grammar = (await registry.loadGrammar("source.dotprolog.contract"))!;
    const lines = [
        ":- clr_module('Stock').",
        ":- clr_namespace('Shop').",
        ":- clr_record(item, 'Shop.Item', item, [field('Units', int32)]).",
        ":- clr_import('Shop.Stock', 'Available', available/2,",
        "              [in(record(item)), out(integer)]).",
        ":- clr_export(items/1, nondet, [out(values, list(record(item)))]).",
    ];
    const tokens = lines.flatMap((line) =>
        grammar.tokenizeLine(line, INITIAL).tokens.map((token) => ({
            text: line.slice(token.startIndex, token.endIndex),
            scope: token.scopes.at(-1),
        })),
    );
    const words = (scope: string) =>
        tokens
            .filter((token) => token.scope === scope)
            .map((token) => token.text);
    assert.deepEqual(words("keyword.control.directive.dotprolog"), [
        "clr_module",
        "clr_namespace",
        "clr_record",
        "clr_import",
        "clr_export",
    ]);
    assert.deepEqual(words("storage.modifier.dotprolog"), ["in", "out", "out"]);
    assert.deepEqual(words("storage.modifier.determinism.dotprolog"), [
        "nondet",
    ]);
    assert.deepEqual(words("support.function.field.dotprolog"), ["field"]);
    assert.deepEqual(words("support.type.dotprolog"), [
        "int32",
        "record",
        "integer",
        "list",
        "record",
    ]);

    const comment = grammar.tokenizeLine("/* clr_record(", INITIAL);
    const text = "clr_import( */ 'in(record(atom))' % out(integer)";
    const continued = grammar.tokenizeLine(text, comment.ruleStack);
    for (const token of continued.tokens) {
        if (text.slice(token.startIndex, token.endIndex).trim()) {
            assert.ok(
                token.scopes.some((scope) => /^(comment|string)\./.test(scope)),
            );
        }
    }
    const source = (await registry.loadGrammar("source.dotprolog"))!;
    assert.ok(
        source
            .tokenizeLine("clr_record(X).", INITIAL)
            .tokens[0].scopes.includes("entity.name.function.dotprolog"),
    );
    registry.dispose();
});
