#!/usr/bin/env python3
"""Verify predicate, record, constructor and mapped field references through managed/native LSP sessions."""
import importlib.util
from pathlib import Path
import sys
import tempfile

sys.dont_write_bytecode = True
spec = importlib.util.spec_from_file_location("smoke", Path(__file__).with_name("verify-language-server.py"))
assert spec is not None and spec.loader is not None
smoke = importlib.util.module_from_spec(spec)
spec.loader.exec_module(smoke)
URI = "untitled:references"


def references(session, identifier, uri, line, character, declarations=False):
    session.send({"id": identifier, "method": "textDocument/references", "params": {
        "textDocument": {"uri": uri}, "position": {"line": line, "character": character},
        "context": {"includeDeclaration": declarations}}})
    return session.reply(identifier)["result"]


def initialize(session, lenses=None):
    params = {"capabilities": {}}
    if lenses:
        params["capabilities"]["workspace"] = {"codeLens": {"refreshSupport": True}}
        params["initializationOptions"] = {lenses: True}
    session.send({"id": 1, "method": "initialize", "params": params})
    providers = session.reply(1)["result"]["capabilities"]
    assert providers["referencesProvider"] is True
    assert providers.get("codeLensProvider") == ({"resolveProvider": False} if lenses else None)
    session.send({"method": "initialized", "params": {}})


def change(session, uri, version, text):
    session.send({"method": "textDocument/didChange", "params": {"textDocument": {
        "uri": uri, "version": version}, "contentChanges": [{"text": text}]}})


def code_lenses(session, path):
    session.send({"id": "lenses", "method": "textDocument/codeLens",
                  "params": {"textDocument": {"uri": path.as_uri()}}})
    return session.reply("lenses")["result"]


def acknowledge(session):
    request = session.wait(lambda msg: msg.get("method") == "workspace/codeLens/refresh", timeout=10)
    session.send({"id": request["id"], "result": None})


def check_records(command):
    root = Path(__file__).resolve().parents[2] / "samples/MultilingualShop/Shop.Rules"
    mapping, stock = root / "models.dplmap", root / "inventory.dpli"
    session = smoke.Session(command + ["--project", str(root / "Shop.Rules.dplproj")])
    try:
        initialize(session, "recordReferenceCodeLens")
        models = mapping.read_text(encoding="utf-8")
        session.open(mapping.as_uri(), models)

        def check(path, text, version, expected):
            lenses = code_lenses(session, path)
            assert len(lenses) == len(expected), lenses
            for lens, (name, count) in zip(lenses, expected):
                row, line = next((i, line) for i, line in enumerate(text.splitlines()) if "clr_record(" + name + "," in line)
                col = len(line[:line.index(name)].encode("utf-16-le")) // 2
                start = {"line": row, "character": col}
                assert lens["range"] == {"start": start, "end": {**start, "character": col + len(name)}}, lens
                assert lens["command"] == {"title": f"record({name}) · {count} reference" + ("" if count == 1 else "s"),
                                           "command": "dotprolog.showRecordReferences",
                                           "arguments": [path.as_uri(), version, start]}, lens
                uses = references(session, name, path.as_uri(), row, col)
                assert len(uses) == count and all(use["uri"].endswith(".dpli") for use in uses), uses

        check(mapping, models, 1, [("product", 4), ("quote", 2)])
        api = stock.read_text(encoding="utf-8")
        local = "/* 😀 */ :- clr_record('Local', 'Shop.Models.Product', product, [field('Sku', atom)])."
        edited = api.replace("record(product)", "record('Local')", 1) + "\r\n" + local
        session.open(stock.as_uri(), edited)
        acknowledge(session)
        check(mapping, models, 1, [("product", 3), ("quote", 2)])
        check(stock, edited, 1, [("'Local'", 1)])
        moved = "% unsaved\r\n" + models
        change(session, mapping.as_uri(), 2, moved)
        check(mapping, moved, 2, [("product", 3), ("quote", 2)])
        session.close_document(stock.as_uri())
        acknowledge(session)
        check(mapping, moved, 2, [("product", 4), ("quote", 2)])
        session.finish()
        refreshes = [m["id"] for m in session.history if m.get("method") == "workspace/codeLens/refresh"]
        assert len(refreshes) == len(set(refreshes)) == 2, refreshes
    finally:
        session.close()


def check_predicates(command):
    root = Path(__file__).resolve().parents[2] / "samples/MultilingualShop/Shop.Rules"
    stock, sales = root / "inventory.dpli", root / "checkout.dpli"
    source, mapping = root / "checkout.pl", root / "models.dplmap"
    session = smoke.Session(command + ["--project", str(root / "Shop.Rules.dplproj")])
    try:
        initialize(session, "predicateReferenceCodeLens")
        for path in (stock, sales, mapping):
            session.open(path.as_uri(), path.read_text(encoding="utf-8"))
        assert code_lenses(session, mapping) == []

        def check(path, expected):
            lenses = code_lenses(session, path)
            assert len(lenses) == len(expected), lenses
            lines = path.read_text(encoding="utf-8").splitlines()
            for lens, (indicator, count) in zip(lenses, expected):
                row, col = next((i, text.index(indicator)) for i, text in enumerate(lines) if indicator in text)
                start = {"line": row, "character": col}
                end = {"line": row, "character": col + indicator.index("/")}
                assert lens["range"] == {"start": start, "end": end}, lens
                assert lens["command"] == {"title": f"{indicator} · {count} Prolog call" + ("" if count == 1 else "s"),
                                           "command": "dotprolog.showPredicateReferences",
                                           "arguments": [path.as_uri(), 1, start]}, lens
                uses = references(session, indicator, path.as_uri(), row, col)
                assert len(uses) == count and all(use["uri"].endswith(".pl") for use in uses), uses

        check(stock, [("available_units/2", 1), ("available/2", 1)])
        check(sales, [("calculate_price/4", 1), ("quote/3", 0)])
        original = source.read_text(encoding="utf-8")
        session.open(source.as_uri(), original + "\nprobe :- available(_, _), quote(_, 1, _), calculate_price(_, 1, 0, _).")
        acknowledge(session)
        check(stock, [("available_units/2", 1), ("available/2", 2)])
        check(sales, [("calculate_price/4", 2), ("quote/3", 1)])
        session.close_document(source.as_uri())
        acknowledge(session)
        check(stock, [("available_units/2", 1), ("available/2", 1)])
        check(sales, [("calculate_price/4", 1), ("quote/3", 0)])
        session.finish()
        refreshes = [m["id"] for m in session.history if m.get("method") == "workspace/codeLens/refresh"]
        assert len(refreshes) == len(set(refreshes)) == 2, refreshes
    finally:
        session.close()


def append_probe(session, path, line):
    source = path.read_text(encoding="utf-8").rstrip()
    session.open(path.as_uri(), source + "\r\n" + line)

    def location(value):
        row = len(source.splitlines())
        start = len(line[:line.index(value)].encode("utf-16-le")) // 2
        end = start + len(value.encode("utf-16-le")) // 2
        return {"uri": path.as_uri(), "range": {"start": {"line": row, "character": start},
                                               "end": {"line": row, "character": end}}}
    return location


def check_constructors(command):
    root = Path(__file__).resolve().parents[2] / "samples/MultilingualShop/Shop.Rules"
    mapping = root / "models.dplmap"
    checkout, inventory = root / "checkout.pl", root / "inventory.pl"
    session = smoke.Session(command + ["--project", str(root / "Shop.Rules.dplproj")])
    try:
        initialize(session, "constructorReferenceCodeLens")
        models = mapping.read_text(encoding="utf-8")
        session.open(mapping.as_uri(), models)

        def check(products, quotes):
            lenses = code_lenses(session, mapping)
            assert len(lenses) == 2, lenses
            for lens, name, uses in zip(lenses, ("product", "quote"), (products, quotes)):
                row, col = next((i, line.rindex(name)) for i, line in enumerate(models.splitlines())
                                if "clr_record(" + name + "," in line)
                start = {"line": row, "character": col}
                assert lens["range"] == {"start": start, "end": {**start, "character": col + len(name)}}, lens
                title = f"{name}/4 · {len(uses)} constructor use" + ("" if len(uses) == 1 else "s")
                assert lens["command"] == {"title": title, "command": "dotprolog.showConstructorReferences",
                                           "arguments": [mapping.as_uri(), 1, start]}, lens
                actual = references(session, name, mapping.as_uri(), row, col)
                assert actual == uses, actual
                declaration = {"uri": mapping.as_uri(), "range": lens["range"]}
                for use in uses:
                    position = use["range"]["start"]
                    origin = (use["uri"], position["line"], position["character"] + 1)
                    assert references(session, "from-source", *origin) == uses
                    assert references(session, "with-functor", *origin, True) == uses + [declaration]

        check([], [])
        stock = append_probe(session, inventory, "probe :- write('😀'), available_units('product'(sku,8,3,249), _), write(product(decoy,1,2,3)).")
        acknowledge(session)
        check([stock("'product'")], [])
        price = append_probe(session, checkout, "probe :- calculate_price(product(book,8,3,249), 2, 0, quote(Key,2,0,498)).")
        acknowledge(session)
        check([price("product"), stock("'product'")], [price("quote")])
        decoy = stock("product(decoy")["range"]["start"]
        assert references(session, "decoy", inventory.as_uri(), decoy["line"], decoy["character"], True) == []
        session.close_document(inventory.as_uri())
        acknowledge(session)
        check([price("product")], [price("quote")])
        session.close_document(checkout.as_uri())
        acknowledge(session)
        check([], [])
        session.finish()
        refreshes = [m["id"] for m in session.history if m.get("method") == "workspace/codeLens/refresh"]
        assert len(refreshes) == len(set(refreshes)) == 4, refreshes
    finally:
        session.close()


def check_fields(command):
    root = Path(__file__).resolve().parents[2] / "samples/MultilingualShop/Shop.Rules"
    mapping = root / "models.dplmap"
    checkout, inventory = root / "checkout.pl", root / "inventory.pl"
    session = smoke.Session(command + ["--project", str(root / "Shop.Rules.dplproj")])
    try:
        initialize(session, "fieldReferenceCodeLens")
        models = mapping.read_text(encoding="utf-8")
        session.open(mapping.as_uri(), models)
        product, quote = [(i, text.index("'Sku'")) for i, text in enumerate(models.splitlines()) if "'Sku'" in text]
        assert references(session, "variables", mapping.as_uri(), *product) == []

        def check_lenses(counts, version=1):
            lenses = code_lenses(session, mapping)
            assert len(lenses) == 8, lenses
            for lens, (line, column), count in zip(lenses[::4], (product, quote), counts):
                start = {"line": line + version - 1, "character": column}
                assert lens["range"] == {"start": start, "end": {**start, "character": column + 5}}
                assert lens["command"] == {"title": f"Sku · {count} reference" + ("" if count == 1 else "s"),
                                           "command": "dotprolog.showFieldReferences",
                                           "arguments": [mapping.as_uri(), version, start]}, lens

        check_lenses((0, 0))

        stock = append_probe(session, inventory, "probe :- available_units(product('blue 😀', 12, 3, 249), _), write(product(decoy,1,2,3)).")
        acknowledge(session)
        check_lenses((1, 0))
        price = append_probe(session, checkout, "probe :- write('😀'), calculate_price(product(book, 8, 3, 249), 2, 0, quote(Key,2,0,498)).")
        acknowledge(session)
        check_lenses((2, 1))
        uses = [price("book"), stock("'blue 😀'")]
        assert references(session, "products", mapping.as_uri(), *product) == uses
        assert references(session, "quotes", mapping.as_uri(), *quote) == [price("Key")]
        declaration = {"uri": mapping.as_uri(), "range": {"start": {"line": product[0], "character": product[1]},
                                                         "end": {"line": product[0], "character": product[1] + 5}}}
        assert references(session, "with-declaration", mapping.as_uri(), *product, True) == uses + [declaration]

        def from_argument(location, include=False):
            start = location["range"]["start"]
            column = min(start["character"] + 1, location["range"]["end"]["character"] - 1)
            return references(session, "argument", location["uri"], start["line"], column, include)

        for use in uses:
            assert from_argument(use) == uses
            assert from_argument(use, True) == uses + [declaration]
        assert from_argument(price("Key")) == [price("Key")]
        assert from_argument(stock("decoy"), True) == []
        assert from_argument(stock("249")) == [price("249"), stock("249")]
        on_hand = [price("8"), stock("12")]
        assert from_argument(stock("12")) == from_argument(price("8")) == on_hand
        change(session, mapping.as_uri(), 2, "% unsaved\r\n" + models)
        check_lenses((2, 1), 2)
        moved = references(session, "moved", mapping.as_uri(), product[0] + 1, product[1], True)
        assert moved[:-1] == uses and moved[-1]["range"]["start"]["line"] == product[0] + 1
        assert from_argument(uses[1], True) == moved
        session.close_document(checkout.as_uri())
        acknowledge(session)
        check_lenses((1, 0), 2)
        assert from_argument(uses[1]) == uses[1:]
        session.close_document(mapping.as_uri())
        assert references(session, "stock-only", mapping.as_uri(), *product) == uses[1:]
        assert from_argument(uses[1], True) == [uses[1], declaration]
        session.close_document(inventory.as_uri())
        assert references(session, "restored", mapping.as_uri(), *product, True) == [declaration]
        session.finish()
        refreshes = [m["id"] for m in session.history if m.get("method") == "workspace/codeLens/refresh"]
        assert len(refreshes) == len(set(refreshes)) == 3, refreshes
    finally:
        session.close()


def main(command):
    check_records(command)
    check_predicates(command)
    check_constructors(command)
    check_fields(command)
    session = smoke.Session(command)
    try:
        initialize(session)
        line = "run :- write('😀'), 'has space'(a), call('has space', b)."
        session.open(URI, "'has space'(a). 'has space'(b).\r\n" + line)
        calls = references(session, "calls", URI, 0, 1)
        columns = [len(line[:index].encode("utf-16-le")) // 2 for index in (line.index("'has space'"), line.rindex("'has space'"))]
        assert calls == [{"uri": URI, "range": {"start": {"line": 1, "character": column},
                         "end": {"line": 1, "character": column + 11}}} for column in columns]
        assert len(references(session, "heads", URI, 1, columns[0], True)) == 4
        session.open("untitled:unrelated", "'has space'(x). other :- 'has space'(x).")
        assert references(session, "isolated", URI, 0, 1) == calls
        change(session, URI, 2, "word(X) --> [X].\nstart --> word(a).\nrun :- phrase(word(a), []), call(word(a), [], []), write(word(data)).")
        assert len(references(session, "dcg", URI, 0, 0)) == 3
        assert len(references(session, "dcg-head", URI, 0, 0, True)) == 4
        session.send({"id": "invalid", "method": "textDocument/references", "params": {
            "textDocument": {"uri": URI}, "position": {"line": 0, "character": 0},
            "context": {"includeDeclaration": "false"}}})
        assert session.reply("invalid")["error"]["code"] == -32602
        session.close_document(URI)
        assert references(session, "closed", URI, 0, 0, True) == []
        session.finish()
    finally:
        session.close()

    with tempfile.TemporaryDirectory(prefix="lsp-references-") as folder:
        root = Path(folder)
        client, facade, library = (root / name for name in ("a-client.pl", "b-facade.pl", "z-library space.pl"))
        project = root / "references.dplproj"
        client.write_text(":- module(client, []). :- use_module('b-facade.pl'). run :- item(a), item(b).")
        facade.write_text(":- module(facade, []). :- reexport(library, [item/1]).")
        library.write_text(":- module(library, [item/1]).\nitem(a). item(b).")
        project.write_text('''<Project><PropertyGroup><DotPrologLanguageMode>Modern</DotPrologLanguageMode></PropertyGroup>
<ItemGroup><PrologCompile Include="a-client.pl;b-facade.pl;z-library space.pl" /></ItemGroup></Project>''')
        session = smoke.Session(command + ["--project", str(project)])
        try:
            initialize(session)
            calls = references(session, "import", library.as_uri(), 1, 0)
            assert len(calls) == 2 and all(item["uri"] == client.as_uri() for item in calls)
            assert len(references(session, "all", library.as_uri(), 1, 0, True)) == 4
            prefix = ":- module(client, []). :- use_module('b-facade.pl').\n"
            session.open(client.as_uri(), prefix + "/* 😀 */ run :- item(a).")
            calls = references(session, "overlay", library.as_uri(), 1, 0)
            assert len(calls) == 1 and calls[0]["range"]["start"] == {"line": 1, "character": 16}
            client.write_text(prefix + "run :- true.")
            session.changed(client)
            assert references(session, "overlay-wins", library.as_uri(), 1, 0) == calls
            session.close_document(client.as_uri())
            assert references(session, "disk", library.as_uri(), 1, 0) == []
            client.write_text(prefix + "run :- item(a).")
            session.changed(client)
            assert len(references(session, "disk-new", library.as_uri(), 1, 0)) == 1
            project.write_text('''<Project><PropertyGroup><DotPrologLanguageMode>Modern</DotPrologLanguageMode></PropertyGroup>
<ItemGroup><PrologCompile Include="b-facade.pl;z-library space.pl" /></ItemGroup></Project>''')
            session.changed(project)
            assert references(session, "membership", library.as_uri(), 1, 0) == []
            session.finish()
        finally:
            session.close()
    print("PASS: references, mapped property references, field references from arguments, field CodeLens, predicate CodeLens, record CodeLens, constructor CodeLens, constructor references from source, optional heads, UTF-16 locations, DCG/meta calls, loose-file isolation, reexports, overlays, disk updates and membership")


if __name__ == "__main__":
    if len(sys.argv) < 2:
        raise SystemExit("Usage: verify-language-server-references.py <executable> [arguments...]")
    main(sys.argv[1:])
