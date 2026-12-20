#!/usr/bin/env python3
"""Exercise offline CLR discovery, both generation paths and implementation locations."""

import importlib.util
from pathlib import Path
import subprocess
import sys
import tempfile
from xml.sax.saxutils import escape

sys.dont_write_bytecode = True
spec = importlib.util.spec_from_file_location("smoke", Path(__file__).with_name("verify-language-server.py"))
assert spec is not None and spec.loader is not None
smoke = importlib.util.module_from_spec(spec)
spec.loader.exec_module(smoke)
repo = Path(__file__).resolve().parents[2]


def build(project):
    subprocess.run(["dotnet", "build", str(project), "-nr:false", "-v:q"], cwd=repo, check=True, timeout=90)


def check(command, workspace):
    build(repo / "src/DotProlog.Sdk")
    business = workspace / "Pricing"
    business.mkdir()
    (business / "Pricing.csproj").write_text(
        '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework>'
        "<DebugType>embedded</DebugType></PropertyGroup></Project>",
        encoding="utf-8",
    )
    provider = business / "Pricing.cs"
    provider.write_text(
        """namespace Example;
public static class Pricing {
    public static double Discount(double price, long percent) => -1;
    public static double Discount(double price, int percent) => price*(100-percent)/100;
}
""",
        encoding="utf-8",
    )
    app = workspace / "App"
    app.mkdir()
    project = app / "App.dplproj"
    src = escape(str(repo / "src"))
    project.write_text(
        f"""<Project Sdk="Microsoft.NET.Sdk">
  <Import Project="{src}/DotProlog.Sdk/Sdk/Sdk.props" />
  <PropertyGroup>
    <DotPrologTasksAssembly>{src}/DotProlog.Build.Tasks/bin/Debug/net10.0/DotProlog.Build.Tasks.dll</DotPrologTasksAssembly>
    <TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="{src}/DotProlog.Compiler/DotProlog.Compiler.csproj" />
    <ProjectReference Include="../Pricing/Pricing.csproj" />
    <PrologClrImport Include="Example.Pricing.Discount(System.Double,System.Int32)" Assembly="Pricing"
                     ReturnType="System.Double" Predicate="discount" />
  </ItemGroup>
  <Import Project="{src}/DotProlog.Sdk/Sdk/Sdk.targets" />
</Project>""",
        encoding="utf-8",
    )
    source = app / "main.pl"
    source.write_text("run :- discount(100.0,15,85.0).", encoding="utf-8")
    shop = repo / "samples/MultilingualShop/Shop.Rules"
    for target, cases in [
        (project, [(source, "discount", provider, 3)]),
        (
            shop / "Shop.Rules.dplproj",
            [
                (shop / "inventory.pl", "available_units", shop.parent / "Shop.Inventory/Stock.fs", 7),
                (shop / "checkout.pl", "calculate_price", shop.parent / "Shop.Discounts/Pricing.vb", 3),
            ],
        ),
    ]:
        build(target)
        session = smoke.Session(command + ["--project", str(target)])

        def request(method, path, **params):
            session.send({"id": method, "method": method, "params": {"textDocument": {"uri": path.as_uri()}, **params}})
            reply = session.reply(method)
            assert "result" in reply, reply
            return reply["result"]

        try:
            session.initialize()
            for path, predicate, expected, row in cases:
                text = path.read_text(encoding="utf-8")
                session.open(path.as_uri(), text)
                before = text[: text.index(predicate + "(")]
                position = {"line": before.count("\n"), "character": len(before.split("\n")[-1]) + 1}
                (location,) = request("textDocument/implementation", path, position=position)
                assert location["uri"] == expected.as_uri(), location
                assert location["range"]["start"]["line"] == row, location
                (definition,) = request("textDocument/definition", path, position=position)
                if path != source:
                    contract = path.with_suffix(".dpli")
                    assert definition["uri"] == contract.as_uri()
                    method_line = contract.read_text(encoding="utf-8").splitlines()[1]
                    column = method_line.index(", '") + 4
                    assert request(
                        "textDocument/implementation", contract, position={"line": 1, "character": column}
                    ) == [location]
                    predicate_column = method_line.index(predicate + "/")
                    assert request(
                        "textDocument/implementation", contract, position={"line": 1, "character": predicate_column}
                    ) == [location]
                    continue
                assert definition["uri"] == project.as_uri()
                methods = request("dotprolog/clrMethods", source, query="Pricing.Discount")
                assert [m["types"][1] for m in methods] == [["int32"], ["integer"]], methods
                for build_import in (True, False):
                    preview = request(
                        "dotprolog/prepareClrImport",
                        source,
                        query=methods[0]["identity"],
                        assembly="Pricing",
                        returnType="System.Double",
                        predicate="price",
                        types=["float", "int32", "float"],
                        build=build_import,
                    )
                    assert ('Predicate="price"' if build_import else "price/3") in preview["text"], preview
                    assert preview["create"] != build_import
                assert not source.with_suffix(".dpli").exists()
                provider.write_text("// changed since build\n" + provider.read_text(encoding="utf-8"), encoding="utf-8")
                assert not request("textDocument/implementation", source, position=position)
                assert request("textDocument/definition", source, position=position) == [definition]
            session.finish()
        finally:
            session.close()


if __name__ == "__main__":
    if len(sys.argv) < 2:
        raise SystemExit("Usage: verify-language-server-clr.py <executable> [arguments...]")
    with tempfile.TemporaryDirectory(prefix="DotProlog CLR # ") as directory:
        check(sys.argv[1:], Path(directory).resolve())
    print("PASS: CLR discovery, import previews, overloads, C#, F#, VB.NET and stale source")
