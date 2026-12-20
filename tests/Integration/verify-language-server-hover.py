#!/usr/bin/env python3
"""Verify builtin, binding and record hover over managed/native stdio, including unsaved updates."""
import importlib.util
from pathlib import Path
import sys

sys.dont_write_bytecode = True
spec = importlib.util.spec_from_file_location("smoke", Path(__file__).with_name("verify-language-server.py"))
assert spec is not None and spec.loader is not None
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
        providers = session.reply(1)["result"]["capabilities"]
        assert providers["hoverProvider"] is True and "codeLensProvider" not in providers
        session.send({"method": "initialized", "params": {}})
        result = hover(session, "product", column, line, stock.as_uri())
        assert result["range"] == {"start": {"line": line, "character": column},
                                   "end": {"line": line, "character": column + 7}}
        contents = result["contents"]
        assert contents["kind"] == kind and contents["value"].startswith("```") == (kind == "markdown")
        fence = "\n```" if kind == "markdown" else ""
        assert contents["value"].endswith("\n4 references\n0 constructor uses" + fence), contents
        for expected in ("Shop.Models.Product", "product/4", "models.dplmap:1", "Sku  atom → string", "UnitCents  int32 → int"):
            assert expected in contents["value"], contents

        def binding(path, marker, name, calls=1):
            row, col = next((i, text.index(marker)) for i, text in
                            enumerate(path.read_text(encoding="utf-8").splitlines()) if marker in text)
            info = hover(session, name, col + 1, row, path.as_uri())
            assert info and info["range"] == {"start": {"line": row, "character": col},
                                              "end": {"line": row, "character": col + len(name)}}, info
            assert info["contents"]["kind"] == kind
            text = info["contents"]["value"]
            assert text.startswith("```text\n") == (kind == "markdown")
            count = f"{calls} Prolog call" + ("" if calls == 1 else "s")
            assert text.endswith("\n" + count + ("\n```" if kind == "markdown" else "")), text
            return text

        checkout = root / "checkout.dpli"
        product_layout = ("Shared record product → Shop.Models.Product\nproduct/4 · models.dplmap:1\n"
                          "  Sku  atom → string\n  OnHand  int32 → int\n"
                          "  Reserved  int32 → int\n  UnitCents  int32 → int")
        quote_layout = ("Shared record quote → Shop.Models.Quote\nquote/4 · models.dplmap:5\n"
                        "  Sku  atom → string\n  Quantity  integer → long\n"
                        "  DiscountPercent  int32 → int\n  TotalCents  integer → long")
        both_layouts = product_layout + "\n\n" + quote_layout
        for path, name, signature in [
            (stock, "available_units", "static long Shop.Inventory.Stock.AvailableUnits(Shop.Models.Product)"),
            (checkout, "calculate_price", "static Shop.Models.Quote Shop.Discounts.Pricing.Calculate(Shop.Models.Product, long, int)"),
        ]:
            declaration = binding(path, name + "/", name)
            assert declaration == binding(path.with_suffix(".pl"), name + "(", name)
            assert signature in declaration and "in(record(product)) → Shop.Models.Product" in declaration, declaration
            assert "· det · " + path.name + ":2" in declaration, declaration
            layouts = product_layout if path == stock else both_layouts
            assert declaration.endswith("\n\n" + layouts + "\n1 Prolog call" + fence), declaration
        available = binding(stock, "available/2", "available")
        assert available == binding(checkout.with_suffix(".pl"), "available(Item", "available")
        assert "long Available(Shop.Models.Product item)" in available, available
        assert available.endswith("\n\n" + product_layout + "\n1 Prolog call" + fence), available
        quote = binding(checkout, "quote/3", "quote", 0)
        assert quote == binding(checkout.with_suffix(".pl"), "quote(Item", "quote", 0)
        assert "Export quote/3 · semidet" in quote, quote
        assert "bool TryQuote(Shop.Models.Product item, long quantity, out Shop.Models.Quote result)" in quote, quote
        assert quote.endswith("\n\n" + both_layouts + "\n0 Prolog calls" + fence), quote
        session.open(checkout.as_uri(), checkout.read_text(encoding="utf-8").replace("'Calculate'", "'CalculateNew'"))
        changed_method = binding(checkout.with_suffix(".pl"), "calculate_price(", "calculate_price")
        assert "Pricing.CalculateNew(" in changed_method, changed_method
        session.close_document(checkout.as_uri())
        assert "Pricing.Calculate(" in binding(checkout.with_suffix(".pl"), "calculate_price(", "calculate_price")

        probes = {}

        def constructor(path, goal, token):
            source = path.read_text(encoding="utf-8").rstrip()
            row = len(source.splitlines())
            call = "probe :- write('😀'), " + goal + "."
            probes[path] = (row, call)
            session.open(path.as_uri(), source + "\r\n" + call)
            start = len(call[:call.index(token)].encode("utf-16-le")) // 2
            info = hover(session, token, start + 1, row, path.as_uri())
            assert info["range"] == {"start": {"line": row, "character": start},
                                     "end": {"line": row, "character": start + len(token)}}, info
            assert info["contents"]["kind"] == kind
            return info["contents"], row, start

        original = models.read_text(encoding="utf-8")

        def functor_hover(text, row, token, expected):
            declaration = text.splitlines()[row]
            start = len(declaration[:declaration.rindex(token)].encode("utf-16-le")) // 2
            end = start + len(token.encode("utf-16-le")) // 2
            info = hover(session, "declared-functor", start + 1, row, models.as_uri())
            assert info == {"contents": expected, "range": {"start": {"line": row, "character": start},
                                                          "end": {"line": row, "character": end}}}, info
            assert hover(session, "after-functor", end, row, models.as_uri()) is None

        def property_hover(text, owner, name, types, count):
            token = f"'{name}'"
            lines = text.splitlines()
            declaration = next(i for i, value in enumerate(lines) if f"'Shop.Models.{owner}'" in value)
            row = next(i for i in range(declaration, len(lines)) if token in lines[i])
            col = len(lines[row].split(token)[0].encode("utf-16-le")) // 2
            info = hover(session, f"{owner}-{name}", col + 1, row, models.as_uri())
            expected = f"Shop.Models.{owner}.{name} · {types}\n{count}"
            if kind == "markdown":
                expected = f"```text\n{expected}\n```"
            assert info == {"contents": {"kind": kind, "value": expected},
                            "range": {"start": {"line": row, "character": col},
                                      "end": {"line": row, "character": col + len(token)}}}, info
            return info["contents"]

        def argument_hover(path, token, expected, last=False):
            row, call = probes[path]
            index = call.rindex(token) if last else call.index(token)
            start = len(call[:index].encode("utf-16-le")) // 2
            end = start + len(token.encode("utf-16-le")) // 2
            info = hover(session, "argument", end - 1, row, path.as_uri())
            if expected is None:
                assert info is None, info
                return
            assert info == {"contents": expected, "range": {"start": {"line": row, "character": start},
                                                          "end": {"line": row, "character": end}}}, info
            assert hover(session, "after-argument", end, row, path.as_uri()) is None

        inventory = stock.with_suffix(".pl")
        functor_hover(original, 0, "product", contents)
        property_hover(original, "Product", "Sku", "atom → string", "0 references")
        product, row, start = constructor(inventory, "available_units('product'('blue 😀', 8, 3, 249), _)", "'product'")
        assert product["value"].endswith("\n4 references\n1 constructor use" + fence), product
        assert hover(session, "one-product", column, line, stock.as_uri())["contents"] == product
        assert binding(stock, "available_units/2", "available_units", 2) == binding(
            inventory, "available_units(", "available_units", 2)
        sku = property_hover(original, "Product", "Sku", "atom → string", "1 reference")
        argument_hover(inventory, "'blue 😀'", sku)
        argument_hover(inventory, "8", property_hover(original, "Product", "OnHand", "int32 → int", "1 reference"))
        property_hover(original, "Quote", "Sku", "atom → string", "0 references")
        fields = ["Sku  atom → string", "OnHand  int32 → int", "Reserved  int32 → int", "UnitCents  int32 → int"]
        positions = [product["value"].index(field) for field in fields]
        assert positions == sorted(positions), product
        sales = checkout.with_suffix(".pl")
        result_info, _, _ = constructor(sales, "calculate_price(product(sku, 8, 3, 249), 2, 0, quote(sku, 2, 0, 498)), "
                                               "available(_, _), quote(_, 1, _)", "quote")
        assert binding(checkout, "calculate_price/4", "calculate_price", 2) == binding(
            sales, "calculate_price(", "calculate_price", 2)
        assert binding(stock, "available/2", "available", 2) == binding(sales, "available(Item", "available", 2)
        assert binding(checkout, "quote/3", "quote") == binding(sales, "quote(Item", "quote")
        for expected in ("Shared record quote → Shop.Models.Quote", "quote/4 · models.dplmap:5", "TotalCents  integer → long"):
            assert expected in result_info["value"], result_info
        assert result_info["value"].endswith("\n2 references\n1 constructor use" + fence), result_info
        both = hover(session, "both-products", start, row, inventory.as_uri())["contents"]
        assert both["value"].endswith("\n4 references\n2 constructor uses" + fence), both
        functor_hover(original, 0, "product", both)
        functor_hover(original, 4, "quote", result_info)
        both_skus = property_hover(original, "Product", "Sku", "atom → string", "2 references")
        argument_hover(inventory, "'blue 😀'", both_skus)
        argument_hover(sales, "sku", both_skus)
        quote_sku = property_hover(original, "Quote", "Sku", "atom → string", "1 reference")
        argument_hover(sales, "sku", quote_sku, last=True)

        # An edit in the VB binding changes the shared count in the F# contract and its Prolog caller.
        edited = checkout.read_text(encoding="utf-8").replace("in(record(product))", "in(atom)", 1)
        session.open(checkout.as_uri(), edited)
        fewer = hover(session, "fewer", column, line, stock.as_uri())["contents"]
        assert fewer["value"].endswith("\n3 references\n1 constructor use" + fence), fewer
        assert hover(session, "record-declaration", original.index("product"), 0, models.as_uri())["contents"] == fewer
        assert hover(session, "record-constructor", start, row, inventory.as_uri())["contents"] == fewer
        functor_hover(original, 0, "product", fewer)
        argument_hover(inventory, "'blue 😀'", sku)
        argument_hover(sales, "sku", None)
        argument_hover(sales, "sku", quote_sku, last=True)
        session.close_document(checkout.as_uri())
        assert hover(session, "restored-count", start, row, inventory.as_uri())["contents"] == both

        property_hover(original, "Quote", "Sku", "atom → string", "1 reference")
        session.close_document(sales.as_uri())
        overlay = "% unsaved\n" + original.replace("field('UnitCents', int32)", "/* 😀 */ field('UnitCents', integer)")
        overlay = overlay.replace(", product,", ", /* 😀 */ 'product',")
        session.open(models.as_uri(), overlay)
        argument_hover(inventory, "249", property_hover(overlay, "Product", "UnitCents", "integer → long", "1 reference"))
        changed = hover(session, "overlay", column, line, stock.as_uri())["contents"]
        assert "UnitCents  integer → long" in changed["value"] and "models.dplmap:2" in changed["value"]
        edited_layout = product_layout.replace("dplmap:1", "dplmap:2").replace("UnitCents  int32 → int", "UnitCents  integer → long")
        assert edited_layout in binding(inventory, "available_units(", "available_units", 2)
        assert edited_layout in binding(checkout, "quote/3", "quote", 0)
        assert hover(session, "decl", original.index("product"), 1, models.as_uri())["contents"] == changed
        assert hover(session, "constructor-edit", start, row, inventory.as_uri())["contents"] == changed
        functor_hover(overlay, 1, "'product'", changed)
        session.close_document(models.as_uri())
        argument_hover(inventory, "249", property_hover(original, "Product", "UnitCents", "int32 → int", "1 reference"))
        assert hover(session, "restored", column, line, stock.as_uri())["contents"] == product
        assert hover(session, "constructor-restored", start, row, inventory.as_uri())["contents"] == product
        session.close_document(inventory.as_uri())
        property_hover(original, "Product", "UnitCents", "int32 → int", "0 references")
        binding(stock, "available_units/2", "available_units")
        assert hover(session, "no-products", column, line, stock.as_uri()) == result
        functor_hover(original, 0, "product", contents)
        assert binding(stock, "available/2", "available") == available
        assert binding(checkout, "quote/3", "quote", 0) == quote
        binding(checkout, "calculate_price/4", "calculate_price")

        # A collection field has one reference even when it contains two constructors.
        nested = original.replace("field('Sku', atom)", "field('Sku', list(record(quote)))", 1)
        session.open(models.as_uri(), nested)
        values = "[quote(a, 1, 0, 4), quote(b, 2, 0, 8)]"
        constructor(inventory, f"available_units(product({values}, 8, 3, 249), _)", "product")
        layout = ("list(record(quote)) → IReadOnlyList<Shop.Models.Quote>\n\n"
                  "Shared record quote → Shop.Models.Quote\nquote/4 · models.dplmap:5\n"
                  "  Sku  atom → string\n  Quantity  integer → long\n"
                  "  DiscountPercent  int32 → int\n  TotalCents  integer → long")
        argument_hover(inventory, values, property_hover(nested, "Product", "Sku", layout, "1 reference"))
        property_hover(nested, "Quote", "Sku", "atom → string", "2 references")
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
    print("PASS: builtin, record and contract predicate hover, predicate layout previews, Prolog call counts, constructor hover, declared functor hover, record reference counts, constructor use counts, mapped property hover, argument hover, nested property previews, negotiated markup, UTF-16 ranges, shadowing, data exclusion, current edits and StrictIso notes")


if __name__ == "__main__":
    if len(sys.argv) < 2:
        raise SystemExit("Usage: verify-language-server-hover.py <executable> [arguments...]")
    main(sys.argv[1:])
