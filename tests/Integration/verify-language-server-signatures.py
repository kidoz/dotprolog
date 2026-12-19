#!/usr/bin/env python3
"""Verify CLR import signature help against MultilingualShop over managed/native stdio."""
import importlib.util
from pathlib import Path
import sys

sys.dont_write_bytecode = True
spec = importlib.util.spec_from_file_location("smoke", Path(__file__).with_name("verify-language-server.py"))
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

        for file, name, method, parameters in [
            ("inventory", "available_units", "Shop.Inventory.Stock.AvailableUnits",
             [("in(record(product))", "Shop.Models.Product"), ("out(integer)", "long")]),
            ("checkout", "calculate_price", "Shop.Discounts.Pricing.Calculate",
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
                assert method in signature["documentation"], signature
                assert signature["label"] == name + "(" + ", ".join(p[0] for p in parameters) + ")"
                parameter = signature["parameters"][index]
                label = parameter["label"]
                if offsets:
                    start, end = label
                    label = signature["label"].encode("utf-16-le")[2 * start:2 * end].decode("utf-16-le")
                assert label == token and parameter["documentation"].endswith("→ " + clr_type), parameter
            assert request(path, row, line.index(")") + 1)["result"] is None
            assert request(path, row, -1)["error"]["code"] == -32602

            tail = "probe :- " + name + "(product('😀,x', 9, 2, 10), "
            session.open(path.as_uri(), source + "\n" + tail)
            position = (len(source.splitlines()), len(tail.encode("utf-16-le")) // 2)
            edited = request(path, *position)["result"]
            assert edited["activeParameter"] == 1, edited
            contract = path.with_suffix(".dpli")
            session.open(contract.as_uri(), contract.read_text(encoding="utf-8").replace(name + "/", "replacement/"))
            assert request(path, *position)["result"] is None
            session.close_document(contract.as_uri())
            assert request(path, *position)["result"] == edited
            session.close_document(path.as_uri())
        session.finish()
    finally:
        session.close()


if __name__ == "__main__":
    if len(sys.argv) < 2:
        raise SystemExit("Usage: verify-language-server-signatures.py <executable> [arguments...]")
    for support in (False, True):
        check_shop(sys.argv[1:], support)
    print("PASS: CLR signature help, F# and VB.NET inputs and returns, nested arguments, overlays and label offsets")
