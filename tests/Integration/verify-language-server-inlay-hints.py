#!/usr/bin/env python3
"""Verify record field labels and cross-document refresh over managed/native stdio."""
import importlib.util
from pathlib import Path
import sys

sys.dont_write_bytecode = True
spec = importlib.util.spec_from_file_location("smoke", Path(__file__).with_name("verify-language-server.py"))
smoke = importlib.util.module_from_spec(spec)
spec.loader.exec_module(smoke)


def check_shop(command, refresh):
    root = Path(__file__).resolve().parents[2] / "samples/MultilingualShop/Shop.Rules"
    session = smoke.Session(command + ["--project", str(root / "Shop.Rules.dplproj")])
    try:
        capabilities = {"workspace": {"inlayHint": {"refreshSupport": True}}} if refresh else {}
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

        result = hints()["result"]
        labels = ["Sku:", "OnHand:", "Reserved:", "UnitCents:"]
        if not refresh:
            labels.extend(["Sku:", "Quantity:", "DiscountPercent:", "TotalCents:"])
        assert [hint["label"] for hint in result] == labels, result
        assert all(hint["kind"] == 2 and hint["paddingRight"] and "textEdits" not in hint for hint in result)
        column = len(line[:line.index("8,")].encode("utf-16-le")) // 2
        assert result[1]["position"] == {"line": row, "character": column}
        assert hints(column, column + 3)["result"] == [result[1]]
        assert hints(column, column)["result"] == []
        assert hints(4, 3)["error"]["code"] == -32602
        assert hints(-1, 0)["error"]["code"] == -32602
        mapping = root / "models.dplmap"
        session.open(mapping.as_uri(), mapping.read_text(encoding="utf-8").replace("'OnHand'", "'Available'"))
        acknowledge()
        assert hints()["result"][1]["label"] == "Available:"
        session.close_document(mapping.as_uri())
        acknowledge()
        assert hints()["result"] == result
        requests = [item["id"] for item in session.history if item.get("method") == "workspace/inlayHint/refresh"]
        assert len(requests) == len(set(requests)) == (2 if refresh else 0), requests
        session.finish()
    finally:
        session.close()


if __name__ == "__main__":
    if len(sys.argv) < 2:
        raise SystemExit("Usage: verify-language-server-inlay-hints.py <executable> [arguments...]")
    for support in (False, True):
        check_shop(sys.argv[1:], support)
    print("PASS: record field inlay hints, F# inputs, VB.NET results, UTF-16 ranges, mapping changes and negotiated refresh")
