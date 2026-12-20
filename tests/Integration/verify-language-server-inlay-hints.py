#!/usr/bin/env python3
"""Verify record field labels and cross-document refresh over managed/native stdio."""
import importlib.util
from pathlib import Path
import sys

sys.dont_write_bytecode = True
spec = importlib.util.spec_from_file_location("smoke", Path(__file__).with_name("verify-language-server.py"))
assert spec is not None and spec.loader is not None
smoke = importlib.util.module_from_spec(spec)
spec.loader.exec_module(smoke)


def check_shop(command, refresh, interactive):
    root = Path(__file__).resolve().parents[2] / "samples/MultilingualShop/Shop.Rules"
    session = smoke.Session(command + ["--project", str(root / "Shop.Rules.dplproj")])
    try:
        capabilities = {"workspace": {"inlayHint": {"refreshSupport": True}}} if refresh else {}
        if interactive:
            capabilities["textDocument"] = {"inlayHint": {}}
        session.send({"id": 1, "method": "initialize", "params": {"capabilities": capabilities}})
        assert session.reply(1)["result"]["capabilities"]["inlayHintProvider"] is True
        session.send({"method": "initialized", "params": {}})
        path = root / ("inventory.pl" if refresh else "checkout.pl")
        source = path.read_text(encoding="utf-8").rstrip()
        row = len(source.splitlines())
        goal = ("available_units(product(sku, 8, 3, 249), _)" if refresh else
                "calculate_price(product(sku, 8, 3, 249), 2, 0, quote(sku, 2, 0, 498))")
        line = "probe :- write('😀'), " + goal + "."
        session.open(path.as_uri(), source + "\r\n" + line)

        def hints(start=0, end=1000):
            session.send({"id": "fields", "method": "textDocument/inlayHint", "params": {
                "textDocument": {"uri": path.as_uri()}, "range": {
                    "start": {"line": row, "character": start}, "end": {"line": row, "character": end}}}})
            return session.reply("fields")

        def acknowledge():
            if refresh:
                request = session.wait(lambda msg: msg.get("method") == "workspace/inlayHint/refresh", timeout=10)
                session.send({"id": request["id"], "result": None})

        def part(hint):
            if not interactive:
                return {"value": hint["label"], "tooltip": hint["tooltip"]}
            label, = hint["label"]
            assert "command" not in label
            return label

        mapping = root / "models.dplmap"
        original = mapping.read_text(encoding="utf-8")
        result = hints()["result"]
        labels = ["Sku:", "OnHand:", "Reserved:", "UnitCents:"]
        if not refresh:
            labels.extend(["Sku:", "Quantity:", "DiscountPercent:", "TotalCents:"])
        assert [part(hint)["value"] for hint in result] == labels, result
        assert part(result[1])["tooltip"] == "Shop.Models.Product.OnHand · int32 → int\n1 reference"
        if not refresh:
            assert part(result[-1])["tooltip"] == "Shop.Models.Quote.TotalCents · integer → long\n1 reference"
        if interactive:
            for index, hint in enumerate(result):
                token = "'" + labels[index][:-1] + "'"
                lines = original.splitlines()
                target = next(i for i, text in enumerate(lines) if token in text and (i < 4) == (index < 4))
                start = lines[target].index(token)
                assert part(hint)["location"] == {"uri": mapping.as_uri(), "range": {
                    "start": {"line": target, "character": start},
                    "end": {"line": target, "character": start + len(token)}}}, hint
        assert all(hint["kind"] == 2 and hint["paddingRight"] and "textEdits" not in hint for hint in result)
        column = len(line[:line.index("8,")].encode("utf-16-le")) // 2
        assert result[1]["position"] == {"line": row, "character": column}
        assert hints(column, column + 3)["result"] == [result[1]]
        assert hints(column, column)["result"] == []
        assert hints(4, 3)["error"]["code"] == -32602
        assert hints(-1, 0)["error"]["code"] == -32602

        # A second source can change only the count, leaving label text, positions and targets intact.
        other = root / ("checkout.pl" if refresh else "inventory.pl")
        probe = ("calculate_price(product(book, 12, 3, 249), 2, 0, _)" if refresh else
                 "available_units(product(book, 12, 3, 249), _)")
        added = other.read_text(encoding="utf-8") + "\nprobe :- " + probe + "."
        session.open(other.as_uri(), added)
        acknowledge()
        updated = hints()["result"]
        assert len(updated) == len(result)
        for index, hint in enumerate(updated):
            before = part(result[index])
            expected = before["tooltip"].replace("1 reference", "2 references") if index < 4 else before["tooltip"]
            assert part(hint) == {**before, "tooltip": expected}, hint
            assert hint["position"] == result[index]["position"]
        session.send({"method": "textDocument/didChange", "params": {
            "textDocument": {"uri": other.as_uri(), "version": 2},
            "contentChanges": [{"text": added.replace("product(book,", "product(notebook,")}]}})
        assert hints()["result"] == updated
        session.close_document(other.as_uri())
        acknowledge()
        assert hints()["result"] == result

        session.open(mapping.as_uri(), original.replace("'OnHand'", "'Available'"))
        acknowledge()
        assert part(hints()["result"][1])["value"] == "Available:"
        if refresh:
            def edit(version, text):
                session.send({"method": "textDocument/didChange", "params": {
                    "textDocument": {"uri": mapping.as_uri(), "version": version},
                    "contentChanges": [{"text": text}]}})
                acknowledge()
                return part(hints()["result"][1])

            changed = original.replace("'OnHand', int32", "'Available', integer")
            typed = edit(2, changed)
            assert typed["tooltip"] == "Shop.Models.Product.Available · integer → long\n1 reference"
            moved = edit(3, "% unsaved\r\n" + changed)
            assert moved["tooltip"] == typed["tooltip"]
            if interactive:
                assert moved["location"]["range"]["start"]["line"] == typed["location"]["range"]["start"]["line"] + 1
        session.close_document(mapping.as_uri())
        acknowledge()
        assert hints()["result"] == result

        # Only the nested layout changes. The outer property, argument and count stay fixed.
        nested = original.replace("field('Sku', atom)", "field('Sku', array(record(quote)))", 1)
        session.open(mapping.as_uri(), nested)
        acknowledge()
        preview = ("Shop.Models.Product.Sku · array(record(quote)) → Shop.Models.Quote[]\n\n"
                   "Shared record quote → Shop.Models.Quote\nquote/4 · models.dplmap:5\n"
                   "  Sku  atom → string\n  Quantity  integer → long\n"
                   "  DiscountPercent  int32 → int\n  TotalCents  integer → long\n1 reference")
        first = part(result[0])
        assert part(hints()["result"][0]) == {**first, "tooltip": preview}
        session.send({"method": "textDocument/didChange", "params": {
            "textDocument": {"uri": mapping.as_uri(), "version": 2},
            "contentChanges": [{"text": nested.replace("'TotalCents', integer", "'TotalCents', int32")}]}})
        acknowledge()
        changed = preview.replace("TotalCents  integer → long", "TotalCents  int32 → int")
        assert part(hints()["result"][0]) == {**first, "tooltip": changed}
        session.close_document(mapping.as_uri())
        acknowledge()
        assert hints()["result"] == result
        requests = [item["id"] for item in session.history if item.get("method") == "workspace/inlayHint/refresh"]
        assert len(requests) == len(set(requests)) == (9 if refresh else 0), requests
        session.finish()
    finally:
        session.close()


if __name__ == "__main__":
    if len(sys.argv) < 2:
        raise SystemExit("Usage: verify-language-server-inlay-hints.py <executable> [arguments...]")
    for refresh, interactive in ((False, False), (False, True), (True, False), (True, True)):
        check_shop(sys.argv[1:], refresh, interactive)
    print("PASS: record field inlay hints, field links and tooltips, live hint counts, nested tooltip refresh, F# inputs, VB.NET results, UTF-16 ranges and negotiated refresh")
