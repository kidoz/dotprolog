#!/usr/bin/env python3
"""Verify predicate/variable completion through managed or native LSP stdio."""
import importlib.util
from pathlib import Path
import sys

sys.dont_write_bytecode = True
spec = importlib.util.spec_from_file_location("smoke", Path(__file__).with_name("verify-language-server.py"))
assert spec is not None and spec.loader is not None
smoke = importlib.util.module_from_spec(spec)
spec.loader.exec_module(smoke)
URI = "untitled:completion"


def completion(session, identifier, character, line=0, uri=URI, trigger=None):
    context = {"triggerKind": 2, "triggerCharacter": trigger} if trigger else {"triggerKind": 1}
    session.send({"id": identifier, "method": "textDocument/completion", "params": {
        "textDocument": {"uri": uri}, "position": {"line": line, "character": character}, "context": context}})
    return session.reply(identifier)["result"]


def change(session, version, text):
    session.send({"method": "textDocument/didChange", "params": {"textDocument": {
        "uri": URI, "version": version}, "contentChanges": [{"text": text}]}})


def check_record_names(session, root):
    contract = root / "inventory.dpli"
    mapping = root / "models.dplmap"
    source = root / "checkout.pl"
    api = contract.read_text(encoding="utf-8")
    models = mapping.read_text(encoding="utf-8") + (
        "\n:- clr_record(parcel, 'Shop.Models.Parcel', parcel, [field('Item', record(product))]).")
    layout = ("Shared record product → Shop.Models.Product\nproduct/4 · models.dplmap:1"
              "\n  Sku  atom → string\n  OnHand  int32 → int\n  Reserved  int32 → int\n  UnitCents  int32 → int")

    def product(path, text):
        row, line = next((i, line) for i, line in enumerate(text.splitlines()) if "record(product)" in line)
        column = line.index("record(product)") + len("record(")
        item, = completion(session, "mapping", column + 3, row, path.as_uri())
        assert item["label"] == "product" and item["filterText"] == "product", item
        assert item["documentation"] == layout, item
        assert item["textEdit"] == {"newText": "product", "range": {
            "start": {"line": row, "character": column},
            "end": {"line": row, "character": column + len("product")}}}, item
        return item["detail"]

    shared = "Shared record Shop.Models.Product · "
    initial = shared + "4 references · 0 constructor uses"
    assert product(contract, api) == initial
    session.open(mapping.as_uri(), models)
    assert product(mapping, models) == product(contract, api) == shared + "5 references · 0 constructor uses"

    session.open(contract.as_uri(), api +
                 "\n:- clr_import('Shop.Inventory.Stock', 'Unpack', unpack/2, [in(record(parcel)), out(integer)]).")
    original = source.read_text(encoding="utf-8").rstrip()
    prefix = "probe :- unpack("
    session.open(source.as_uri(), original + "\n" + prefix)

    def parcel_preview():
        row, line = next((i, line) for i, line in enumerate(api.splitlines()) if "record(product)" in line)
        column = line.index("record(product)") + len("record(")
        choices = completion(session, "nested", column, row, contract.as_uri())
        parcel = next(entry for entry in choices if entry["label"] == "parcel")
        assert parcel["textEdit"]["newText"] == "parcel", parcel
        terms = completion(session, "constructor", len(prefix), len(original.splitlines()), source.as_uri(), "(")
        constructor = next(entry for entry in terms if entry["label"] == "parcel/1")
        assert constructor["documentation"] == parcel["documentation"], constructor
        methods = completion(session, "unpack", prefix.index("unpack") + 3, len(original.splitlines()), source.as_uri())
        unpack = next(entry for entry in methods if entry["label"] == "unpack/2")
        assert unpack["documentation"].endswith("\n\n" + parcel["documentation"]), unpack
        assert unpack["textEdit"]["newText"] == "unpack", unpack
        return parcel["documentation"]

    nested = parcel_preview()
    assert "Item  record(product) → Shop.Models.Product\n    product/4 · models.dplmap:1" in nested, nested
    assert "      OnHand  int32 → int" in nested, nested
    edited = models.replace("field('OnHand', int32)", "field('Available', integer)")
    session.send({"method": "textDocument/didChange", "params": {
        "textDocument": {"uri": mapping.as_uri(), "version": 2}, "contentChanges": [{"text": edited}]}})
    assert parcel_preview() == nested.replace("OnHand  int32 → int", "Available  integer → long")
    session.send({"method": "textDocument/didChange", "params": {
        "textDocument": {"uri": mapping.as_uri(), "version": 3}, "contentChanges": [{"text": models}]}})
    assert parcel_preview() == nested
    session.close_document(source.as_uri())
    session.close_document(contract.as_uri())
    session.open(source.as_uri(), source.read_text(encoding="utf-8").replace(
        "calculate_price(Item,", "calculate_price(product(book, 9, 2, 10),"))
    assert product(mapping, models) == product(contract, api) == shared + "5 references · 1 constructor use"
    session.close_document(mapping.as_uri())
    assert product(contract, api) == shared + "4 references · 1 constructor use"
    session.close_document(source.as_uri())
    assert product(contract, api) == initial
    return layout


def check_shop(command, snippets):
    root = Path(__file__).resolve().parents[2] / "samples/MultilingualShop/Shop.Rules"
    session = smoke.Session(command + ["--project", str(root / "Shop.Rules.dplproj")])
    try:
        capabilities = {"textDocument": {"completion": {"completionItem": {"snippetSupport": True}}}} if snippets else {}
        session.send({"id": 1, "method": "initialize", "params": {"capabilities": capabilities}})
        provider = session.reply(1)["result"]["capabilities"]["completionProvider"]
        assert provider["triggerCharacters"] == [":", "(", ",", "["], provider
        session.send({"method": "initialized", "params": {}})
        product_layout = check_record_names(session, root)
        for file, name, arity, signature, snippet in [
            ("inventory", "available_units", 2, "static long Shop.Inventory.Stock.AvailableUnits(Shop.Models.Product)",
             "available_units(${1:Arg1}, ${2:Result})$0"),
            ("checkout", "calculate_price", 4,
             "static Shop.Models.Quote Shop.Discounts.Pricing.Calculate(Shop.Models.Product, long, int)",
             "calculate_price(${1:Arg1}, ${2:Arg2}, ${3:Arg3}, ${4:Result})$0"),
        ]:
            path = root / (file + ".pl")
            uri = path.as_uri()
            label = f"{name}/{arity}"
            prefix = "probe :- write('😀'), "
            start = len(prefix.encode("utf-16-le")) // 2
            source = path.read_text(encoding="utf-8").rstrip()
            session.open(uri, source + "\n" + prefix + name[:5] + "Tail")
            row = len(source.splitlines())

            def choices():
                return [item for item in completion(session, name, start + 5, row, uri) if item["label"] == label]

            item, = choices()
            detail = "CLR import · " + signature + " · "
            assert item["detail"] == detail + "1 Prolog call", item
            assert "in(record(product)) → Shop.Models.Product" in item["documentation"], item
            layouts = product_layout
            if file == "checkout":
                layouts += ("\n\nShared record quote → Shop.Models.Quote\nquote/4 · models.dplmap:5"
                            "\n  Sku  atom → string\n  Quantity  integer → long"
                            "\n  DiscountPercent  int32 → int\n  TotalCents  integer → long")
            assert item["documentation"].endswith("\n\n" + layouts), item
            declaration = path.with_suffix(".dpli")
            contract_line = declaration.read_text(encoding="utf-8").splitlines()[1]
            session.send({"id": "compare-hover", "method": "textDocument/hover", "params": {
                "textDocument": {"uri": declaration.as_uri()},
                "position": {"line": 1, "character": contract_line.index(name + "/")}}})
            hover = session.reply("compare-hover")["result"]["contents"]
            assert hover["value"] == item["documentation"] + "\n1 Prolog call", hover
            assert item["insertTextFormat"] == (2 if snippets else 1)
            assert item["textEdit"] == {"newText": snippet if snippets else name, "range": {
                "start": {"line": row, "character": start}, "end": {"line": row, "character": start + 9}}}, item
            other = root / ("checkout.pl" if arity == 2 else "inventory.pl")
            args = "Item, _" if arity == 2 else "Item, 2, 0, _"
            call = f"{name}({args})"
            session.open(other.as_uri(), other.read_text(encoding="utf-8") +
                         f"\ncheck(Item) :- {call}, write({call}).")
            assert choices() == [{**item, "detail": detail + "2 Prolog calls"}]
            session.close_document(other.as_uri())
            assert choices() == [item]
            contract = path.with_suffix(".dpli")
            session.open(contract.as_uri(), contract.read_text(encoding="utf-8").replace(name + "/", "replacement/"))
            assert choices() == []
            session.close_document(contract.as_uri())
            assert choices() == [item]
            head = "available(Item, Units)" if arity == 2 else "quote(Item, Quantity, Quote)"
            clause = head + " :- " + name + "("

            def arguments(version, suffix, trigger):
                text = clause + suffix
                session.send({"method": "textDocument/didChange", "params": {"textDocument": {
                    "uri": uri, "version": version}, "contentChanges": [{"text": source + "\n" + text}]}})
                return {entry["label"]: entry for entry in completion(session, "args", len(text), row, uri, trigger)}

            items = arguments(2, "", "(")
            assert set(items) == {"Item", "product/4"}, items
            assert items["Item"]["sortText"] < items["product/4"]["sortText"]
            product = items["product/4"]
            assert product["textEdit"]["newText"] == (
                "product(${1:Sku}, ${2:OnHand}, ${3:Reserved}, ${4:UnitCents})$0" if snippets
                else "product(Sku, OnHand, Reserved, UnitCents)"), product
            assert product["insertTextFormat"] == (2 if snippets else 1)
            detail = "Record constructor · in(record(product)) → Shop.Models.Product · "
            assert product["detail"] == detail + "0 constructor uses", product
            assert product["documentation"] == product_layout, product
            assert "constructor use" not in items["Item"]["detail"]

            # Keep the completion position fixed while editing the other provider's module.
            call = ("calculate_price(product(book, 9, 2, 10), 2, 0, _)" if arity == 2
                    else "available_units(product(book, 9, 2, 10), _)")
            session.open(other.as_uri(), other.read_text(encoding="utf-8") + "\ncheck :- " + call + ".")

            def suggested_product():
                suggestions = completion(session, "updated", len(clause), row, uri)
                return next(entry for entry in suggestions if entry["label"] == "product/4")

            assert suggested_product() == {**product, "detail": detail + "1 constructor use"}
            session.close_document(other.as_uri())
            assert suggested_product() == product
            fields = arguments(3, "product(book,", ",")
            assert "in(int32)" in fields["0"]["detail"], fields
            if arity == 4:
                qty = arguments(4, "Item,", ",")
                assert "Quantity" in qty and "Item" not in qty and "Quote" not in qty, qty
            output = arguments(5, "Item," if arity == 2 else "Item,Quantity,Percent,", ",")
            assert ("Units" if arity == 2 else "Quote") in output and "_" in output and "Result" in output, output
            assert "product/4" not in output and "0" not in output, output
            session.close_document(uri)
        session.finish()
    finally:
        session.close()


def main(command):
    for snippets in (False, True):
        check_shop(command, snippets)
    session = smoke.Session(command)
    try:
        session.send({"id": 1, "method": "initialize", "params": {"capabilities": {}}})
        provider = session.reply(1)["result"]["capabilities"]["completionProvider"]
        assert provider == {"resolveProvider": False, "triggerCharacters": [":"]}
        session.send({"method": "initialized", "params": {}})
        line = "run :- write('😀'), memOther"
        session.open(URI, "% comment\r\n" + line)
        column = len(line[:line.index("memOther")].encode("utf-16-le")) // 2
        # Request before diagnostics to verify that completion waits for the accepted snapshot.
        items = completion(session, "builtin", column + 3, line=1)
        member = next(item for item in items if item["label"] == "member/2")
        assert member["kind"] == 3 and "list member" in member["documentation"]
        assert member["textEdit"] == {"newText": "member", "range": {
            "start": {"line": 1, "character": column}, "end": {"line": 1, "character": column + 8}}}
        text = "previous(Other). run(Value) :- pair(Va"
        change(session, 2, text)
        items = completion(session, "variable", len(text))
        assert [item["label"] for item in items] == ["Value"]
        assert items[0]["kind"] == 6
        text = ":- module(a, []). local. :- module(b, []). other. run :- lo"
        change(session, 3, text)
        assert not any(item["label"] == "local/0" for item in completion(session, "hidden", len(text)))
        text += "cal, a:lo"
        change(session, 4, text)
        assert any(item["label"] == "local/0" for item in completion(session, "qualified", len(text)))
        text = "member(_, _). run :- mem"
        change(session, 5, text)
        member = next(item for item in completion(session, "shadow", len(text)) if item["label"] == "member/2")
        assert member["detail"] == "Predicate in user" and "documentation" not in member
        text = "run :- /* mem"
        change(session, 6, text)
        assert completion(session, "comment", len(text)) == []
        session.close_document(URI)
        assert completion(session, "closed", 0) == []
        session.finish()
    finally:
        session.close()
    session = smoke.Session(command + ["--mode", "strict-iso"])
    try:
        session.initialize()
        session.open(URI, "run :- mem")
        assert completion(session, "strict", 10) == []
        session.finish()
    finally:
        session.close()
    print("PASS: completion capabilities, CLR import snippets and types, import completion counts, import layout previews, typed arguments, constructor completion counts, record name counts, record layout previews, constructor layout previews, UTF-16 edits, incomplete buffers, variables, module visibility, shadowing and StrictIso")


if __name__ == "__main__":
    if len(sys.argv) < 2:
        raise SystemExit("Usage: verify-language-server-completion.py <executable> [arguments...]")
    main(sys.argv[1:])
