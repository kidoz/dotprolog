#!/usr/bin/env python3
"""Verify document outlines against a managed or native server over real stdio."""
import importlib.util
from pathlib import Path
import sys

sys.dont_write_bytecode = True
spec = importlib.util.spec_from_file_location("smoke", Path(__file__).with_name("verify-language-server.py"))
assert spec is not None and spec.loader is not None
smoke = importlib.util.module_from_spec(spec)
spec.loader.exec_module(smoke)


def check_shop(command, hierarchical):
    root = Path(__file__).resolve().parents[2] / "samples/MultilingualShop/Shop.Rules"
    models, stock = root / "models.dplmap", root / "inventory.dpli"
    session = smoke.Session(command + ["--project", str(root / "Shop.Rules.dplproj")])

    def outline(path):
        session.send({"id": "symbols", "method": "textDocument/documentSymbol",
                      "params": {"textDocument": {"uri": path.as_uri()}}})
        return session.reply("symbols")["result"]

    def names(items):
        return [item["name"] for item in items]

    try:
        session.initialize(hierarchical=hierarchical)
        contract, records = outline(stock), outline(models)
        if hierarchical:
            assert names(contract) == ["Inventory"], contract
            bindings = contract[0]["children"]
            assert names(bindings) == ["available_units/2", "available/2"]
            assert bindings[0]["detail"] == "Import · Shop.Inventory.Stock.AvailableUnits"
            assert bindings[1]["detail"] == "Export · det"
            assert names(records) == ["product", "quote"]
            assert names(records[0]["children"]) == ["Sku", "OnHand", "Reserved", "UnitCents"]
            field = records[0]["children"][0]
            assert field["detail"] == "atom"
            selection = field["selectionRange"]
        else:
            assert names(contract) == ["Inventory", "available_units/2", "available/2"]
            assert names(records)[:5] == ["product", "Sku", "OnHand", "Reserved", "UnitCents"]
            assert all(item["location"]["uri"] == models.as_uri() for item in records)
            assert records[1]["containerName"] == "product"
            selection = records[1]["location"]["range"]
        original = models.read_text(encoding="utf-8")
        column = original.splitlines()[1].index("'Sku'")
        assert selection == {"start": {"line": 1, "character": column}, "end": {"line": 1, "character": column + 5}}
        session.open(models.as_uri(), original.replace("clr_record(product,", "clr_record(goods,") + "\n:- clr_record(")
        assert names(outline(models))[0] == "goods"
        assert outline(stock) == contract
        session.close_document(models.as_uri())
        assert outline(models) == records
        session.finish()
    finally:
        session.close()


def main(command):
    for hierarchical in (False, True):
        check_shop(command, hierarchical)
        session = smoke.Session(command)
        uri = "untitled:outline"
        try:
            session.initialize(hierarchical=hierarchical)
            source = ":- module(m, []).\r\n'p😀'(a).\r\n'p😀'(b).\r\ng(X), [X] --> [X].\r\nbroken("
            session.open(uri, source)
            session.send({"id": "outline", "method": "textDocument/documentSymbol",
                          "params": {"textDocument": {"uri": uri}}})
            symbols = session.reply("outline")["result"]
            assert [item["name"] for item in symbols] == ["m:p😀/1", "m:g//1"], symbols
            if hierarchical:
                assert len(symbols[0]["children"]) == 2
                assert symbols[0]["selectionRange"] == {"start": {"line": 1, "character": 0}, "end": {"line": 1, "character": 5}}
                assert symbols[1]["detail"] == "DCG"
            else:
                assert symbols[0]["location"]["uri"] == uri
                assert symbols[0]["containerName"] == "m"
            for version in range(2, 12):
                session.send({"method": "textDocument/didChange", "params": {
                    "textDocument": {"uri": uri, "version": version},
                    "contentChanges": [{"text": "latest." if version == 11 else "obsolete."}]}})
            session.send({"id": "latest", "method": "textDocument/documentSymbol",
                          "params": {"textDocument": {"uri": uri}}})
            assert [item["name"] for item in session.reply("latest")["result"]] == ["latest/0"]
            session.close_document(uri)
            session.send({"id": "closed", "method": "textDocument/documentSymbol",
                          "params": {"textDocument": {"uri": uri}}})
            assert session.reply("closed")["result"] == []
            session.finish()
        finally:
            session.close()
    print("PASS: hierarchical/flat source and contract outlines, record fields, CLR bindings, Unicode, DCGs and unsaved recovery")


if __name__ == "__main__":
    if len(sys.argv) < 2:
        raise SystemExit("Usage: verify-language-server-symbols.py <executable> [arguments...]")
    main(sys.argv[1:])
