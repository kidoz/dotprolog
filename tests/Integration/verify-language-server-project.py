#!/usr/bin/env python3
"""Evaluate a real imported project and verify managed/native LSP project diagnostics."""
import importlib.util
from pathlib import Path
import subprocess
import sys
import tempfile
from xml.sax.saxutils import escape

sys.dont_write_bytecode = True
spec = importlib.util.spec_from_file_location("lsp_smoke", Path(__file__).with_name("verify-language-server.py"))
assert spec is not None and spec.loader is not None
smoke = importlib.util.module_from_spec(spec)
spec.loader.exec_module(smoke)


def check_shop(command, repository):
    rules = repository / "samples/MultilingualShop/Shop.Rules"
    mapping = rules / "models.dplmap"
    contracts = [rules / "inventory.dpli", rules / "checkout.dpli"]
    session = smoke.Session(command + ["--project", str(rules / "Shop.Rules.dplproj")])
    try:
        session.initialize(quick_fixes=True)
        for path in [mapping, *contracts, *(contract.with_suffix(".pl") for contract in contracts)]:
            assert session.diagnostic(path.as_uri(), None)["diagnostics"] == []

        def request(method, path, position, **extra):
            session.send({"id": method, "method": "textDocument/" + method, "params": {
                "textDocument": {"uri": path.as_uri()}, "position": position, **extra}})
            return session.reply(method)["result"]

        def occurrences(path, marker, name="product"):
            return [{"line": n, "character": line.index(marker) + marker.index(name)}
                    for n, line in enumerate(path.read_text(encoding="utf-8").splitlines()) if marker in line]

        def token(path, marker, name):
            position, = occurrences(path, marker, name)
            return position

        def references(path, position, include):
            result = request("references", path, position, context={"includeDeclaration": include})
            return [(site["uri"], site["range"]["start"]) for site in result]

        inventory, checkout = contracts
        provider, client = [path.with_suffix(".pl") for path in contracts]
        export = token(inventory, "available/2", "available")
        head = token(provider, "available(Item", "available")
        call = token(client, "available(Item", "available")
        definition, = request("definition", inventory, export)
        assert definition["uri"] == provider.as_uri() and definition["range"]["start"] == head, definition
        assert request("definition", client, call) == [definition]
        assert references(inventory, export, False) == [(client.as_uri(), call)]
        assert references(provider, head, True) == [
            (client.as_uri(), call), (inventory.as_uri(), export), (provider.as_uri(), head)]
        for contract, source, name in [(inventory, provider, "available_units"), (checkout, client, "calculate_price")]:
            imported = token(contract, name + "/", name)
            goal = token(source, name + "(", name)
            target, = request("definition", source, goal)
            assert target["uri"] == contract.as_uri() and target["range"]["start"] == imported, target
            assert references(contract, imported, False) == [(source.as_uri(), goal)]
            assert references(source, goal, True) == [(contract.as_uri(), imported), (source.as_uri(), goal)]

        declaration, = occurrences(mapping, "clr_record(product,")
        calls = [(path, occurrences(path, "record(product)")) for path in sorted(contracts)]
        origin = calls[0][1][0]
        cursor = dict(origin, character=origin["character"] + 3)
        item, = request("completion", calls[0][0], cursor)
        assert item["label"] == "product" and item["textEdit"]["range"]["start"] == origin, item
        location, = request("definition", calls[0][0], origin)
        assert location["uri"] == mapping.as_uri() and location["range"]["start"] == declaration, location
        uses = request("references", mapping, declaration, context={"includeDeclaration": False})
        assert [(use["uri"], use["range"]["start"]) for use in uses] == [
            (path.as_uri(), pos) for path, positions in calls for pos in positions
        ], uses

        original = mapping.read_text(encoding="utf-8")
        # Both language providers use the same checked input conversions. A change to a
        # shared field must also update the warning on an unchanged, open source buffer.
        for path, before, after, bad, expected in [
            (provider, "available_units(Item,", "available_units(product(book, bad, 0, 10),", "bad", "in(record(product))"),
            (client, "calculate_price(Item, Quantity, Percent,", "calculate_price(Item, Quantity, 2147483648,",
             "2147483648", "in(int32)"),
        ]:
            text = path.read_text(encoding="utf-8").replace(before, after)
            session.open(path.as_uri(), text)
            warning, = [d for d in session.diagnostic(path.as_uri(), 1)["diagnostics"] if d["code"] == "DPL3056"]
            assert warning["severity"] == 2 and expected in warning["message"], warning
            start, end = (warning["range"][key] for key in ("start", "end"))
            assert text.splitlines()[start["line"]][start["character"]:end["character"]] == bad, warning
        session.open(mapping.as_uri(), original.replace("field('OnHand', int32)", "field('OnHand', atom)"))
        assert session.diagnostic(mapping.as_uri(), 1)["diagnostics"] == []
        assert not any(d["code"] == "DPL3056" for d in session.diagnostic(provider.as_uri(), 1)["diagnostics"])
        session.close_document(mapping.as_uri())
        assert any(d["code"] == "DPL3056" for d in session.diagnostic(provider.as_uri(), 1)["diagnostics"])
        for path in (provider, client):
            session.close_document(path.as_uri())
            assert session.diagnostic(path.as_uri(), None)["diagnostics"] == []

        def actions(path, warning, only="quickfix"):
            session.send({"id": "fix", "method": "textDocument/codeAction", "params": {
                "textDocument": {"uri": path.as_uri()}, "range": warning["range"],
                "context": {"diagnostics": [warning], "only": [only]}}})
            return session.reply("fix")["result"]

        # A missing result or an extra argument suggests the visible contract without
        # attaching navigation to a different predicate or reporting DPL3029 as well.
        for path, before, after, signature in [
            (provider, "available_units(Item, Units)", "available_units(Item)",
             "available_units(in(record(product)), out(integer))"),
            (client, "calculate_price(Item, Quantity, Percent, Quote)",
             "calculate_price(Item, Quantity, Percent)",
             "calculate_price(in(record(product)), in(integer), in(int32), out(record(quote)))"),
            (client, "calculate_price(Item, Quantity, Percent, Quote)",
             "calculate_price(Item, Quantity, Percent, Quote, extra)",
             "calculate_price(in(record(product)), in(integer), in(int32), out(record(quote)))"),
        ]:
            text = path.read_text(encoding="utf-8").replace(before, after)
            if path == client:
                # The VB.NET result must not unify with an existing head variable.
                text = text.replace("quote(Item, Quantity, Quote)", "quote(Item, Quantity, Result)")
            session.open(path.as_uri(), text, 2)
            diagnostics = session.diagnostic(path.as_uri(), 2)["diagnostics"]
            warning, = [d for d in diagnostics if d["code"] in ("DPL3057", "DPL3029")]
            assert warning["code"] == "DPL3057" and warning["severity"] == 2, warning
            assert signature in warning["message"], warning
            start, end = (warning["range"][key] for key in ("start", "end"))
            assert text.splitlines()[start["line"]][start["character"]:end["character"]] == before.split("(")[0]
            assert request("definition", path, start) == []
            assert actions(path, warning, "source.fixAll") == []
            if after.endswith("extra)"):
                assert actions(path, warning) == []
            else:
                discard, capture = actions(path, warning)
                variable = "Result" if path == provider else "Result2"
                assert capture["title"] == "Capture CLR result in " + variable, capture
                position = dict(start, character=start["character"] + len(after) - 1)
                for action, argument in [(discard, "_"), (capture, variable)]:
                    assert action["kind"] == "quickfix" and action["diagnostics"] == [warning], action
                    change, = action["edit"]["documentChanges"]
                    assert change["textDocument"] == {"uri": path.as_uri(), "version": 2}, change
                    edit, = change["edits"]
                    assert edit == {"newText": ", " + argument, "range": {"start": position, "end": position}}, edit
                insertion = capture["edit"]["documentChanges"][0]["edits"][0]["newText"]
                offset = text.index(after) + len(after) - 1
                corrected = text[:offset] + insertion + text[offset:]
                session.send({"method": "textDocument/didChange", "params": {
                    "textDocument": {"uri": path.as_uri(), "version": 3},
                    "contentChanges": [{"text": corrected}]}})
                updated = session.diagnostic(path.as_uri(), 3)["diagnostics"]
                assert not any(d["code"] == "DPL3057" for d in updated)
                assert any(d["code"] == "DPL3001" and f"'{variable}'" in d["message"] for d in updated), updated
                assert actions(path, warning) == []  # stale client diagnostic
                assert len(request("definition", path, start)) == 1
                # Use the captured result in the head and verify that the rule is clean.
                old_head = "available(Item, Units)" if path == provider else "quote(Item, Quantity, Result)"
                new_head = old_head[:old_head.rindex(" ") + 1] + variable + ")"
                session.send({"method": "textDocument/didChange", "params": {
                    "textDocument": {"uri": path.as_uri(), "version": 4},
                    "contentChanges": [{"text": corrected.replace(old_head, new_head)}]}})
                assert session.diagnostic(path.as_uri(), 4)["diagnostics"] == []
            session.close_document(path.as_uri())
            assert session.diagnostic(path.as_uri(), None)["diagnostics"] == []

        # A valid edit to a declaration invalidates both closed contracts without touching disk.
        session.open(mapping.as_uri(), original.replace("clr_record(product,", "clr_record(renamed,"))
        assert session.diagnostic(mapping.as_uri(), 1)["diagnostics"] == []
        for contract, positions in calls:
            errors = session.diagnostic(contract.as_uri(), None)["diagnostics"]
            assert positions and [error["code"] for error in errors] == ["DPL2021"] * len(positions), errors
            assert [error["range"]["start"] for error in errors] == positions, errors
        assert request("definition", calls[0][0], origin) == []
        assert request("definition", inventory, export) == []
        assert request("definition", source, goal) == []
        assert request("completion", calls[0][0], cursor) == []
        session.close_document(mapping.as_uri())
        for contract in contracts:
            assert session.diagnostic(contract.as_uri(), None)["diagnostics"] == []
        assert request("definition", calls[0][0], origin) == [location]
        assert request("definition", inventory, export) == [definition]
        assert request("definition", source, goal) == [target]
        session.finish()
    finally:
        session.close()


def main(command):
    if not command:
        raise SystemExit("Usage: verify-language-server-project.py <executable> [arguments...]")
    repository = Path(__file__).resolve().parents[2]
    check_shop(command, repository)
    sdk = repository / "src/DotProlog.Sdk/Sdk"
    with tempfile.TemporaryDirectory(prefix="DotProlog project # ") as directory:
        folder = Path(directory)
        project = folder / "test.dplproj"
        main_source = folder / "main.pl"
        main_source.write_text('run :- helper, atom_codes(_, "abc").', encoding="utf-8")
        (folder / "helper.pl").write_text("helper.", encoding="utf-8")
        (folder / "ignored.pl").write_text("broken(", encoding="utf-8")
        contract = folder / "main.dpli"
        contract.write_text(":- clr_module('Main').", encoding="utf-8")
        (folder / "ignored.dplmap").write_text("invalid.", encoding="utf-8")
        (folder / "settings.props").write_text('''<Project><PropertyGroup Condition="'$(Configuration)' == 'Release'">
<DotPrologLanguageMode>strict-iso</DotPrologLanguageMode><DotPrologFlags>double_quotes=codes</DotPrologFlags>
</PropertyGroup><PropertyGroup Condition="'$(Configuration)' != 'Release'">
<DotPrologFlags>double_quotes=chars</DotPrologFlags></PropertyGroup></Project>''', encoding="utf-8")
        project.write_text(f'''<Project Sdk="Microsoft.NET.Sdk" InitialTargets="DoNotRun">
<Import Project="{escape(str(sdk / 'Sdk.props'))}" />
<PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
<Import Project="settings.props" />
<Import Project="{escape(str(sdk / 'Sdk.targets'))}" />
<ItemGroup><PrologCompile Remove="ignored.pl" /><PrologMapping Remove="ignored.dplmap" /></ItemGroup>
<Target Name="DoNotRun"><Error Text="Evaluation must never execute targets" /></Target>
</Project>''', encoding="utf-8")
        def run(configuration, text=None):
            session = smoke.Session(command + ["--project", str(project), "--configuration", configuration])
            try:
                session.initialize()
                diagnostics = [session.diagnostic(main_source.as_uri(), None)]
                if text is not None:
                    session.open(main_source.as_uri(), text)
                    diagnostics.append(session.diagnostic(main_source.as_uri(), 1))
                session.finish()
                assert all(item.get("method") != "textDocument/publishDiagnostics" or
                           item["params"]["uri"] not in ((folder / "ignored.pl").as_uri(), (folder / "ignored.dplmap").as_uri())
                           for item in session.history)
                return diagnostics
            finally:
                session.close()
        debug = run("Debug")
        assert any(item["code"] == "DPL3011" for item in debug[0]["diagnostics"])
        release = run("Release")
        assert not any(item["code"] in ("DPL3011", "DPL3029") for item in release[0]["diagnostics"])
        strict = run("Release", "value(`text`).")
        assert strict[-1]["version"] == 1
        assert any(item["severity"] == 1 for item in strict[-1]["diagnostics"])
        contract.write_text(":- clr_module('Main'). :- clr_record(cart, 'Shop.Cart', cart, [field('Item', record(item))]).", encoding="utf-8")
        mapping = folder / "shared models.dplmap"
        session = smoke.Session(command + ["--project", str(project)])
        try:
            session.initialize(watch=True)
            assert session.diagnostic(contract.as_uri())["diagnostics"][0]["code"] == "DPL2021"
            mapping.write_text(":- clr_record(item, 'Shop.Item', item, [field('Name', atom)]).", encoding="utf-8")
            session.changed(mapping, 1)
            assert session.diagnostic(contract.as_uri())["diagnostics"] == []
            assert session.diagnostic(mapping.as_uri())["diagnostics"] == []
            mapping.write_text("invalid.", encoding="utf-8")
            session.changed(mapping)
            assert session.diagnostic(mapping.as_uri())["diagnostics"][0]["code"] == "DPL2022"
            mapping.unlink()
            session.changed(mapping, 3)
            assert session.diagnostic(mapping.as_uri())["diagnostics"] == []
            assert session.diagnostic(contract.as_uri())["diagnostics"][0]["code"] == "DPL2021"

            # Explicit item membership also works outside the default filename glob.
            linked = folder / "linked.layout"
            linked.write_text(":- clr_record(item, 'Shop.Item', item, [field('Name', atom)]).", encoding="utf-8")
            xml = project.read_text(encoding="utf-8")
            include = '<PrologMapping Include="linked.layout" />'
            project.write_text(xml.replace("</ItemGroup>", include + "</ItemGroup>"), encoding="utf-8")
            session.changed(project)
            assert session.diagnostic(linked.as_uri())["diagnostics"] == []
            assert session.diagnostic(contract.as_uri())["diagnostics"] == []
            project.write_text(xml.replace("</ItemGroup>", include * 2 + "</ItemGroup>"), encoding="utf-8")
            session.changed(project)
            assert session.diagnostic(linked.as_uri())["diagnostics"][0]["code"] == "DPL2020"
            session.finish()
        finally:
            session.close()
        assert not (folder / "obj").exists(), "Evaluation must not restore or generate build artifacts"
        (folder / "settings.props").write_text('<Project><PropertyGroup><DotPrologFlags>bad=true</DotPrologFlags></PropertyGroup></Project>', encoding="utf-8")
        failed = subprocess.run(command + ["--project", str(project)], input=b"", capture_output=True, timeout=45, check=False)
        assert failed.returncode == 65, failed.stderr.decode()
        assert failed.stdout == b""
        assert b"overridable flag" in failed.stderr
    print("PASS: MSBuild evaluation, configurations, flags, source removal, shop contracts, CLR input warnings, CLR arity warnings, result Quick Fix, named capture, mapping overlays and glob reload")


if __name__ == "__main__":
    main(sys.argv[1:])
