#!/usr/bin/env python3
"""Verify CLR import signature help against MultilingualShop over managed/native stdio."""
import importlib.util
from pathlib import Path
import sys

sys.dont_write_bytecode = True
spec = importlib.util.spec_from_file_location("smoke", Path(__file__).with_name("verify-language-server.py"))
assert spec is not None and spec.loader is not None
smoke = importlib.util.module_from_spec(spec)
spec.loader.exec_module(smoke)


def check_shop(command, offsets):
    root = Path(__file__).resolve().parents[2] / "samples/MultilingualShop/Shop.Rules"
    session = smoke.Session(command + ["--project", str(root / "Shop.Rules.dplproj")])
    try:
        capabilities = {"textDocument": {"signatureHelp": {"signatureInformation": {
            "parameterInformation": {"labelOffsetSupport": True}}}}} if offsets else {}
        session.send({"id": 1, "method": "initialize", "params": {"capabilities": capabilities}})
        provider = session.reply(1)["result"]["capabilities"]["signatureHelpProvider"]
        assert provider["triggerCharacters"] == ["(", ","], provider
        assert ")" in provider["retriggerCharacters"], provider
        session.send({"method": "initialized", "params": {}})

        def request(path, row, column):
            session.send({"id": "signature", "method": "textDocument/signatureHelp", "params": {
                "textDocument": {"uri": path.as_uri()}, "position": {"line": row, "character": column}}})
            return session.reply("signature")

        def field(path, row, prefix, index, label, documentation, count=0):
            column = len(prefix.encode("utf-16-le")) // 2
            result = request(path, row, column)["result"]
            assert result["activeParameter"] == index, result
            signature, = result["signatures"]
            parameter = signature["parameters"][index]
            token = parameter["label"]
            if offsets:
                start, end = token
                token = signature["label"].encode("utf-16-le")[2 * start:2 * end].decode("utf-16-le")
            suffix = "1 reference" if count == 1 else f"{count} references"
            assert token == label and parameter["documentation"] == documentation + "\n" + suffix, parameter
            uses = "1 constructor use" if count == 1 else f"{count} constructor uses"
            assert signature["documentation"].endswith("\n" + uses), signature
            return signature

        layouts = {
            "Shop.Models.Product": ("Shared record product → Shop.Models.Product\nproduct/4 · models.dplmap:1"
                                    "\n  Sku  atom → string\n  OnHand  int32 → int\n  Reserved  int32 → int"
                                    "\n  UnitCents  int32 → int"),
            "Shop.Models.Quote": ("Shared record quote → Shop.Models.Quote\nquote/4 · models.dplmap:5"
                                  "\n  Sku  atom → string\n  Quantity  integer → long\n  DiscountPercent  int32 → int"
                                  "\n  TotalCents  integer → long"),
        }
        for file, name, method, parameters in [
            ("inventory", "available_units", "static long Shop.Inventory.Stock.AvailableUnits(Shop.Models.Product)",
             [("in(record(product))", "Shop.Models.Product"), ("out(integer)", "long")]),
            ("checkout", "calculate_price",
             "static Shop.Models.Quote Shop.Discounts.Pricing.Calculate(Shop.Models.Product, long, int)",
             [("in(record(product))", "Shop.Models.Product"), ("in(integer)", "long"),
              ("in(int32)", "int"), ("out(record(quote))", "Shop.Models.Quote")]),
        ]:
            path = root / (file + ".pl")
            source = path.read_text(encoding="utf-8").rstrip()
            row, line = next((i, text) for i, text in enumerate(source.splitlines()) if name + "(" in text)
            columns = [line.index("(") + 1] + [i + 1 for i, char in enumerate(line) if char == ","]
            assert len(columns) == len(parameters)
            for index, (token, clr_type) in enumerate(parameters):
                result = request(path, row, columns[index])["result"]
                assert result["activeSignature"] == 0 and result["activeParameter"] == index, result
                signature, = result["signatures"]
                assert signature["documentation"] == method + "\n1 Prolog call", signature
                assert signature["label"] == name + "(" + ", ".join(p[0] for p in parameters) + ")"
                parameter = signature["parameters"][index]
                label = parameter["label"]
                if offsets:
                    start, end = label
                    label = signature["label"].encode("utf-16-le")[2 * start:2 * end].decode("utf-16-le")
                role = "Return value" if index == len(parameters) - 1 else "Input"
                expected = f"{role} · {token} → {clr_type}"
                if clr_type in layouts:
                    expected += "\n\n" + layouts[clr_type]
                assert label == token and parameter["documentation"] == expected, parameter
                # Compare the same argument in the unmodified shop, including the VB return slot.
                variable = line[columns[index]:].split(",")[0].split(")")[0].strip()
                column = line.index(variable, columns[index])
                session.send({"id": "suggestions", "method": "textDocument/completion", "params": {
                    "textDocument": {"uri": path.as_uri()}, "position": {"line": row, "character": column}}})
                choices = {item["label"]: item for item in session.reply("suggestions")["result"]}
                assert variable in choices, choices
                assert choices[variable]["textEdit"]["range"]["end"]["character"] == column + len(variable)
                if index == len(parameters) - 1:
                    assert {"_", "Result"} <= choices.keys(), choices
                for choice in choices.values():
                    assert choice.get("documentation") == layouts.get(clr_type), choice
            assert request(path, row, line.index(")") + 1)["result"] is None
            assert request(path, row, -1)["error"]["code"] == -32602

            tail = "probe :- " + name + "(product('😀,x', 9, 2, 10), "
            session.open(path.as_uri(), source + "\n" + tail)
            position = (len(source.splitlines()), len(tail.encode("utf-16-le")) // 2)
            prefix = tail.split("9,")[0]
            product = field(path, position[0], prefix, 1, "OnHand: int32", "Shop.Models.Product.OnHand · int32 → int")
            assert product["label"] == "product(Sku: atom, OnHand: int32, Reserved: int32, UnitCents: int32)", product
            assert product["documentation"] == "Input · record(product) → Shop.Models.Product\n0 constructor uses", product
            field(path, position[0], prefix + "9, ", 2, "Reserved: int32", "Shop.Models.Product.Reserved · int32 → int")
            mapping = root / "models.dplmap"
            def input_preview():
                result = request(path, row, columns[0])["result"]
                return result["signatures"][0]["parameters"][0]["documentation"]

            original = input_preview()
            session.open(mapping.as_uri(), mapping.read_text(encoding="utf-8").replace(
                "field('OnHand', int32)", "field('Available', integer)"))
            assert input_preview() == original.replace("OnHand  int32 → int", "Available  integer → long")
            field(path, position[0], prefix, 1, "Available: integer", "Shop.Models.Product.Available · integer → long")
            session.close_document(mapping.as_uri())
            assert input_preview() == original
            assert field(path, position[0], prefix, 1, "OnHand: int32", "Shop.Models.Product.OnHand · int32 → int") == product
            # A parsed use in another unsaved module counts even while this clause is unfinished.
            other = root / ("checkout.pl" if file == "inventory" else "inventory.pl")
            call = ("calculate_price(product(book, 9, 2, 10), 2, 0, _)" if file == "inventory"
                    else "available_units(product(book, 9, 2, 10), _)")
            args = "Item, _" if file == "inventory" else "Item, 2, 0, _"
            session.open(other.as_uri(), other.read_text(encoding="utf-8") +
                         f"\ncheck(Item) :- {call}, {name}({args}).")
            field(path, position[0], prefix, 1, "OnHand: int32", "Shop.Models.Product.OnHand · int32 → int", count=1)
            updated = request(path, *position)["result"]
            assert updated["signatures"][0]["documentation"] == method + "\n2 Prolog calls", updated
            session.close_document(other.as_uri())
            assert field(path, position[0], prefix, 1, "OnHand: int32", "Shop.Models.Product.OnHand · int32 → int") == product
            edited = request(path, *position)["result"]
            assert edited["activeParameter"] == 1, edited
            assert edited["signatures"][0]["documentation"] == method + "\n1 Prolog call", edited
            contract = path.with_suffix(".dpli")
            session.open(contract.as_uri(), contract.read_text(encoding="utf-8").replace(name + "/", "replacement/"))
            assert request(path, *position)["result"] is None
            session.close_document(contract.as_uri())
            assert request(path, *position)["result"] == edited
            if file == "checkout":
                result_call = tail + "Quantity, Percent, quote(book, 2, "
                session.send({"method": "textDocument/didChange", "params": {
                    "textDocument": {"uri": path.as_uri(), "version": 2},
                    "contentChanges": [{"text": source + "\n" + result_call}]}})
                quote = field(path, position[0], result_call, 2, "DiscountPercent: int32",
                              "Shop.Models.Quote.DiscountPercent · int32 → int")
                assert quote["documentation"] == "Return value · record(quote) → Shop.Models.Quote\n0 constructor uses", quote
            finished = result_call + "0, 20))." if file == "checkout" else tail + "_)."
            session.send({"method": "textDocument/didChange", "params": {
                "textDocument": {"uri": path.as_uri(), "version": 3},
                "contentChanges": [{"text": source + "\n" + finished}]}})
            assert request(path, *position)["result"] == updated
            field(path, position[0], prefix, 1, "OnHand: int32", "Shop.Models.Product.OnHand · int32 → int", count=1)
            if file == "checkout":
                field(path, position[0], result_call, 2, "DiscountPercent: int32",
                      "Shop.Models.Quote.DiscountPercent · int32 → int", count=1)

            # Wrap an F# input or a VB.NET result in a shared record without saving.
            inner = "product" if file == "inventory" else "quote"
            clr = "Shop.Models." + inner.title()
            package = f":- clr_record(parcel, 'Shop.Models.Parcel', parcel, [field('Value', record({inner}))])."
            session.open(mapping.as_uri(), mapping.read_text(encoding="utf-8") + "\n" + package)
            session.open(contract.as_uri(), contract.read_text(encoding="utf-8").replace(
                f"record({inner})", "record(parcel)", 1))
            before = "probe :- " + name + ("(" if file == "inventory" else "(Item, 2, 0, ")
            wrapped = before + "parcel(" + inner + "(book, 2, 0, 20))" + (", _)." if file == "inventory" else ").")
            session.send({"method": "textDocument/didChange", "params": {
                "textDocument": {"uri": path.as_uri(), "version": 4},
                "contentChanges": [{"text": source + "\n" + wrapped}]}})
            field(path, position[0], before + "parcel(", 0, f"Value: record({inner})",
                  f"Shop.Models.Parcel.Value · record({inner}) → {clr}\n\n" + layouts[clr], count=1)
            session.close_document(contract.as_uri())
            session.close_document(mapping.as_uri())
            session.close_document(path.as_uri())
        session.finish()
    finally:
        session.close()


if __name__ == "__main__":
    if len(sys.argv) < 2:
        raise SystemExit("Usage: verify-language-server-signatures.py <executable> [arguments...]")
    for support in (False, True):
        check_shop(sys.argv[1:], support)
    print("PASS: CLR signature help, method call counts, F# and VB.NET inputs and returns, parameter layout previews, record field signatures, nested field previews, signature field counts, signature constructor counts, nested arguments, overlays and label offsets")
