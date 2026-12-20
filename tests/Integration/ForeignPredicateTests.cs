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
                    public static System.DateTimeOffset When(System.Guid id, System.DateOnly date, System.TimeOnly time, System.TimeSpan offset)
                        => id == System.Guid.Empty ? new System.DateTimeOffset(date, time, offset) : throw new System.ArgumentException();
                    public static decimal Balance(decimal value) => value;
                    public static ulong Unsigned(ulong value) => value;
                    public static float Narrow(float value) => value;
                    public static uint[] Bytes(byte[] values) => System.Array.ConvertAll(values, x => (uint)x);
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
            const string selection =
                """<PrologClrImport Include="Business.Pricing.Balance(System.Decimal)" Assembly="Business" ReturnType="System.Decimal" Predicate="balance" />""";
            var rulesPath = Path.Combine(rules, "ForeignRules.dplproj");
            var rulesProject = $"""
                <Project Sdk="Microsoft.NET.Sdk">
                    <Sdk Name="DotProlog.Sdk" Version="{version}" />
                    <PropertyGroup>
                        <OutputType>Exe</OutputType>
                        <TargetFramework>net10.0</TargetFramework>
                        <RootNamespace>ForeignRules</RootNamespace>
                    </PropertyGroup>
                    <ItemGroup>
                        {selection}
                        <ProjectReference Include="../Business/Business.csproj" />
                        <ProjectReference Include="../FsProvider/FsProvider.fsproj" />
                        <ProjectReference Include="../VbProvider/VbProvider.vbproj" />
                        <PackageReference Include="DotProlog.Compiler" Version="{version}" />
                    </ItemGroup>
                </Project>
                """;
            await Write(rulesPath, rulesProject);
            await Write(
                Path.Combine(rules, "rules.pl"),
                """
                :- initialization(main).
                main :-
                    foreign_startup,
                    discount(100.0, 15, 85.0),
                    \+ discount(100.0, 15, 99.0),
                    findall(Y, discount(100.0, 15, Y), [85.0]),
                    balance(decimal(-79228162514264337593543950335,28),decimal(-79228162514264337593543950335,28)),
                    unsigned(18446744073709551615,18446744073709551615),
                    narrow(0.5,0.5), bytes([0,255],[0,255]),
                    timestamp('00000000-0000-0000-0000-000000000000', '2024-02-29', '12:30:45.0000001',
                              '05:30:00', '2024-02-29T12:30:45.0000001+05:30'),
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
                replenish(Item, Updated) :- restock(Item, Updated).
                available(product(Name, N), product(Name, N)) :- N > 0.
                choices(product(apple, 4)).
                choices(product(pear, 2)).
                copy_cart(Cart, Cart).
                copy_products(Items, Items).
                decorate(Label, Items, Result) :- prefix_labels(Label, Items, Text), reverse_labels(Text, Result).
                copy_balance(X,Y) :- balance(X,Y).
                final_price(P, N, X) :- discount(P, N, X).
                double(X, Y) :- foreign_double(X, Y).
                """
            );
            await Write(
                Path.Combine(rules, "rules.dpli"),
                """
                :- clr_module('Rules').
                :- clr_import('Business.Pricing', 'Discount', discount/3, [in(float), in(int32), out(float)]).
                :- clr_import('Business.Pricing', 'When', timestamp/5,
                              [in(guid),in(date_only),in(time_only),in(time_span),out(date_time_offset)]).
                :- clr_import('Business.Pricing', 'Unsigned', unsigned/2, [in(uint64), out(uint64)]).
                :- clr_import('Business.Pricing', 'Narrow', narrow/2, [in(single), out(single)]).
                :- clr_import('Business.Pricing', 'Bytes', bytes/2, [in(array(byte)), out(array(uint32))]).
                :- clr_export(copy_balance/2, det, [in(value, decimal), out(result, decimal)]).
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
                :- clr_import('Business.Pricing', 'Echo', echo_cart/2, [in(record(cart)), out(record(cart))]).
                :- clr_import('Shop.FSharp.Stock', 'Restock', restock/2, [in(record(fs_product)), out(record(fs_product))]).
                :- clr_import('Shop.VisualBasic.Stock', 'Reserve', reserve/2, [in(record(vb_product)), out(record(vb_product))]).
                :- clr_import('Business.Pricing', 'Check', guarded/2, [in(record(guarded)), out(record(guarded))]).
                :- clr_import('Business.Pricing', 'Broken', broken_getter/1, [out(record(guarded))]).
                :- clr_record(fs_product, 'Shop.FSharp.Product', product, [field('Name', atom), field('Units', int32)]).
                :- clr_record(vb_product, 'Shop.VisualBasic.Product', product, [field('Name', atom), field('Units', int32)]).
                :- clr_record(guarded, 'Business.Guarded', units, [field('Units', int32)]).
                :- clr_export(replenish/2, det, [in(item, record(product)), out(updated, record(product))]).
                :- clr_export(replenish/2, det, [in(item, record(fs_product)), out(updated, record(fs_product))]).
                :- clr_export(replenish/2, det, [in(item, record(vb_product)), out(updated, record(vb_product))]).
                :- clr_export(available/2, semidet, [in(item, record(product)), out(updated, record(product))]).
                :- clr_export(choices/1, nondet, [out(item, record(product))]).
                :- clr_export(copy_cart/2, det, [in(source, record(cart)), out(result, record(cart))]).
                :- clr_export(copy_products/2, det, [in(source, list(record(product))), out(result, list(record(product)))]).
                :- clr_export(stock/3, det, [in(name, atom), in(initial, integer), out(result, integer)]).
                :- clr_export(decorate/3, det, [in(label, string), in(items, list(atom)), out(result, list(string))]).
                :- clr_export(final_price/3, det, [in(price, float), in(percent, integer), out(result, float)]).
                :- clr_export(double/2, det, [in(value, integer), out(result, integer)]).
                """
            );
            var models = Directory.CreateDirectory(Path.Combine(rules, "shared models")).FullName;
            var productPath = Path.Combine(models, "product.dplmap");
            const string productMapping =
                ":- clr_record(product, 'Business.Product', product, [field('Name', atom), field('Units', int32)]).";
            await Write(productPath, productMapping);
            await Write(
                Path.Combine(models, "cart.dplmap"),
                ":- clr_record(cart, 'Business.Cart', cart, [field('Items', array(record(product)))])."
            );
            await Write(Path.Combine(rules, "inventory.pl"), "stock_item(product(pear, 5)).\n");
            await Write(
                Path.Combine(rules, "inventory.dpli"),
                """
                :- clr_module('Inventory').
                :- clr_export(stock_item/1, det, [out(item, record(product))]).
                """
            );
            await Write(Path.Combine(rules, "Foreign.cs"), ForeignSource);

            var application = await Run(work, environment, "run", "--project", Path.Combine(rules, "ForeignRules.dplproj"));
            Assert.True(application.ExitCode == 0, $"Running the generated application failed:\n{application.Log}");
            Assert.Equal(["startup", "42"], OutputLines(application.Log)[^2..]);

            var referenceManifest = Path.Combine(rules, "obj", "Debug", "net10.0", "DotProlog.references.json");
            Assert.True(File.Exists(referenceManifest));
            var selected = Path.Combine(Path.GetDirectoryName(referenceManifest)!, "prolog-selections", "DotPrologImports.g.cs");
            Assert.True(File.Exists(selected));
            var selectedStamp = Path.Combine(Path.GetDirectoryName(selected)!, ".generated");
            var selectedAt = File.GetLastWriteTimeUtc(selectedStamp);
            for (var build = 0; build < 2; build++)
            {
                var repeat = await Run(work, environment, "build", rulesPath, "--no-restore");
                Assert.True(repeat.ExitCode == 0, repeat.Log);
                Assert.True(File.Exists(selected));
                Assert.Equal(selectedAt, File.GetLastWriteTimeUtc(selectedStamp));
            }
            await Write(rulesPath, rulesProject.Replace("Assembly=\"Business\"", "Assembly=\"Other\"", StringComparison.Ordinal));
            var wrongAssembly = await Run(work, environment, "build", rulesPath, "--no-restore");
            Assert.NotEqual(0, wrongAssembly.ExitCode);
            Assert.Contains("error DPL4005", wrongAssembly.Log, StringComparison.Ordinal);
            await Write(rulesPath, rulesProject);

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
            // Shared declarations are validated before the per-module contracts.
            Assert.Contains("cart.dplmap(1,1): error DPL2022", strict.Log, StringComparison.Ordinal);

            await WriteLanguageClients(work);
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
                        <ProjectReference Include="../FsClient/FsClient.fsproj" />
                        <ProjectReference Include="../VbClient/VbClient.vbproj" />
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
                using Business;
                using System.Linq;

                using var engine = new PrologEngine();
                using var rules = RulesModule.Create(engine);
                using var inventory = InventoryModule.Create();
                if (inventory.StockItem() != new Product("pear", 5))
                    throw new System.InvalidOperationException("The second module returned the wrong product");
                if (!decimal.GetBits(rules.CopyBalance(-12.30m)).SequenceEqual(decimal.GetBits(-12.30m)))
                    throw new System.InvalidOperationException("Decimal scale changed");
                System.Console.WriteLine(rules.Double(21));
                System.Console.WriteLine(rules.FinalPrice(100.0, 15));
                var item = new Product("apple", 4);
                if (rules.Replenish(item) != new Product("apple", 7)
                    || !rules.TryAvailable(item, out var found) || found != item
                    || rules.TryAvailable(new Product("apple", 0), out var absent) || absent != null
                    || !rules.Choices().SequenceEqual(new[] { item, new Product("pear", 2) }))
                    throw new System.InvalidOperationException("Unexpected record result");
                var items = new[] { item, new Product("梨", 2) };
                var cart = rules.CopyCart(new Cart(items));
                if (!cart.Items.SequenceEqual(items) || ReferenceEquals(cart.Items, items)
                    || !rules.CopyProducts(items).SequenceEqual(items))
                    throw new System.InvalidOperationException("Unexpected nested record result");
                FsClient.Check(rules);
                Client.VbClient.Check(rules);
                var labels = rules.Decorate("★", new[] { "apple", "梨" });
                if (labels.Count != 2 || labels[0] != "★梨" || labels[1] != "★apple")
                    throw new System.InvalidOperationException("Unexpected labels");
                if (rules.Stock("梨", 4) != 6)
                    throw new System.InvalidOperationException("Unexpected stock");
                engine.ConsultOrThrow("runtime_double(Y) :- balance(decimal(1230,2), decimal(1230,2)), restock(product(a,1), product(a,4)), discount(100.0, 15, 85.0), atom_string(a, S), prefix_labels(S, [b], L), reverse_labels(L, [T]), atom_string(ab, T), foreign_double(42, Y).", "runtime.pl");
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

            var nativeClient = Path.Combine(root, "native-client");
            var publishedClient = await Run(
                work,
                environment,
                "publish",
                Path.Combine(consumer, "Consumer.csproj"),
                "-c",
                "Release",
                "-r",
                RuntimeInformation.RuntimeIdentifier,
                "-p:PublishAot=true",
                "-p:RestoreAdditionalProjectSources=https://api.nuget.org/v3/index.json",
                "-o",
                nativeClient
            );
            Assert.True(publishedClient.ExitCode == 0, publishedClient.Log);
            Assert.DoesNotContain("warning IL", publishedClient.Log, StringComparison.Ordinal);
            Assert.Empty(Directory.GetFiles(nativeClient, "*.dll"));
            var nativeConsumer = Path.Combine(nativeClient, OperatingSystem.IsWindows() ? "Consumer.exe" : "Consumer");
            var nativeFacade = await ChildProcess.RunAsync(nativeConsumer, [], work, environment);
            Assert.True(nativeFacade.ExitCode == 0, nativeFacade.Log);
            Assert.Equal(["startup", "42", "42", "85", "84"], OutputLines(nativeFacade.Log));

            await Write(rulesPath, rulesProject.Replace(selection, "", StringComparison.Ordinal));
            // Record exports require binding even after the last import has gone.
            await Write(Path.Combine(rules, "rules.pl"), "sample(product(apple, 2)).\n");
            const string sampleContract = """
                :- clr_module('Rules').
                :- clr_export(sample/1, det, [out(item, record(product))]).
                :- clr_export(sample/1, det, [out(item, record(product))], 'AnotherSample').
                """;
            await Write(Path.Combine(rules, "rules.dpli"), sampleContract);
            var exportOnly = await Run(work, environment, "build", Path.Combine(rules, "ForeignRules.dplproj"));
            Assert.True(exportOnly.ExitCode == 0, exportOnly.Log);
            Assert.False(File.Exists(selected));
            // An unchanged build skips generation. Editing just the map must rebind both modules.
            var stamp = Path.Combine(rules, "obj", "prolog", ".generated");
            var generatedAt = File.GetLastWriteTimeUtc(stamp);
            var unchanged = await Run(work, environment, "build", Path.Combine(rules, "ForeignRules.dplproj"), "--no-restore");
            Assert.True(unchanged.ExitCode == 0, unchanged.Log);
            Assert.Equal(generatedAt, File.GetLastWriteTimeUtc(stamp));
            await Write(productPath, productMapping.Replace("int32", "integer", StringComparison.Ordinal));
            var changedMapping = await Run(
                work,
                environment,
                "build",
                Path.Combine(rules, "ForeignRules.dplproj"),
                "--no-restore"
            );
            Assert.NotEqual(0, changedMapping.ExitCode);
            Assert.Contains("rules.dpli(2,", changedMapping.Log, StringComparison.Ordinal);
            Assert.Contains("rules.dpli(3,", changedMapping.Log, StringComparison.Ordinal);
            Assert.Contains("inventory.dpli(2,", changedMapping.Log, StringComparison.Ordinal);
            Assert.Contains("error DPL4008", changedMapping.Log, StringComparison.Ordinal);
            await Write(productPath, productMapping);
            var fixedMapping = await Run(work, environment, "build", Path.Combine(rules, "ForeignRules.dplproj"), "--no-restore");
            Assert.True(fixedMapping.ExitCode == 0, fixedMapping.Log);
            await Write(
                pricing,
                pricingSource.Replace("string Name, int Units", "string Name, long Units", StringComparison.Ordinal)
            );
            var changedExport = await Run(
                work,
                environment,
                "build",
                Path.Combine(rules, "ForeignRules.dplproj"),
                "--no-restore"
            );
            Assert.NotEqual(0, changedExport.ExitCode);
            Assert.Contains("rules.dpli(2,", changedExport.Log, StringComparison.Ordinal);
            Assert.Contains("error DPL4008", changedExport.Log, StringComparison.Ordinal);
            Assert.Contains("Business.Product.Units", changedExport.Log, StringComparison.Ordinal);
            await Write(pricing, pricingSource);

            // A missing glob entry must invalidate the build even if no remaining file was touched.
            File.Delete(productPath);
            var missingMap = await Run(work, environment, "build", Path.Combine(rules, "ForeignRules.dplproj"), "--no-restore");
            Assert.NotEqual(0, missingMap.ExitCode);
            Assert.Contains("cart.dplmap(1,", missingMap.Log, StringComparison.Ordinal);
            Assert.Contains("error DPL2021", missingMap.Log, StringComparison.Ordinal);
            await Write(Path.Combine(models, "renamed.dplmap"), productMapping);
            var renamedMap = await Run(work, environment, "build", Path.Combine(rules, "ForeignRules.dplproj"), "--no-restore");
            Assert.True(renamedMap.ExitCode == 0, renamedMap.Log);

            // Removing the last use must retire generated attributes even when the shared set remains.
            File.Delete(Path.Combine(rules, "inventory.pl"));
            File.Delete(Path.Combine(rules, "inventory.dpli"));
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

    private static async Task WriteLanguageClients(string work)
    {
        var fs = Directory.CreateDirectory(Path.Combine(work, "FsClient")).FullName;
        await Write(
            Path.Combine(fs, "FsClient.fsproj"),
            """
            <Project Sdk="Microsoft.NET.Sdk">
                <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
                <ItemGroup>
                    <Compile Include="Client.fs" />
                    <ProjectReference Include="../ForeignRules/ForeignRules.dplproj" />
                </ItemGroup>
            </Project>
            """
        );
        await Write(
            Path.Combine(fs, "Client.fs"),
            """
            module FsClient

            let Check (rules: ForeignRules.IRulesModule) =
                let item: Shop.FSharp.Product = { Name = "pear"; Units = 5 }
                let result: Shop.FSharp.Product = rules.Replenish(item)
                if result.Name <> "pear" || result.Units <> 8 then failwith "F# record mismatch"
            """
        );

        var vb = Directory.CreateDirectory(Path.Combine(work, "VbClient")).FullName;
        await Write(
            Path.Combine(vb, "VbClient.vbproj"),
            """
            <Project Sdk="Microsoft.NET.Sdk">
                <PropertyGroup>
                    <TargetFramework>net10.0</TargetFramework>
                    <OptionStrict>On</OptionStrict>
                    <RootNamespace>Client</RootNamespace>
                </PropertyGroup>
                <ItemGroup><ProjectReference Include="../ForeignRules/ForeignRules.dplproj" /></ItemGroup>
            </Project>
            """
        );
        await Write(
            Path.Combine(vb, "Client.vb"),
            """
            Public Module VbClient
                Public Sub Check(rules As ForeignRules.IRulesModule)
                    Dim item As New Shop.VisualBasic.Product("plum", 6)
                    Dim result As Shop.VisualBasic.Product = rules.Replenish(item)
                    If result.Name <> "plum" OrElse result.Units <> 9 Then Throw New System.Exception("VB record mismatch")
                End Sub
            End Module
            """
        );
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
