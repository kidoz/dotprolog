using System.IO.Compression;
using System.Runtime.InteropServices;

namespace Integration.Tests;

public sealed class ForeignPredicateTests
{
    [Fact]
    public async Task PackedSdkRunsForeignPredicatesFromApplicationFacadeAndConsultedCode()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("DOTPROLOG_RUN_AOT_TESTS") == "1",
            "Set DOTPROLOG_RUN_AOT_TESTS=1 to run the packed SDK foreign predicate test."
        );

        var root = CreateTempDirectory();
        try
        {
            var feed = Directory.CreateDirectory(Path.Combine(root, "feed")).FullName;
            var work = Directory.CreateDirectory(Path.Combine(root, "foreign consumer with spaces")).FullName;
            var environment = IsolatedEnvironment(root);
            var version = "0.0.0-foreign." + Guid.NewGuid().ToString("N");

            foreach (var project in new[] { "DotProlog.Runtime", "DotProlog.Syntax", "DotProlog.Compiler", "DotProlog.Sdk" })
            {
                var packed = await Run(
                    work,
                    environment,
                    "pack",
                    Path.Combine(RepositoryLayout.Root, "src", project),
                    "-c",
                    "Release",
                    "-o",
                    feed,
                    "-p:Version=" + version,
                    "-nodereuse:false"
                );
                Assert.True(packed.ExitCode == 0, $"Packing {project} failed:\n{packed.Log}");
            }

            var sdkPackage = Path.Combine(feed, $"DotProlog.Sdk.{version}.nupkg");
            await using (var package = await ZipFile.OpenReadAsync(sdkPackage, TestContext.Current.CancellationToken))
            {
                Assert.NotNull(package.GetEntry("analyzers/dotnet/cs/DotProlog.Foreign.SourceGenerator.dll"));
            }

            await Write(
                Path.Combine(work, "NuGet.Config"),
                $"""
                <?xml version="1.0" encoding="utf-8"?>
                <configuration>
                    <packageSources>
                        <clear />
                        <add key="dotprolog-local" value="{feed}" />
                    </packageSources>
                </configuration>
                """
            );
            await Write(
                Path.Combine(work, "global.json"),
                $$"""
                {
                    "msbuild-sdks": { "DotProlog.Sdk": "{{version}}" }
                }
                """
            );

            // Make the SDK's FSharp.Core package available to transitive consumers on the isolated feed.
            await Write(
                Path.Combine(work, "Directory.Build.props"),
                """
                <Project>
                    <PropertyGroup>
                        <RestoreAdditionalProjectSources>$(RestoreAdditionalProjectSources);$(MSBuildToolsPath)/FSharp/library-packs</RestoreAdditionalProjectSources>
                    </PropertyGroup>
                </Project>
                """
            );
            await WriteLanguageProviders(work);

            var provider = Directory.CreateDirectory(Path.Combine(work, "Business")).FullName;
            await Write(
                Path.Combine(provider, "Business.csproj"),
                """
                <Project Sdk="Microsoft.NET.Sdk">
                    <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
                </Project>
                """
            );
            var pricing = Path.Combine(provider, "Pricing.cs");
            const string pricingSource = """
                namespace Business;
                public sealed record Product(string Name, int Units);
                public sealed record Cart(Product[] Items);
                public sealed class Guarded
                {
                    private readonly int _units;
                    public Guarded(int units) => _units = units < 0 ? throw new System.ArgumentException() : units;
                    public int Units => _units == 0 ? throw new System.InvalidOperationException() : _units;
                }
                public static class Pricing
                {
                    public static double Discount(double price, int percent) => price * (100 - percent) / 100;
                    public static double Discount(double price, long percent) => -1;
                    public static long Identity(long value) => value;
                    public static bool Negate(bool value) => !value;
                    public static int Throw() => throw new System.InvalidOperationException("private details");
                    public static double Infinity() => double.PositiveInfinity;
                    public static string Kind(string[] values) => "array";
                    public static string Kind(System.Collections.Generic.IReadOnlyList<string> values) => "list";
                    public static System.Collections.Generic.IReadOnlyList<int[]> Rows(System.Collections.Generic.IReadOnlyList<int[]> rows) => rows;
                    public static Cart Echo(Cart cart) => cart;
                    public static Guarded Check(Guarded value) => value.Units == 1 ? null : value;
                    public static Guarded Broken() => new Guarded(0);
                    public static string[] Missing() => new string[] { null };
                }
                """;
            await Write(pricing, pricingSource);

            var rules = Directory.CreateDirectory(Path.Combine(work, "ForeignRules")).FullName;
            await Write(
                Path.Combine(rules, "ForeignRules.dplproj"),
                $"""
                <Project Sdk="Microsoft.NET.Sdk">
                    <Sdk Name="DotProlog.Sdk" Version="{version}" />
                    <PropertyGroup>
                        <OutputType>Exe</OutputType>
                        <TargetFramework>net10.0</TargetFramework>
                        <RootNamespace>ForeignRules</RootNamespace>
                    </PropertyGroup>
                    <ItemGroup>
                        <ProjectReference Include="../Business/Business.csproj" />
                        <ProjectReference Include="../FsProvider/FsProvider.fsproj" />
                        <ProjectReference Include="../VbProvider/VbProvider.vbproj" />
                        <PackageReference Include="DotProlog.Compiler" Version="{version}" />
                    </ItemGroup>
                </Project>
                """
            );
            await Write(
                Path.Combine(rules, "rules.pl"),
                """
                :- initialization(main).
                main :-
                    foreign_startup,
                    discount(100.0, 15, 85.0),
                    \+ discount(100.0, 15, 99.0),
                    findall(Y, discount(100.0, 15, Y), [85.0]),
                    negate(true, false),
                    identity_long(9223372036854775807, 9223372036854775807),
                    catch(discount(_, bad, _), error(instantiation_error, _), A = ok), A == ok,
                    catch(discount(100.0, 2147483648, _), error(representation_error(int32), _), B = ok), B == ok,
                    catch(provider_throw(_), error(system_error, _), C = ok), C == ok,
                    catch(infinity(_), error(evaluation_error(float_overflow), _), D = ok), D == ok,
                    array_kind([a,b], array), list_kind([a,b], list),
                    rows([[1,2],[],[3]], [[1,2],[],[3]]),
                    atom_string(tag, Label),
                    decorate(Label, [one,two], [First,Second]),
                    string(First), \+ atom(First),
                    atom_string(tagtwo, First), atom_string(tagone, Second),
                    decorate(Label, [], []),
                    catch(decorate(tag, [], _), error(type_error(string, _), _), E = ok), E == ok,
                    catch(array_kind([First], _), error(type_error(atom, _), _), F = ok), F == ok,
                    catch(missing_text(_), error(system_error, _), G = ok), G == ok,
                    check_records,
                    foreign_double(21, X), foreign_write(X).
                check_records :-
                    echo_cart(cart([product(a,1), product(b,2)]), cart([product(a,1), product(b,2)])),
                    \+ echo_cart(cart([]), cart([product(a,1)])),
                    stock(apple, 4, 6),
                    catch(restock(item(a,1), _), error(domain_error('product/2', _), _), A = ok), A == ok,
                    catch(restock(product(a), _), error(domain_error('product/2', _), _), B = ok), B == ok,
                    catch(reserve(product(a,_), _), error(instantiation_error, _), C = ok), C == ok,
                    catch(reserve(product(a,b), _), error(type_error(integer, b), _), D = ok), D == ok,
                    catch(guarded(units(-1), _), error(system_error, _), E = ok), E == ok,
                    catch(broken_getter(_), error(system_error, _), F = ok), F == ok,
                    catch(guarded(units(1), _), error(system_error, _), G = ok), G == ok,
                    guarded(units(2), units(2)).
                stock(Name, In, Out) :-
                    echo_cart(cart([product(Name, In)]), cart([Item])),
                    restock(Item, Updated),
                    reserve(Updated, product(Name, Out)).
                decorate(Label, Items, Result) :- prefix_labels(Label, Items, Text), reverse_labels(Text, Result).
                final_price(P, N, X) :- discount(P, N, X).
                double(X, Y) :- foreign_double(X, Y).
                """
            );
            await Write(
                Path.Combine(rules, "rules.dpli"),
                """
                :- clr_module('Rules').
                :- clr_import('Business.Pricing', 'Discount', discount/3, [in(float), in(int32), out(float)]).
                :- clr_import('Business.Pricing', 'Identity', identity_long/2, [in(integer), out(integer)]).
                :- clr_import('Business.Pricing', 'Negate', negate/2, [in(boolean), out(boolean)]).
                :- clr_import('Business.Pricing', 'Throw', provider_throw/1, [out(int32)]).
                :- clr_import('Business.Pricing', 'Infinity', infinity/1, [out(float)]).
                :- clr_import('Shop.FSharp.Labels', 'Prefix', prefix_labels/3, [in(string), in(array(atom)), out(array(string))]).
                :- clr_import('Shop.VisualBasic.Labels', 'Reverse', reverse_labels/2, [in(list(string)), out(list(string))]).
                :- clr_import('Business.Pricing', 'Kind', array_kind/2, [in(array(atom)), out(atom)]).
                :- clr_import('Business.Pricing', 'Kind', list_kind/2, [in(list(atom)), out(atom)]).
                :- clr_import('Business.Pricing', 'Rows', rows/2, [in(list(array(int32))), out(list(array(int32)))]).
                :- clr_import('Business.Pricing', 'Missing', missing_text/1, [out(array(string))]).
                :- clr_import('Business.Pricing', 'Echo', echo_cart/2,
                    [in(record('Business.Cart', cart, [field('Items', array(record('Business.Product', product,
                        [field('Name', atom), field('Units', int32)])))])),
                     out(record('Business.Cart', cart, [field('Items', array(record('Business.Product', product,
                        [field('Name', atom), field('Units', int32)])))]))]).
                :- clr_import('Shop.FSharp.Stock', 'Restock', restock/2,
                    [in(record('Shop.FSharp.Product', product, [field('Name', atom), field('Units', int32)])),
                     out(record('Shop.FSharp.Product', product, [field('Name', atom), field('Units', int32)]))]).
                :- clr_import('Shop.VisualBasic.Stock', 'Reserve', reserve/2,
                    [in(record('Shop.VisualBasic.Product', product, [field('Name', atom), field('Units', int32)])),
                     out(record('Shop.VisualBasic.Product', product, [field('Name', atom), field('Units', int32)]))]).
                :- clr_import('Business.Pricing', 'Check', guarded/2,
                    [in(record('Business.Guarded', units, [field('Units', int32)])),
                     out(record('Business.Guarded', units, [field('Units', int32)]))]).
                :- clr_import('Business.Pricing', 'Broken', broken_getter/1,
                    [out(record('Business.Guarded', units, [field('Units', int32)]))]).
                :- clr_export(stock/3, det, [in(name, atom), in(initial, integer), out(result, integer)]).
                :- clr_export(decorate/3, det, [in(label, string), in(items, list(atom)), out(result, list(string))]).
                :- clr_export(final_price/3, det, [in(price, float), in(percent, integer), out(result, float)]).
                :- clr_export(double/2, det, [in(value, integer), out(result, integer)]).
                """
            );
            await Write(Path.Combine(rules, "Foreign.cs"), ForeignSource);

            var application = await Run(work, environment, "run", "--project", Path.Combine(rules, "ForeignRules.dplproj"));
            Assert.True(application.ExitCode == 0, $"Running the generated application failed:\n{application.Log}");
            Assert.Equal(["startup", "42"], OutputLines(application.Log)[^2..]);

            // The provider alone changes. The unchanged declaration must be rebound by CoreCompile.
            await Write(pricing, pricingSource.Replace("int percent", "short percent", StringComparison.Ordinal));
            var changed = await Run(work, environment, "build", Path.Combine(rules, "ForeignRules.dplproj"), "--no-restore");
            Assert.NotEqual(0, changed.ExitCode);
            Assert.Contains("rules.dpli(2,4): error DPL4006", changed.Log, StringComparison.Ordinal);
            // A property rename leaves the constructor signature and CLR method unchanged.
            await Write(
                pricing,
                pricingSource.Replace("string Name, int Units", "string Title, int Units", StringComparison.Ordinal)
            );
            var renamed = await Run(work, environment, "build", Path.Combine(rules, "ForeignRules.dplproj"), "--no-restore");
            Assert.NotEqual(0, renamed.ExitCode);
            Assert.Contains("error DPL4008", renamed.Log, StringComparison.Ordinal);
            Assert.Contains("Business.Product.Name", renamed.Log, StringComparison.Ordinal);
            await Write(pricing, pricingSource);

            var strict = await Run(
                work,
                environment,
                "build",
                Path.Combine(rules, "ForeignRules.dplproj"),
                "--no-restore",
                "-p:DotPrologLanguageMode=strict-iso"
            );
            Assert.NotEqual(0, strict.ExitCode);
            Assert.Contains("rules.dpli(2,4): error DPL2018", strict.Log, StringComparison.Ordinal);

            var consumer = Directory.CreateDirectory(Path.Combine(work, "Consumer")).FullName;
            await Write(
                Path.Combine(consumer, "Consumer.csproj"),
                $"""
                <Project Sdk="Microsoft.NET.Sdk">
                    <PropertyGroup>
                        <OutputType>Exe</OutputType>
                        <TargetFramework>net10.0</TargetFramework>
                    </PropertyGroup>
                    <ItemGroup>
                        <ProjectReference Include="../ForeignRules/ForeignRules.dplproj" />
                        <PackageReference Include="DotProlog.Compiler" Version="{version}" />
                    </ItemGroup>
                </Project>
                """
            );
            await Write(
                Path.Combine(consumer, "Program.cs"),
                """
                using DotProlog.Compiler;
                using DotProlog.Runtime;
                using ForeignRules;

                using var engine = new PrologEngine();
                using var rules = RulesModule.Create(engine);
                System.Console.WriteLine(rules.Double(21));
                System.Console.WriteLine(rules.FinalPrice(100.0, 15));
                var labels = rules.Decorate("★", new[] { "apple", "梨" });
                if (labels.Count != 2 || labels[0] != "★梨" || labels[1] != "★apple")
                    throw new System.InvalidOperationException("Unexpected labels");
                if (rules.Stock("梨", 4) != 6)
                    throw new System.InvalidOperationException("Unexpected stock");
                engine.ConsultOrThrow("runtime_double(Y) :- restock(product(a,1), product(a,4)), discount(100.0, 15, 85.0), atom_string(a, S), prefix_labels(S, [b], L), reverse_labels(L, [T]), atom_string(ab, T), foreign_double(42, Y).", "runtime.pl");
                var host = new PrologHost(engine.Machine);
                PrologValue[] result = host.CallOnce(host.Bind("runtime_double", 1), PrologInput.Output)!;
                System.Console.WriteLine(PrologMarshal.ToInteger(result[0]));
                """
            );

            var facade = await Run(work, environment, "run", "--project", Path.Combine(consumer, "Consumer.csproj"));
            Assert.True(facade.ExitCode == 0, $"Running the typed facade consumer failed:\n{facade.Log}");
            Assert.Equal(["startup", "42", "42", "85", "84"], OutputLines(facade.Log)[^5..]);

            var native = Path.Combine(root, "native");
            var published = await Run(
                work,
                environment,
                "publish",
                Path.Combine(rules, "ForeignRules.dplproj"),
                "-c",
                "Release",
                "-r",
                RuntimeInformation.RuntimeIdentifier,
                "-p:PublishAot=true",
                "-p:RestoreAdditionalProjectSources=https://api.nuget.org/v3/index.json",
                "-o",
                native
            );
            Assert.True(published.ExitCode == 0, $"Publishing the foreign predicate application failed:\n{published.Log}");
            Assert.DoesNotContain("warning IL", published.Log, StringComparison.Ordinal);
            Assert.Empty(Directory.GetFiles(native, "*.dll"));
            var executable = Path.Combine(native, OperatingSystem.IsWindows() ? "ForeignRules.exe" : "ForeignRules");
            var nativeRun = await ChildProcess.RunAsync(executable, [], work, environment);
            Assert.True(nativeRun.ExitCode == 0, $"Running the native foreign predicates failed:\n{nativeRun.Log}");
            Assert.Equal(["startup", "42"], OutputLines(nativeRun.Log));

            // Removing the final import must also retire the generated assembly attributes.
            await Write(Path.Combine(rules, "rules.dpli"), ":- clr_module('Rules').\n");
            await Write(Path.Combine(rules, "rules.pl"), ":- initialization(foreign_startup).\n");
            var removed = await Run(work, environment, "build", Path.Combine(rules, "ForeignRules.dplproj"));
            Assert.True(removed.ExitCode == 0, removed.Log);
            Assert.False(File.Exists(Path.Combine(rules, "obj", "prolog", "DotPrologImports.g.cs")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static async Task WriteLanguageProviders(string work)
    {
        var fs = Directory.CreateDirectory(Path.Combine(work, "FsProvider")).FullName;
        await Write(
            Path.Combine(fs, "FsProvider.fsproj"),
            """
            <Project Sdk="Microsoft.NET.Sdk">
                <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
                <ItemGroup><Compile Include="Labels.fs" /></ItemGroup>
            </Project>
            """
        );
        await Write(
            Path.Combine(fs, "Labels.fs"),
            """
            namespace Shop.FSharp

            type Product =
                { Name: string; Units: int }
                // Keep the default F# structural formatter out of the NativeAOT application.
                override this.ToString() = this.Name

            module Stock =
                [<CompiledName("Restock")>]
                let restock (item: Product) = { item with Units = item.Units + 3 }

            module Labels =
                [<CompiledName("Prefix")>]
                let prefix (label: string) (items: string array) : string array =
                    items |> Array.map (fun item -> label + item)
            """
        );

        var vb = Directory.CreateDirectory(Path.Combine(work, "VbProvider")).FullName;
        await Write(
            Path.Combine(vb, "VbProvider.vbproj"),
            """
            <Project Sdk="Microsoft.NET.Sdk">
                <PropertyGroup>
                    <TargetFramework>net10.0</TargetFramework>
                    <RootNamespace>Shop.VisualBasic</RootNamespace>
                    <OptionStrict>On</OptionStrict>
                </PropertyGroup>
            </Project>
            """
        );
        await Write(
            Path.Combine(vb, "Labels.vb"),
            """
            Imports System.Collections.Generic

            Public Class Product
                Public ReadOnly Property Name As String
                Public ReadOnly Property Units As Integer

                Public Sub New(name As String, units As Integer)
                    Me.Name = name
                    Me.Units = units
                End Sub
            End Class

            Public Module Stock
                Public Function Reserve(item As Product) As Product
                    Return New Product(item.Name, item.Units - 1)
                End Function
            End Module

            Public Module Labels
                Public Function Reverse(items As IReadOnlyList(Of String)) As IReadOnlyList(Of String)
                    Dim result As New List(Of String)(items)
                    result.Reverse()
                    Return result
                End Function
            End Module
            """
        );
    }

    private const string ForeignSource = """
        using DotProlog.Runtime;

        namespace ForeignRules;

        internal static class Foreign
        {
            [PrologPredicate(Name = "foreign_startup", Arity = 0)]
            internal static bool Startup(ref PrologContext context)
            {
                context.Machine.Output.WriteLine("startup");
                return true;
            }

            [PrologPredicate(Name = "foreign_double", Arity = 2)]
            internal static bool Double(ref PrologContext context, Cell input, Cell output)
            {
                if (input.Tag != CellTag.Integer || !Cell.FitsInteger(input.Integer * 2))
                    return false;
                return context.Machine.Unify(output, Cell.Integer60(input.Integer * 2));
            }

            [PrologPredicate(Name = "foreign_write", Arity = 1)]
            internal static bool @event(ref PrologContext context, Cell value)
            {
                context.Machine.Output.WriteLine(context.Format(value));
                return true;
            }
        }
        """;

    private static string[] OutputLines(string output) =>
        output
            .ReplaceLineEndings("\n")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(line => !line.StartsWith("X.509 certificate chain validation", StringComparison.Ordinal))
            .ToArray();

    private static string CreateTempDirectory()
    {
        // NativeAOT linker inputs from NUGET_PACKAGES are not quoted by the toolchain.
        // Keep this cache root space-free; the consumer directory still exercises spaces.
        var path = Directory.CreateTempSubdirectory("dotprolog-foreign-").FullName;
        return OperatingSystem.IsMacOS() && path.StartsWith("/var/", StringComparison.Ordinal) ? "/private" + path : path;
    }

    private static Dictionary<string, string?> IsolatedEnvironment(string root) =>
        new()
        {
            ["DOTNET_CLI_HOME"] = Path.Combine(root, "cli-home"),
            ["NUGET_PACKAGES"] = Path.Combine(root, "packages"),
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "true",
            ["DOTNET_NOLOGO"] = "true",
            ["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "true",
            ["MSBUILDDISABLENODEREUSE"] = "1",
        };

    private static Task Write(string path, string text) =>
        File.WriteAllTextAsync(path, text, TestContext.Current.CancellationToken);

    private static Task<(int ExitCode, string Log)> Run(
        string workingDirectory,
        IReadOnlyDictionary<string, string?> environment,
        params string[] arguments
    ) => ChildProcess.RunAsync("dotnet", arguments, workingDirectory, environment);
}
