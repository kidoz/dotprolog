using System.Reflection;
using DotProlog.Compiler;
using DotProlog.Runtime;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace DotProlog.Foreign.SourceGenerator.Tests;

public sealed class PrologForeignPredicateGeneratorTests
{
    [Theory]
    [InlineData("event")]
    [InlineData("class")]
    [InlineData("await")]
    public void EscapedIdentifiersCompileAndRegisterCallablePredicates(string methodName)
    {
        var source = $$"""
            using DotProlog.Runtime;
            namespace @namespace;
            internal static class @struct
            {
                [PrologPredicate(Name = "keyword", Arity = 0)]
                internal static bool @{{methodName}}(ref PrologContext context) => true;
            }
            """;

        (var compilation, var result, _) = Run(source);
        Assert.Empty(result.Diagnostics);
        var assembly = Emit(compilation);
        using var engine = new PrologEngine();
        InvokeRegistry(assembly, engine.Program.Builtins);
        Assert.Equal(RunResult.Success, engine.RunGoal("keyword", out _));
    }

    [Fact]
    public void EmitsStaticRegistryThatRuntimeBytecodeCanCall()
    {
        const string source = """
            using DotProlog.Runtime;

            internal static class CustomerPredicates
            {
                [PrologPredicate(Module = "customer", Name = "write_customer", Arity = 1)]
                internal static bool WriteCustomer(ref PrologContext context, Cell customer)
                {
                    context.Machine.Output.WriteLine(context.Format(customer));
                    return true;
                }
            }
            """;

        (var compilation, _, var generated) = Run(source);
        Assert.Contains(
            "registry.Register(global::DotProlog.Runtime.ModuleProcedureName.For(\"customer\", \"write_customer\"), 1",
            generated,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "CustomerPredicates.WriteCustomer(ref context, machine.Argument(0))",
            generated,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("GetTypes", generated, StringComparison.Ordinal);

        var assembly = Emit(compilation);
        using var engine = new PrologEngine();
        var output = new StringWriter();
        engine.Output = output;
        InvokeRegistry(assembly, engine.Program.Builtins);
        engine.ConsultOrThrow(":- module(customer, []).", "customer.pl");

        Assert.True(engine.RunGoal("customer:write_customer(customer(42))", out _) == RunResult.Success);
        Assert.Equal("customer(42)" + Environment.NewLine, output.ToString());
    }

    private const string Import = """
        [assembly: DotProlog.Generated.ClrImportAttribute("Business.Pricing", "Discount", "discount", "Double,Int32,Double", "rules.dpli", 40, 3, 4)]
        namespace DotProlog.Generated
        {
            [System.AttributeUsage(System.AttributeTargets.Assembly, AllowMultiple = true)]
            internal sealed class ClrImportAttribute : System.Attribute
            {
                public ClrImportAttribute(string type, string method, string name, string signature, string path, int offset, int line, int column) { }
            }
        }
        """;

    private static CompilationReference Provider(string members) =>
        Compilation($"namespace Business; public class Pricing {{ {members} }}").ToMetadataReference();

    private const string Discount = "public static double Discount(double price, int percent) => 85;";

    [Theory]
    [InlineData("public double Discount(double price, int percent) => 0;")]
    [InlineData("public static double Discount(double price, long percent) => 0;")]
    [InlineData("public static int Discount(double price, int percent) => 0;")]
    [InlineData("public static double Discount(double price, int percent = 0) => 0;")]
    [InlineData("public static double Discount(double price, ref int percent) => 0;")]
    [InlineData("public static double Discount<T>(double price, int percent) => 0;")]
    [InlineData("internal static double Discount(double price, int percent) => 0;")]
    public void RejectsInexactImportsAtTheContractLocation(string members)
    {
        var compilation = Compilation(Import).AddReferences(Provider(members));
        var result = Driver().RunGenerators(compilation, TestContext.Current.CancellationToken).GetRunResult();
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("DPL4006", diagnostic.Id);
        var span = diagnostic.Location.GetLineSpan();
        Assert.Equal("rules.dpli", span.Path);
        Assert.Equal(new LinePosition(2, 3), span.StartLinePosition);
        Assert.DoesNotContain("RegisterImports", Assert.Single(result.GeneratedTrees).ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("List:Atom", "string[]")]
    [InlineData("List:String", "System.Collections.Generic.List<string>")]
    [InlineData("List:Int32", "System.Collections.Generic.IReadOnlyList<long>")]
    [InlineData("Array:String", "string[,]")]
    [InlineData("Array:Int32", "int[][]")]
    [InlineData("Array:List:Atom", "System.Collections.Generic.IReadOnlyList<int>[]")]
    public void RejectsInexactCollectionShapes(string descriptor, string type)
    {
        var source = Import.Replace("Double,Int32,Double", descriptor + ",Atom", StringComparison.Ordinal);
        var compilation = Compilation(source)
            .AddReferences(Provider($"public static string Discount({type} items) => string.Empty;"));
        var result = Driver().RunGenerators(compilation, TestContext.Current.CancellationToken).GetRunResult();
        Assert.Equal("DPL4006", Assert.Single(result.Diagnostics).Id);
    }

    [Fact]
    public void BindsNestedTextCollectionsIncludingNullableResults()
    {
        const string signature = "Array:List:Atom,List:Array:String";
        var source = Import.Replace("Double,Int32,Double", signature, StringComparison.Ordinal);
        var provider = Provider(
            """

            #nullable enable
            public static System.Collections.Generic.IReadOnlyList<string?[]?>? Discount(System.Collections.Generic.IReadOnlyList<string>[] items) => null;
            """
        );
        var compilation = Compilation(source).AddReferences(provider);
        var token = TestContext.Current.CancellationToken;
        Driver().RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics, token);
        Assert.Empty(diagnostics);
        Assert.DoesNotContain(
            output.GetDiagnostics(token),
            d => d.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning
        );
    }

    [Theory]
    [InlineData("public class Product { public int Units { get; } }")]
    [InlineData("public class Product(long units) { public int Units => (int)units; }")]
    [InlineData("public class Product(int units = 0) { public int Units => units; }")]
    [InlineData("public class Product(int units) { public static int Units => 1; }")]
    [InlineData("public class Product(int units) { public long Units => units; }")]
    [InlineData("public class Product(int units) { public int Units { private get; set; } = units; }")]
    [InlineData("public class Product(int units) { public int unitsField = units; }")]
    [InlineData("public class Product(int units) { public int Units => units; public required int Other { get; init; } }")]
    [InlineData("public abstract class Product(int units) { public int Units => units; }")]
    [InlineData("public record struct Product(int Units);")]
    [InlineData(
        "public class Product { public int Units => 1; public Product(int n) {} [System.Runtime.CompilerServices.OverloadResolutionPriority(1)] public Product(long n) {} }"
    )]
    public void RejectsUnusableRecordInputsAtTheContractLocation(string definition)
    {
        var source = Import.Replace(
            "Double,Int32,Double",
            "Record:Business.Product:product:1:Units:Int32,Int32",
            StringComparison.Ordinal
        );
        var provider = Compilation(
            $"namespace Business; {definition} public static class Pricing {{ public static int Discount(Product p) => 0; }}"
        );
        Assert.DoesNotContain(
            provider.GetDiagnostics(TestContext.Current.CancellationToken),
            d => d.Severity == DiagnosticSeverity.Error
        );
        var compilation = Compilation(source).AddReferences(provider.ToMetadataReference());
        var result = Driver().RunGenerators(compilation, TestContext.Current.CancellationToken).GetRunResult();
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("DPL4008", diagnostic.Id);
        Assert.Equal("rules.dpli", diagnostic.Location.GetLineSpan().Path);
        Assert.DoesNotContain("RegisterImports", Assert.Single(result.GeneratedTrees).ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "Units", false)]
    [InlineData(true, "Units", true)]
    [InlineData(false, "Missing", true)]
    public void FacadeRecordsRequireConstructionOnlyForOutputs(bool construct, string property, bool invalid)
    {
        var source = $$"""
            [assembly: DotProlog.Generated.ClrExportRecordAttribute("sample/1", {{(
                construct ? "true" : "false"
            )}}, "Record:Business.Item:item:1:{{property}}:Int32", "sample.dpli", 40, 4, 9)]
            namespace DotProlog.Generated
            {
                internal sealed class ClrExportRecordAttribute : System.Attribute
                {
                    public ClrExportRecordAttribute(string indicator, bool construct, string mapping, string path, int offset, int line, int column) { }
                }
            }
            """;
        var provider = Compilation("namespace Business; public class Item { private Item(int units) {} public int Units => 1; }");
        var compilation = Compilation(source).AddReferences(provider.ToMetadataReference());
        var result = Driver().RunGenerators(compilation, TestContext.Current.CancellationToken).GetRunResult();
        Assert.DoesNotContain("RegisterImports", Assert.Single(result.GeneratedTrees).ToString(), StringComparison.Ordinal);
        if (!invalid)
        {
            Assert.Empty(result.Diagnostics);
            return;
        }
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal("DPL4008", error.Id);
        Assert.Equal("sample.dpli", error.Location.GetLineSpan().Path);
        Assert.Equal(new LinePosition(3, 8), error.Location.GetLineSpan().StartLinePosition);
    }

    [Fact]
    public void OutputOnlyRecordUsesEscapedPropertiesWithoutRequiringAPublicConstructor()
    {
        var source = Import.Replace("Double,Int32,Double", "Record:Business.class:item:1:event:Atom", StringComparison.Ordinal);
        var provider = Compilation(
            """
            namespace Business;
            public sealed class @class
            {
                private @class() {}
                public string @event => "ok";
                public static @class Create() => new();
            }
            public static class Pricing { public static @class Discount() => @class.Create(); }
            """
        );
        var compilation = Compilation(source).AddReferences(provider.ToMetadataReference());
        var token = TestContext.Current.CancellationToken;
        Driver().RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics, token);
        Assert.Empty(diagnostics);
        Assert.DoesNotContain(
            output.GetDiagnostics(token),
            d => d.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning
        );
    }

    [Fact]
    public void ResolutionRequiresOneVisibleProviderAndRejectsShadowing()
    {
        var compilation = Compilation(Import);
        var reference = Provider(Discount);
        var valid = compilation.AddReferences(reference);
        var token = TestContext.Current.CancellationToken;
        GeneratorDriver driver = Driver();
        driver = driver.RunGenerators(compilation, token);
        Assert.Equal("DPL4005", Assert.Single(driver.GetRunResult().Diagnostics).Id);
        driver = driver.RunGeneratorsAndUpdateCompilation(valid, out var output, out var diagnostics, token);
        Assert.Empty(diagnostics);
        Assert.DoesNotContain(output.GetDiagnostics(token), d => d.Severity == DiagnosticSeverity.Error);
        var duplicate = valid.AddReferences(Provider(Discount));
        Assert.Equal("DPL4007", Assert.Single(driver.RunGenerators(duplicate, token).GetRunResult().Diagnostics).Id);
        var shadow = valid.AddSyntaxTrees(Parse("namespace Business; public class Pricing { }"));
        Assert.Equal("DPL4007", Assert.Single(driver.RunGenerators(shadow, token).GetRunResult().Diagnostics).Id);
    }

    [Fact]
    public void RejectsAnOverloadPriorityThatWouldRedirectTheGeneratedCall()
    {
        var provider = Provider(
            Discount
                + """
                [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]
                public static double Discount(double price, long percent) => -1;
                """
        );
        var compilation = Compilation(Import).AddReferences(provider);
        var result = Driver().RunGenerators(compilation, TestContext.Current.CancellationToken).GetRunResult();
        Assert.Equal("DPL4007", Assert.Single(result.Diagnostics).Id);
    }

    [Fact]
    public void RejectsDuplicateImportedAndAttributedPredicates()
    {
        var compilation = Compilation(
                Import
                    + """
                    internal static class Local
                    {
                        [DotProlog.Runtime.PrologPredicate(Name = "discount", Arity = 3)]
                        public static bool Call(ref DotProlog.Runtime.PrologContext c, DotProlog.Runtime.Cell a, DotProlog.Runtime.Cell b, DotProlog.Runtime.Cell d) => true;
                    }
                    """
            )
            .AddReferences(Provider(Discount));
        var result = Driver().RunGenerators(compilation, TestContext.Current.CancellationToken).GetRunResult();
        Assert.Equal(2, result.Diagnostics.Length);
        Assert.All(result.Diagnostics, d => Assert.Equal("DPL4003", d.Id));
        Assert.DoesNotContain("discount", Assert.Single(result.GeneratedTrees).ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyInputStillEmitsTheHostRegistryContract()
    {
        (_, _, var generated) = Run("internal static class Empty { }");

        Assert.Contains("internal static class ForeignPredicateRegistry", generated, StringComparison.Ordinal);
        Assert.Contains("internal static void Register", generated, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("private static bool Wrong(ref PrologContext context) => true;", "public or internal static")]
    [InlineData("internal static int Wrong(ref PrologContext context) => 0;", "static bool")]
    [InlineData("internal static bool Wrong(PrologContext context) => true;", "ref DotProlog.Runtime.PrologContext")]
    [InlineData("internal static bool Wrong(ref PrologContext context, int value) => true;", "DotProlog.Runtime.Cell parameters")]
    public void InvalidSignatureProducesPositionedDiagnosticInsteadOfBrokenCSharp(string method, string message)
    {
        var source = $$"""
            using DotProlog.Runtime;
            internal static class Predicates
            {
                [PrologPredicate(Name = "wrong", Arity = 0)]
                {{method}}
            }
            """;

        (var compilation, var result, var generated) = Run(source);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("DPL4001", diagnostic.Id);
        Assert.Contains(message, diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Equal("Foreign.cs", diagnostic.Location.GetLineSpan().Path);
        Assert.Equal(4, diagnostic.Location.GetLineSpan().StartLinePosition.Line);
        Assert.DoesNotContain("Predicates.Wrong", generated, StringComparison.Ordinal);
        Assert.True(
            compilation
                .GetDiagnostics(TestContext.Current.CancellationToken)
                .All(diagnostic => diagnostic.Severity != DiagnosticSeverity.Error)
        );
    }

    [Fact]
    public void InaccessibleContainingTypeIsASignatureDiagnostic()
    {
        const string source = """
            using DotProlog.Runtime;
            internal static class Outer
            {
                private static class Predicates
                {
                    [PrologPredicate(Name = "hidden", Arity = 0)]
                    internal static bool Hidden(ref PrologContext context) => true;
                }
            }
            """;

        (_, GeneratorDriverRunResult result, string generated) = Run(source);
        Assert.Equal("DPL4001", Assert.Single(result.Diagnostics).Id);
        Assert.DoesNotContain("Predicates.Hidden", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void InvalidDeclarationAndUnsupportedDeterminismHaveDistinctDiagnostics()
    {
        const string source = """
            using DotProlog.Runtime;
            internal static class Predicates
            {
                [PrologPredicate(Name = "", Arity = -1)]
                internal static bool Invalid(ref PrologContext context) => true;

                [PrologPredicate(Name = "many", Arity = 0, Determinism = "nondet")]
                internal static bool Many(ref PrologContext context) => true;
            }
            """;

        (_, var result, var generated) = Run(source);
        Assert.Equal(["DPL4002", "DPL4004"], result.Diagnostics.Select(diagnostic => diagnostic.Id));
        Assert.DoesNotContain("Predicates.Invalid", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("Predicates.Many", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void DuplicateRegistrationsAreLocatedAndNotEmitted()
    {
        const string source = """
            using DotProlog.Runtime;
            internal static class Predicates
            {
                [PrologPredicate(Name = "same", Arity = 0)]
                internal static bool First(ref PrologContext context) => true;

                [PrologPredicate(Name = "same", Arity = 0)]
                internal static bool Second(ref PrologContext context) => false;
            }
            """;

        (_, var result, var generated) = Run(source);
        Assert.Equal(2, result.Diagnostics.Length);
        Assert.All(result.Diagnostics, diagnostic => Assert.Equal("DPL4003", diagnostic.Id));
        Assert.All(result.Diagnostics, diagnostic => Assert.True(diagnostic.Location.IsInSource));
        Assert.DoesNotContain("Predicates.First", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("Predicates.Second", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void RegistrationOrderIsDeterministicAndIndependentOfDeclarationOrder()
    {
        const string first = """
            using DotProlog.Runtime;
            internal static class Predicates
            {
                [PrologPredicate(Name = "zeta", Arity = 0)]
                internal static bool Z(ref PrologContext context) => true;
                [PrologPredicate(Name = "alpha", Arity = 0)]
                internal static bool A(ref PrologContext context) => true;
            }
            """;
        const string second = """
            using DotProlog.Runtime;
            internal static class Predicates
            {
                [PrologPredicate(Name = "alpha", Arity = 0)]
                internal static bool A(ref PrologContext context) => true;
                [PrologPredicate(Name = "zeta", Arity = 0)]
                internal static bool Z(ref PrologContext context) => true;
            }
            """;

        (_, _, var firstOutput) = Run(first);
        (_, _, var secondOutput) = Run(second);
        Assert.Equal(firstOutput, secondOutput);
    }

    private const string Duplicates = """
        using DotProlog.Runtime;
        internal static class Predicates
        {
            [PrologPredicate(Name = "same", Arity = 0)]
            internal static bool First(ref PrologContext context) => true;

            [PrologPredicate(Name = "same", Arity = 0)]
            internal static bool Second(ref PrologContext context) => false;
        }
        """;

    [Fact]
    public void RenamingOneOfTwoDuplicateRegistrationsKeepsTheOtherRegistered()
    {
        // The second run edits one attribute the way an editor does: one text change, and a
        // compilation derived from the first.
        var tree = Parse(Duplicates);
        var compilation = Compilation(tree);
        GeneratorDriver driver = Driver();
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out _, TestContext.Current.CancellationToken);
        Assert.Equal(2, driver.GetRunResult().Diagnostics.Length);

        var secondName = Duplicates.LastIndexOf("\"same\"", StringComparison.Ordinal);
        var text = tree.GetText(TestContext.Current.CancellationToken)
            .WithChanges(new TextChange(new TextSpan(secondName, 6), "\"other\""));
        driver = driver.RunGeneratorsAndUpdateCompilation(
            compilation.ReplaceSyntaxTree(tree, tree.WithChangedText(text)),
            out _,
            out _,
            TestContext.Current.CancellationToken
        );

        var result = driver.GetRunResult();
        Assert.Empty(result.Diagnostics);
        var generated = Assert.Single(result.GeneratedTrees).ToString();
        Assert.Contains("registry.Register(\"same\", 0, static machine =>", generated, StringComparison.Ordinal);
        Assert.Contains("registry.Register(\"other\", 0, static machine =>", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void ACandidateFromARunWithDuplicatesIsRegisteredWhenItComesBackWithoutOne()
    {
        // Roslyn caches transform results, so a candidate it kept from a run where it was one of
        // two duplicates can come back in a later run beside a registration that was renamed.
        var duplicated = Candidates(Parse(Duplicates));
        var secondName = Duplicates.LastIndexOf("\"same\"", StringComparison.Ordinal);
        var renamed = Candidates(Parse(Duplicates.Remove(secondName, 6).Insert(secondName, "\"other\"")));
        Assert.Equal(["same/0", "same/0"], duplicated.Select(candidate => candidate.Identity).Order(StringComparer.Ordinal));
        Assert.Equal(["other/0", "same/0"], renamed.Select(candidate => candidate.Identity).Order(StringComparer.Ordinal));

        var text = PrologForeignPredicateGenerator.Emit(
            [
                duplicated.First(candidate => candidate.Identity == "same/0"),
                renamed.First(candidate => candidate.Identity == "other/0"),
            ],
            static _ => { }
        );

        Assert.Contains("registry.Register(\"same\", 0, static machine =>", text, StringComparison.Ordinal);
        Assert.Contains("registry.Register(\"other\", 0, static machine =>", text, StringComparison.Ordinal);
    }

    private static PrologForeignPredicateGenerator.Candidate[] Candidates(SyntaxTree tree)
    {
        GeneratorDriver driver = Driver();
        driver = driver.RunGeneratorsAndUpdateCompilation(Compilation(tree), out _, out _, TestContext.Current.CancellationToken);
        return
        [
            .. driver
                .GetRunResult()
                .Results[0]
                .TrackedSteps.SelectMany(step => step.Value)
                .SelectMany(run => run.Outputs)
                .Select(output => output.Value)
                .OfType<PrologForeignPredicateGenerator.Candidate>(),
        ];
    }

    [Fact]
    public void UnchangedDriverRunUsesCachedGeneratedOutput()
    {
        var compilation = Compilation("internal static class Empty { }");
        GeneratorDriver driver = Driver();
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out _, TestContext.Current.CancellationToken);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out _, TestContext.Current.CancellationToken);

        var result = driver.GetRunResult();
        var reasons = result
            .Results[0]
            .TrackedSteps.SelectMany(step => step.Value)
            .SelectMany(step => step.Outputs)
            .Select(output => output.Reason)
            .ToArray();
        Assert.Contains(IncrementalStepRunReason.Cached, reasons);
        Assert.DoesNotContain(IncrementalStepRunReason.Modified, reasons);
    }

    private static (Compilation Compilation, GeneratorDriverRunResult Result, string Generated) Run(string source)
    {
        var compilation = Compilation(source);
        GeneratorDriver driver = Driver();
        driver = driver.RunGeneratorsAndUpdateCompilation(
            compilation,
            out var output,
            out _,
            TestContext.Current.CancellationToken
        );
        var result = driver.GetRunResult();
        var generated = Assert.Single(result.GeneratedTrees).ToString();
        return (output, result, generated);
    }

    private static CSharpGeneratorDriver Driver() =>
        CSharpGeneratorDriver.Create(
            [new PrologForeignPredicateGenerator().AsSourceGenerator()],
            parseOptions: new CSharpParseOptions(LanguageVersion.Latest),
            driverOptions: new GeneratorDriverOptions(trackIncrementalGeneratorSteps: true)
        );

    private static CSharpCompilation Compilation(string source) => Compilation(Parse(source));

    private static SyntaxTree Parse(string source) =>
        CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest), path: "Foreign.cs");

    private static CSharpCompilation Compilation(SyntaxTree tree)
    {
        var runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        return CSharpCompilation.Create(
            $"ForeignGenerator_{Guid.NewGuid():N}",
            [tree],
            [
                MetadataReference.CreateFromFile(Path.Combine(runtime, "System.Private.CoreLib.dll")),
                MetadataReference.CreateFromFile(Path.Combine(runtime, "System.Runtime.dll")),
                MetadataReference.CreateFromFile(typeof(Machine).Assembly.Location),
            ],
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable
            )
        );
    }

    private static Assembly Emit(Compilation compilation)
    {
        using var image = new MemoryStream();
        var emitted = compilation.Emit(image);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        return Assembly.Load(image.ToArray());
    }

    private static void InvokeRegistry(Assembly assembly, BuiltinRegistry registry)
    {
        var type = assembly.GetType("DotProlog.Generated.ForeignPredicateRegistry")!;
        var register = type.GetMethod("Register", BindingFlags.NonPublic | BindingFlags.Static)!;
        register.Invoke(null, [registry]);
    }
}
