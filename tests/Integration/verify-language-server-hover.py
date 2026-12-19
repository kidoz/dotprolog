#!/usr/bin/env python3
"""Verify builtin, binding and record hover over managed/native stdio, including unsaved updates."""
import importlib.util
from pathlib import Path
import sys

sys.dont_write_bytecode = True
spec = importlib.util.spec_from_file_location("smoke", Path(__file__).with_name("verify-language-server.py"))
smoke = importlib.util.module_from_spec(spec)
spec.loader.exec_module(smoke)


def hover(session, identifier, character, line=0, uri="untitled:hover"):
    session.send({"id": identifier, "method": "textDocument/hover", "params": {
        "textDocument": {"uri": uri}, "position": {"line": line, "character": character}}})
    return session.reply(identifier)["result"]


def check_shop(command, kind):
    root = Path(__file__).resolve().parents[2] / "samples/MultilingualShop/Shop.Rules"
    models, stock = root / "models.dplmap", root / "inventory.dpli"
    line, column = next((i, text.index("product")) for i, text in enumerate(stock.read_text(encoding="utf-8").splitlines())
                        if "record(product)" in text)
    session = smoke.Session(command + ["--project", str(root / "Shop.Rules.dplproj")])
    try:
        session.send({"id": 1, "method": "initialize", "params": {"capabilities": {
            "textDocument": {"hover": {"contentFormat": [kind]}}}}})
        assert session.reply(1)["result"]["capabilities"]["hoverProvider"] is True
        session.send({"method": "initialized", "params": {}})
        result = hover(session, "product", column, line, stock.as_uri())
        assert result["range"] == {"start": {"line": line, "character": column},
                                   "end": {"line": line, "character": column + 7}}
        contents = result["contents"]
        assert contents["kind"] == kind and contents["value"].startswith("```") == (kind == "markdown")
        for expected in ("Shop.Models.Product", "product/4", "models.dplmap:1", "Sku  atom → string", "UnitCents  int32 → int"):
            assert expected in contents["value"], contents

        def binding(path, marker, name):
            row, col = next((i, text.index(marker)) for i, text in
                            enumerate(path.read_text(encoding="utf-8").splitlines()) if marker in text)
            info = hover(session, name, col + 1, row, path.as_uri())
            assert info and info["range"] == {"start": {"line": row, "character": col},
                                              "end": {"line": row, "character": col + len(name)}}, info
            assert info["contents"]["kind"] == kind
            text = info["contents"]["value"]
            assert text.startswith("```text\n") == (kind == "markdown")
            return text

        checkout = root / "checkout.dpli"
        for path, name, signature in [
            (stock, "available_units", "static long Shop.Inventory.Stock.AvailableUnits(Shop.Models.Product)"),
            (checkout, "calculate_price", "static Shop.Models.Quote Shop.Discounts.Pricing.Calculate(Shop.Models.Product, long, int)"),
        ]:
            declaration = binding(path, name + "/", name)
            assert declaration == binding(path.with_suffix(".pl"), name + "(", name)
            assert signature in declaration and "in(record(product)) → Shop.Models.Product" in declaration, declaration
            assert "· det · " + path.name + ":2" in declaration, declaration
        available = binding(stock, "available/2", "available")
        assert available == binding(checkout.with_suffix(".pl"), "available(Item", "available")
        assert "long Available(Shop.Models.Product item)" in available, available
        quote = binding(checkout, "quote/3", "quote")
        assert quote == binding(checkout.with_suffix(".pl"), "quote(Item", "quote")
        assert "Export quote/3 · semidet" in quote, quote
        assert "bool TryQuote(Shop.Models.Product item, long quantity, out Shop.Models.Quote result)" in quote, quote
        session.open(checkout.as_uri(), checkout.read_text(encoding="utf-8").replace("'Calculate'", "'CalculateNew'"))
        changed_method = binding(checkout.with_suffix(".pl"), "calculate_price(", "calculate_price")
        assert "Pricing.CalculateNew(" in changed_method, changed_method
        session.close_document(checkout.as_uri())
        assert "Pricing.Calculate(" in binding(checkout.with_suffix(".pl"), "calculate_price(", "calculate_price")

        def constructor(path, goal, token):
            source = path.read_text(encoding="utf-8").rstrip()
            row = len(source.splitlines())
            call = "probe :- write('😀'), " + goal + "."
            session.open(path.as_uri(), source + "\r\n" + call)
            start = len(call[:call.index(token)].encode("utf-16-le")) // 2
            info = hover(session, token, start + 1, row, path.as_uri())
            assert info["range"] == {"start": {"line": row, "character": start},
                                     "end": {"line": row, "character": start + len(token)}}, info
            assert info["contents"]["kind"] == kind
            return info["contents"], row, start

        inventory = stock.with_suffix(".pl")
        product, row, start = constructor(inventory, "available_units('product'(sku, 8, 3, 249), _)", "'product'")
        assert product == contents
        fields = ["Sku  atom → string", "OnHand  int32 → int", "Reserved  int32 → int", "UnitCents  int32 → int"]
        positions = [product["value"].index(field) for field in fields]
        assert positions == sorted(positions), product
        result_info, _, _ = constructor(checkout.with_suffix(".pl"), "calculate_price(_, 2, 0, quote(sku, 2, 0, 498))", "quote")
        for expected in ("Shared record quote → Shop.Models.Quote", "quote/4 · models.dplmap:5", "TotalCents  integer → long"):
            assert expected in result_info["value"], result_info

        original = models.read_text(encoding="utf-8")
        overlay = "% unsaved\n" + original.replace("field('UnitCents', int32)", "field('UnitCents', integer)")
        session.open(models.as_uri(), overlay)
        changed = hover(session, "overlay", column, line, stock.as_uri())["contents"]
        assert "UnitCents  integer → long" in changed["value"] and "models.dplmap:2" in changed["value"]
        assert hover(session, "decl", original.index("product"), 1, models.as_uri())["contents"] == changed
        assert hover(session, "constructor-edit", start, row, inventory.as_uri())["contents"] == changed
        session.close_document(models.as_uri())
        assert hover(session, "restored", column, line, stock.as_uri()) == result
        assert hover(session, "constructor-restored", start, row, inventory.as_uri())["contents"] == product
        session.close_document(inventory.as_uri())
        session.close_document(checkout.with_suffix(".pl").as_uri())
        session.finish()
    finally:
        session.close()


def main(command):
    for kind in ("plaintext", "markdown"):
        check_shop(command, kind)
        session = smoke.Session(command)
        try:
            session.send({"id": 1, "method": "initialize", "params": {"capabilities": {
                "textDocument": {"hover": {"contentFormat": [kind]}}}}})
            assert session.reply(1)["result"]["capabilities"]["hoverProvider"] is True
            session.send({"method": "initialized", "params": {}})
            line = "run :- write('😀'), 'member'(a, [])."
            session.open("untitled:hover", "% comment\r\n" + line)
            # Compute protocol columns independently in UTF-16 code units.
            column = len(line[:line.index("'member'")].encode("utf-16-le")) // 2
            result = hover(session, "builtin", column + 1, line=1)
            assert result["contents"]["kind"] == kind
            assert "member/2" in result["contents"]["value"]
            assert "list member" in result["contents"]["value"]
            assert result["range"] == {"start": {"line": 1, "character": column}, "end": {"line": 1, "character": column + 8}}
            session.send({"method": "textDocument/didChange", "params": {"textDocument": {
                "uri": "untitled:hover", "version": 2}, "contentChanges": [{"text": "member(_, _). run :- member(a, [])."}]}})
            assert hover(session, "shadowed", 20) is None
            session.send({"method": "textDocument/didChange", "params": {"textDocument": {
                "uri": "untitled:hover", "version": 3}, "contentChanges": [{"text": "run :- write(member(a, []))."}]}})
            assert hover(session, "data", 13) is None
            assert "write/1" in hover(session, "writer", 7)["contents"]["value"]
            session.close_document("untitled:hover")
            assert hover(session, "closed", 7) is None
            session.finish()
        finally:
            session.close()
    session = smoke.Session(command + ["--mode", "strict-iso"])
    try:
        session.initialize()
        session.open("untitled:hover", "run :- member(a, []).\n")
        assert "unavailable" in hover(session, "strict", 7)["contents"]["value"]
        session.finish()
    finally:
        session.close()
    print("PASS: builtin, record and contract predicate hover, constructor hover, negotiated markup, UTF-16 ranges, shadowing, data exclusion, current edits and StrictIso notes")


if __name__ == "__main__":
    if len(sys.argv) < 2:
        raise SystemExit("Usage: verify-language-server-hover.py <executable> [arguments...]")
    main(sys.argv[1:])
