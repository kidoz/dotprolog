#!/usr/bin/env python3
"""Verify definition navigation over managed/native LSP stdio, including project buffers."""
import importlib.util
from pathlib import Path
import sys
import tempfile

sys.dont_write_bytecode = True
spec = importlib.util.spec_from_file_location("smoke", Path(__file__).with_name("verify-language-server.py"))
assert spec is not None and spec.loader is not None
smoke = importlib.util.module_from_spec(spec)
spec.loader.exec_module(smoke)
URI = "untitled:definition"


def definition(session, identifier, uri, line, character):
    session.send({"id": identifier, "method": "textDocument/definition", "params": {
        "textDocument": {"uri": uri}, "position": {"line": line, "character": character}}})
    return session.reply(identifier)["result"]


def initialize(session, links):
    session.send({"id": 1, "method": "initialize", "params": {"capabilities": {
        "textDocument": {"definition": {"linkSupport": links}}}}})
    assert session.reply(1)["result"]["capabilities"]["definitionProvider"] is True
    session.send({"method": "initialized", "params": {}})


def change(session, uri, version, text):
    session.send({"method": "textDocument/didChange", "params": {"textDocument": {
        "uri": uri, "version": version}, "contentChanges": [{"text": text}]}})


def check_constructors(command, links):
    root = Path(__file__).resolve().parents[2] / "samples/MultilingualShop/Shop.Rules"
    session = smoke.Session(command + ["--project", str(root / "Shop.Rules.dplproj")])
    try:
        initialize(session, links)
        mapping = root / "models.dplmap"
        models = mapping.read_text(encoding="utf-8")
        for file, goal in [
                ("inventory", "available_units(product(sku, 8, 3, 249), _)"),
                ("checkout", "calculate_price(product(sku, 8, 3, 249), 2, 0, quote(sku, 2, 0, 498))")]:
            path = root / (file + ".pl")
            source = path.read_text(encoding="utf-8").rstrip()
            line = "probe :- write('😀'), " + goal + "."
            row = len(source.splitlines())
            session.open(path.as_uri(), source + "\r\n" + line)
            product_column = len(line[:line.index("product")].encode("utf-16-le")) // 2
            for name, target_row in [("product", 0), ("quote", 4)]:
                if name not in line:
                    continue
                column = len(line[:line.index(name)].encode("utf-16-le")) // 2
                target, = definition(session, file + name, path.as_uri(), row, column + 1)
                assert target["targetUri" if links else "uri"] == mapping.as_uri(), target
                selection = target["targetSelectionRange" if links else "range"]
                assert selection["start"] == {"line": target_row, "character": len(":- clr_record(")}, target
                assert selection["end"]["character"] == len(":- clr_record(" + name), target
                if links:
                    assert target["originSelectionRange"] == {
                        "start": {"line": row, "character": column},
                        "end": {"line": row, "character": column + len(name)}}, target
                    assert target["targetRange"]["end"]["line"] == target_row + 2, target

            def field_target(text, argument, field, target_row, last=False):
                position = line.rindex(argument) if last else line.index(argument)
                column = len(line[:position].encode("utf-16-le")) // 2
                target, = definition(session, file + field, path.as_uri(), row, column + len(argument) - 1)
                declaration = text.splitlines()[target_row]
                start = len(declaration[:declaration.index(field)].encode("utf-16-le")) // 2
                name = field.split("'")[1]
                selection = start + len("field(")
                assert target["targetUri" if links else "uri"] == mapping.as_uri(), target
                assert target["targetSelectionRange" if links else "range"] == {
                    "start": {"line": target_row, "character": selection},
                    "end": {"line": target_row, "character": selection + len(name) + 2}}, target
                if links:
                    assert target["originSelectionRange"] == {
                        "start": {"line": row, "character": column},
                        "end": {"line": row, "character": column + len(argument)}}, target
                    assert target["targetRange"] == {
                        "start": {"line": target_row, "character": start},
                        "end": {"line": target_row, "character": start + len(field)}}, target

            field_target(models, "sku", "field('Sku', atom)", 1)
            field_target(models, "8", "field('OnHand', int32)", 1)
            field_target(models, "249", "field('UnitCents', int32)", 2)
            if file == "checkout":
                field_target(models, "sku", "field('Sku', atom)", 5, last=True)
                field_target(models, "498", "field('TotalCents', integer)", 6)
            moved = "% unsaved\r\n" + models.replace("field('OnHand'", "/* 😀 */ field('Available'")
            session.open(mapping.as_uri(), moved)
            field_target(moved, "8", "field('Available', int32)", 2)
            change(session, mapping.as_uri(), 2, models.replace(", product,", ", changed,"))
            assert definition(session, file + "edit", path.as_uri(), row, product_column) == []
            assert definition(session, file + "unbound", path.as_uri(), row, product_column + len("product(sku, ")) == []
            session.close_document(mapping.as_uri())
            assert len(definition(session, file + "restore", path.as_uri(), row, product_column)) == 1
            field_target(models, "8", "field('OnHand', int32)", 1)
            session.close_document(path.as_uri())
        session.finish()
    finally:
        session.close()


def main(command):
    for links in (False, True):
        check_constructors(command, links)
        session = smoke.Session(command)
        try:
            initialize(session, links)
            line = "run :- write('😀'), 'has space'(a)."
            session.open(URI, "'has space'(a). 'has space'(b).\r\n" + line)
            column = len(line[:line.index("'has space'")].encode("utf-16-le")) // 2
            result = definition(session, "quoted", URI, 1, column + 1)
            assert len(result) == 2
            for index, target in enumerate(result):
                assert target["targetUri" if links else "uri"] == URI
                assert target["targetSelectionRange" if links else "range"] == {
                    "start": {"line": 0, "character": index * 16}, "end": {"line": 0, "character": index * 16 + 11}}
                if links:
                    assert target["originSelectionRange"] == {
                        "start": {"line": 1, "character": column}, "end": {"line": 1, "character": column + 11}}
                    assert target["targetRange"]["end"]["character"] > index * 16 + 11
            change(session, URI, 2, "word(X) --> [X].\nrun :- phrase(word(a), []).")
            result = definition(session, "grammar", URI, 1, 14)
            assert len(result) == 1
            assert result[0]["targetSelectionRange" if links else "range"]["start"] == {"line": 0, "character": 0}
            change(session, URI, 3, "word(_). run :- write(word(data)).")
            assert definition(session, "data", URI, 0, 22) == []
            assert definition(session, "builtin", URI, 0, 16) == []
            session.close_document(URI)
            assert definition(session, "closed", URI, 0, 0) == []
            session.finish()
        finally:
            session.close()

    with tempfile.TemporaryDirectory(prefix="lsp-definition-") as folder:
        root = Path(folder)
        main_file = root / "a-client.pl"
        facade = root / "b-facade.pl"
        library = root / "z-library space.pl"
        project = root / "navigation.dplproj"
        main_file.write_text(":- module(client, []). :- use_module('b-facade.pl'). run :- item(X).")
        facade.write_text(":- module(facade, []). :- reexport(library, [item/1]).")
        library.write_text(":- module(library, [item/1]). item(one). item(two).")
        project.write_text('''<Project><PropertyGroup><DotPrologLanguageMode>Modern</DotPrologLanguageMode></PropertyGroup>
<ItemGroup><PrologCompile Include="a-client.pl;b-facade.pl;z-library space.pl" /></ItemGroup></Project>''')
        session = smoke.Session(command + ["--project", str(project)])
        try:
            initialize(session, True)
            # Client appears first in evaluated source order; reexports must still resolve.
            column = main_file.read_text().index("item(X)")
            result = definition(session, "import", main_file.as_uri(), 0, column)
            assert len(result) == 2
            assert all(target["targetUri"] == library.as_uri() for target in result)
            session.open(library.as_uri(), ":- module(library, [item/1]).\n/* 😀 */ item(edited).")
            target = definition(session, "overlay", main_file.as_uri(), 0, column)[0]
            assert target["targetSelectionRange"]["start"] == {"line": 1, "character": 9}
            session.close_document(library.as_uri())
            assert len(definition(session, "disk", main_file.as_uri(), 0, column)) == 2
            library.write_text(":- module(library, [item/1]).")
            session.changed(library, 2)
            assert definition(session, "removed", main_file.as_uri(), 0, column) == []
            session.finish()
        finally:
            session.close()
    print("PASS: definition links/locations, constructor definitions, field argument definitions, UTF-16 ranges, multiple clauses, DCGs, reexports, target overlays, disk changes and close cleanup")


if __name__ == "__main__":
    if len(sys.argv) < 2:
        raise SystemExit("Usage: verify-language-server-definition.py <executable> [arguments...]")
    main(sys.argv[1:])
