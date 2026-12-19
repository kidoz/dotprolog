using DotProlog.Syntax;

namespace DotProlog.CodeGen.CSharp.Tests;

/// <summary>Reading a <c>.dpli</c> contract, and rejecting the ways it can be wrong.</summary>
public sealed class ContractReaderTests
{
    private static ContractReadResult Read(string contract) => ContractReader.Read(contract, "Fallback", "test.dpli");

    private static ModuleContract ReadValid(string contract)
    {
        var result = Read(contract);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        return result.Contract!;
    }

    private static string ErrorId(string contract)
    {
        var result = Read(contract);
        Assert.False(result.Success);
        return result.Diagnostics.First(d => d.Severity == DiagnosticSeverity.Error).Id;
    }

    [Fact]
    public void ImportsPreserveTheExactSignatureAndContractPosition()
    {
        var contract = ReadValid(
            """
            :- clr_module('Rules').
            :- clr_import('Business.class', 'event', discount/4, [in(float), in(int32), in(integer), out(boolean)]).
            :- clr_import('Business.Clock', 'Now', now/1, [out(integer)]).
            """
        );
        Assert.Empty(contract.Exports);
        Assert.Equal(2, contract.Imports.Count);
        var import = contract.Imports[0];
        Assert.Equal("Business.class", import.TypeName);
        Assert.Equal("event", import.MethodName);
        Assert.Equal("discount", import.PredicateName);
        Assert.Equal([ImportType.Double, ImportType.Int32, ImportType.Int64, ImportType.Boolean], import.Signature);
        Assert.Equal((2, 4), (import.Span.Line, import.Span.Column));
    }

    [Theory]
    [InlineData("'Bad; Code.X', 'F', f/1, [out(integer)]")]
    [InlineData("'A.B', 'F()', f/1, [out(integer)]")]
    [InlineData("'A.B', 'F', f/0, []")]
    [InlineData("'A.B', 'F', f/256, []")]
    [InlineData("'A.B', 'F', 'a:b'/1, [out(float)]")]
    [InlineData("'A.B', 'F', f/2, [out(boolean)]")]
    [InlineData("'A.B', 'F', f/1, [in(integer)]")]
    [InlineData("'A.B', 'F', f/1, [out(text)]")]
    [InlineData("'A.B', 'F', f/1, [out(list(term))]")]
    [InlineData("'A.B', 'F', f/1, [out(array)]")]
    [InlineData("'A.B', 'F', f/1, [out(array(int32, atom))]")]
    [InlineData("'A.B', 'F', f/2, [out(integer),out(integer)]")]
    [InlineData("'A.B', 'F', f/2, [in(integer)|Tail]")]
    [InlineData("'A.B', 'F', f/2")]
    public void RejectsMalformedImports(string arguments)
    {
        var result = Read($":- clr_module('M').\n:- clr_import({arguments}).");
        Assert.Null(result.Contract);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("DPL2017", diagnostic.Id);
        Assert.Equal(2, diagnostic.Span.Line);
    }

    [Theory]
    [InlineData("discount", "discount(_,_,_).")]
    [InlineData("discount", ":- dynamic(discount/3).")]
    [InlineData("arg", "other.")]
    public void ImportsCannotReplaceDeclaredOrPredefinedPredicates(string name, string source)
    {
        var contract = ReadValid(
            $":- clr_module('M').\n:- clr_import('Business.Pricing', 'Discount', {name}/3, [in(float),in(int32),out(float)])."
        );
        var generator = new ImportGenerator();
        generator.Add(contract, "rules.dpli");
        List<Diagnostic> diagnostics = [];
        generator.InspectSources(
            [("rules.pl", source)],
            Runtime.PrologLanguageMode.Modern,
            Runtime.PrologFlagOverrides.None,
            null,
            diagnostics.Add
        );
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("DPL2019", diagnostic.Id);
        Assert.Equal("rules.dpli", diagnostic.FileName);
    }

    [Fact]
    public void ImportsPreserveTextKindsAndCollectionShapes()
    {
        var contract = ReadValid(
            """
            :- clr_module('Rules').
            :- clr_import('A.B', 'Convert', convert/2, [in(list(array(atom))), out(array(list(string)))]).
            """
        );
        Assert.Equal(
            [ImportType.List(ImportType.Array(ImportType.Atom)), ImportType.Array(ImportType.List(ImportType.String))],
            Assert.Single(contract.Imports).Signature
        );
    }

    [Fact]
    public void RecordPropertiesKeepTheirDeclaredOrderAndNestedTypes()
    {
        var contract = ReadValid(
            """
            :- clr_module('Rules').
            :- clr_import('A.B', 'Load', load/1,
                [out(record('Shop.Cart', cart, [field('Owner', string),
                    field('Items', list(record('Shop.Item', item, [field('Name', atom)])))]))]).
            """
        );
        var type = Assert.Single(Assert.Single(contract.Imports).Signature);
        Assert.Equal("Shop.Cart", type.TypeName);
        Assert.Equal("cart", type.Functor);
        Assert.Equal(["Owner", "Items"], type.Fields.Select(field => field.Property));
        Assert.Equal("Record:Shop.Cart:cart:2:Owner:String:Items:List:Record:Shop.Item:item:1:Name:Atom", type.ToString());
    }

    [Theory]
    [InlineData("'Cart', cart, [field('Name', atom)]")]
    [InlineData("'Shop.Cart', 'a:b', [field('Name', atom)]")]
    [InlineData("'Shop.Cart', cart, []")]
    [InlineData("'Shop.Cart', cart, [field('Name', atom)|Tail]")]
    [InlineData("'Shop.Cart', cart, [field('Name', atom),field('Name', int32)]")]
    [InlineData("'Shop.Cart', cart, [field('Name()', atom)]")]
    [InlineData("'Shop.Cart', cart, [field('Name', term)]")]
    [InlineData("'Shop.Cart', cart, [field('Name', list(list(list(list(list(list(list(list(atom)))))))))]")]
    public void RejectsInvalidRecordDeclarations(string arguments)
    {
        Assert.Equal("DPL2017", ErrorId($":- clr_module('M').\n:- clr_import('A.B', 'F', f/1, [out(record({arguments}))])."));
    }

    [Fact]
    public void RecordArityRespectsMachineLimit()
    {
        var fields = string.Join(",", Enumerable.Range(1, 255).Select(i => $"field(p{i}, atom)"));
        ReadValid(Contract(fields));
        Assert.Equal("DPL2017", ErrorId(Contract(fields + ",field(extra, atom)")));

        static string Contract(string fields) =>
            $":- clr_module('M').\n:- clr_import('A.B', 'F', f/1, [out(record('A.B', b, [{fields}]))]).";
    }

    [Fact]
    public void ImportCollectionDepthIsBounded()
    {
        var element = "string";
        for (var i = 0; i < 8; i++)
            element = $"list({element})";
        ReadValid($":- clr_module('M').\n:- clr_import('A.B', 'F', f/1, [out({element})]).");
        Assert.Equal("DPL2017", ErrorId($":- clr_module('M').\n:- clr_import('A.B', 'F', f/1, [out(array({element}))])."));
    }

    [Fact]
    public void StringExportsRequireModernMode()
    {
        const string contract = ":- clr_module('M').\n:- clr_export(p/1, det, [out(v, list(string))]).";
        ReadValid(contract);
        var strict = ContractReader.Read(contract, "Fallback", "test.dpli", Runtime.PrologLanguageMode.StrictIso);
        Assert.Equal("DPL2006", Assert.Single(strict.Diagnostics).Id);
        Assert.Equal("DPL2006", ErrorId(":- clr_module('M').\n:- clr_export(p/1, det, [out(v, array(atom))])."));
    }

    [Fact]
    public void ReadsTheModuleAndItsExports()
    {
        var contract = ReadValid(
            """
            :- clr_module('Pricing').
            :- clr_export(discount/3, det, [in(price, float), in(percent, integer), out(result, float)]).
            """
        );

        Assert.Equal("Pricing", contract.ClrTypeName);
        var export = Assert.Single(contract.Exports);
        Assert.Equal("discount", export.PredicateName);
        Assert.Equal(3, export.Arity);
        Assert.Equal(Determinism.Det, export.Determinism);
        Assert.Equal(2, export.Inputs.Count());
        Assert.Single(export.Outputs);
    }

    [Fact]
    public void FallsBackToTheSuppliedNamespace()
    {
        Assert.Equal("Fallback", ReadValid(":- clr_module('M').").Namespace);
    }

    [Fact]
    public void ADeclaredNamespaceWins()
    {
        Assert.Equal("Contoso.Rules", ReadValid(":- clr_module('M').\n:- clr_namespace('Contoso.Rules').").Namespace);
    }

    [Theory]
    [InlineData("atom", "string")]
    [InlineData("string", "string")]
    [InlineData("integer", "long")]
    [InlineData("float", "double")]
    [InlineData("term", "global::DotProlog.Runtime.PrologValue")]
    public void MapsEachScalarType(string prologType, string clrType)
    {
        var contract = ReadValid($":- clr_module('M').\n:- clr_export(p/1, det, [out(v, {prologType})]).");

        Assert.Equal(clrType, contract.Exports[0].Arguments[0].Type.ClrTypeName);
    }

    [Fact]
    public void MapsNestedListTypes()
    {
        var contract = ReadValid(":- clr_module('M').\n:- clr_export(p/1, det, [out(v, list(list(atom)))]).");

        Assert.Equal(
            "global::System.Collections.Generic.IReadOnlyList<global::System.Collections.Generic.IReadOnlyList<string>>",
            contract.Exports[0].Arguments[0].Type.ClrTypeName
        );
    }

    [Theory]
    [InlineData("det", Determinism.Det)]
    [InlineData("semidet", Determinism.Semidet)]
    [InlineData("multi", Determinism.Multi)]
    [InlineData("nondet", Determinism.Nondet)]
    public void ReadsEachDeterminism(string name, Determinism expected)
    {
        var contract = ReadValid($":- clr_module('M').\n:- clr_export(p/1, {name}, [out(v, atom)]).");

        Assert.Equal(expected, contract.Exports[0].Determinism);
    }

    [Fact]
    public void AContractWithoutAModuleDeclarationIsRejected()
    {
        Assert.Equal(CodeGenDiagnosticIds.MissingModuleDeclaration, ErrorId(":- clr_export(p/1, det, [out(v, atom)])."));
    }

    [Fact]
    public void AnUnknownDirectiveIsRejected()
    {
        Assert.Equal(CodeGenDiagnosticIds.UnknownDirective, ErrorId(":- clr_module('M').\n:- something_else(1)."));
    }

    [Fact]
    public void AnExportWithoutAPredicateIndicatorIsRejected()
    {
        Assert.Equal(
            CodeGenDiagnosticIds.InvalidPredicateIndicator,
            ErrorId(":- clr_module('M').\n:- clr_export(p, det, [out(v, atom)]).")
        );
    }

    [Fact]
    public void AnUnknownDeterminismIsRejected()
    {
        Assert.Equal(
            CodeGenDiagnosticIds.UnknownDeterminism,
            ErrorId(":- clr_module('M').\n:- clr_export(p/1, sometimes, [out(v, atom)]).")
        );
    }

    [Fact]
    public void AnUnknownTypeIsRejected()
    {
        Assert.Equal(
            CodeGenDiagnosticIds.UnknownType,
            ErrorId(":- clr_module('M').\n:- clr_export(p/1, det, [out(v, widget)]).")
        );
    }

    [Fact]
    public void AnArgumentThatIsNotInOrOutIsRejected()
    {
        Assert.Equal(
            CodeGenDiagnosticIds.InvalidArgument,
            ErrorId(":- clr_module('M').\n:- clr_export(p/1, det, [maybe(v, atom)]).")
        );
    }

    [Fact]
    public void ArgumentCountMustMatchTheArity()
    {
        // A mismatch here would produce a facade that calls the predicate wrongly at run time.
        Assert.Equal(
            CodeGenDiagnosticIds.ArityMismatch,
            ErrorId(":- clr_module('M').\n:- clr_export(p/3, det, [out(v, atom)]).")
        );
    }

    [Fact]
    public void ADeterministicExportWithNoOutputsIsRejected()
    {
        // Its C# method would have no result at all; semidet is what was meant.
        Assert.Equal(
            CodeGenDiagnosticIds.DeterministicExportNeedsOutput,
            ErrorId(":- clr_module('M').\n:- clr_export(p/1, det, [in(v, atom)]).")
        );
    }

    [Fact]
    public void ClrExportFourNamesTheGeneratedMethod()
    {
        var contract = ReadValid(
            ":- clr_module('M').\n:- clr_export(nrev/2, det, [in(l, list(atom)), out(r, list(atom))], 'NaiveReverse')."
        );

        Assert.Equal("NaiveReverse", contract.Exports[0].ClrName);
    }

    [Fact]
    public void AGeneratedNameThatIsNotAnAtomIsRejected()
    {
        Assert.Equal(
            CodeGenDiagnosticIds.InvalidClrName,
            ErrorId(":- clr_module('M').\n:- clr_export(p/1, det, [out(v, atom)], 42).")
        );
    }

    [Fact]
    public void TwoModesWithDifferentInputsOverloadCleanly()
    {
        // append(+,+,-) and append(+,-,-) take different numbers of inputs, so C# overloading covers it.
        var contract = ReadValid(
            """
            :- clr_module('M').
            :- clr_export(append/3, det, [in(a, list(atom)), in(b, list(atom)), out(c, list(atom))]).
            :- clr_export(append/3, nondet, [in(c, list(atom)), out(a, list(atom)), out(b, list(atom))]).
            """
        );

        Assert.Equal(2, contract.Exports.Count);
    }

    [Fact]
    public void TwoModesWithTheSameInputsAreRejectedUnlessOneIsRenamed()
    {
        // Both take two lists, so both would generate the same C# method.
        const string Clashing = """
            :- clr_module('M').
            :- clr_export(append/3, nondet, [in(a, list(atom)), out(b, list(atom)), in(c, list(atom))]).
            :- clr_export(append/3, nondet, [out(a, list(atom)), in(b, list(atom)), in(c, list(atom))]).
            """;

        Assert.Equal(CodeGenDiagnosticIds.DuplicateMethodSignature, ErrorId(Clashing));

        // Naming one of them resolves it, which is what clr_export/4 is for.
        var resolved = ReadValid(
            """
            :- clr_module('M').
            :- clr_export(append/3, nondet, [in(a, list(atom)), out(b, list(atom)), in(c, list(atom))], 'AppendLeft').
            :- clr_export(append/3, nondet, [out(a, list(atom)), in(b, list(atom)), in(c, list(atom))]).
            """
        );

        Assert.Equal("AppendLeft", resolved.Exports[0].ClrName);
    }

    [Fact]
    public void MethodNamesThatCollideAfterNormalizationAreRejected()
    {
        const string Contract = """
            :- clr_module('M').
            :- clr_export(foo_bar/1, nondet, [out(v, atom)]).
            :- clr_export(foo__bar/1, nondet, [out(v, atom)]).
            """;

        var result = Read(Contract);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == CodeGenDiagnosticIds.DuplicateMethodSignature);
    }

    [Fact]
    public void BackingFieldsThatCollideAfterNormalizationAreRejected()
    {
        const string Contract = """
            :- clr_module('M').
            :- clr_export(foo_bar/1, det, [out(v, atom)], 'First').
            :- clr_export(foo__bar/1, det, [out(v, atom)], 'Second').
            """;

        Assert.Equal(CodeGenDiagnosticIds.EmittedNameCollision, ErrorId(Contract));
    }

    [Theory]
    [InlineData(":- clr_export(p/2, nondet, [in(cancellation_token, integer), out(v, integer)]).")]
    [InlineData(":- clr_export(p/2, semidet, [in(value, atom), out(value, atom)]).")]
    [InlineData(":- clr_export(p/3, semidet, [in(result, atom), out(value, atom), out(other, atom)]).")]
    public void ParameterNamesThatCollideAfterNormalizationAreRejected(string export)
    {
        Assert.Equal(CodeGenDiagnosticIds.EmittedNameCollision, ErrorId($":- clr_module('M'). {export}"));
    }

    [Fact]
    public void ResultTypesThatCollideAcrossOverloadsAreRejected()
    {
        const string Contract = """
            :- clr_module('M').
            :- clr_export(first/3, det, [in(input, atom), out(a, atom), out(b, atom)], 'Convert').
            :- clr_export(second/3, det, [in(input, integer), out(a, atom), out(b, atom)], 'Convert').
            """;

        Assert.Equal(CodeGenDiagnosticIds.EmittedNameCollision, ErrorId(Contract));
    }

    [Theory]
    [InlineData("[out(a_b, atom), out(a__b, atom)]")]
    [InlineData("[out(convert_result, atom), out(other, atom)]")]
    public void ResultMembersThatCollideAfterNormalizationAreRejected(string arguments)
    {
        Assert.Equal(
            CodeGenDiagnosticIds.EmittedNameCollision,
            ErrorId($":- clr_module('M'). :- clr_export(convert/2, det, {arguments}).")
        );
    }

    [Theory]
    [InlineData("Create")]
    [InlineData("Dispose")]
    public void GeneratedFactoryAndDisposalNamesAreReserved(string name)
    {
        Assert.Equal(
            CodeGenDiagnosticIds.DuplicateMethodSignature,
            ErrorId($":- clr_module('M'). :- clr_export(p/0, semidet, [], '{name}').")
        );
    }

    [Theory]
    [InlineData("has-dash")]
    [InlineData("2Fast")]
    [InlineData("class")]
    public void AModuleNameThatIsNotACSharpIdentifierIsRejected(string name)
    {
        Assert.Equal(CodeGenDiagnosticIds.InvalidModuleTypeName, ErrorId($":- clr_module('{name}')."));
    }

    [Theory]
    [InlineData("Contoso.9rules")]
    [InlineData("Contoso..Rules")]
    [InlineData("Contoso.@Class")]
    public void ANamespaceThatIsNotDottedIdentifiersIsRejected(string name)
    {
        Assert.Equal(CodeGenDiagnosticIds.InvalidNamespace, ErrorId($":- clr_module('M').\n:- clr_namespace('{name}')."));
    }

    [Theory]
    [InlineData("2fast")]
    [InlineData("has-dash")]
    [InlineData("with space")]
    public void APredicateNameThatDoesNotMapToAnIdentifierIsRejected(string name)
    {
        Assert.Equal(
            CodeGenDiagnosticIds.NameDoesNotMapToIdentifier,
            ErrorId($":- clr_module('M').\n:- clr_export('{name}'/1, det, [out(v, atom)]).")
        );
    }

    [Fact]
    public void AnArgumentNameThatDoesNotMapToAnIdentifierIsRejected()
    {
        Assert.Equal(
            CodeGenDiagnosticIds.NameDoesNotMapToIdentifier,
            ErrorId(":- clr_module('M').\n:- clr_export(p/1, det, [out('the value', atom)]).")
        );
    }

    [Theory]
    [InlineData("__arglist")]
    [InlineData("__makeref")]
    [InlineData("__reftype")]
    [InlineData("__refvalue")]
    [InlineData("Not Valid")]
    [InlineData("double")]
    public void AGeneratedNameThatIsNotACSharpIdentifierIsRejected(string alias)
    {
        // The alias is emitted verbatim as the method name, so a keyword is as fatal as a space.
        Assert.Equal(
            CodeGenDiagnosticIds.InvalidClrName,
            ErrorId($":- clr_module('M').\n:- clr_export(p/1, det, [out(v, atom)], '{alias}').")
        );
    }

    [Fact]
    public void UnderscoredNamesStillMapToIdentifiers()
    {
        var contract = ReadValid(":- clr_module('M').\n:- clr_export('_private_pred'/1, nondet, [out('_v_1', atom)]).");

        Assert.Equal("_private_pred", contract.Exports[0].PredicateName);
    }

    [Fact]
    public void AMultiExportWithNoOutputsIsRejected()
    {
        // The facade contract defines no signature for this shape.
        Assert.Equal(
            CodeGenDiagnosticIds.MultiExportNeedsOutput,
            ErrorId(":- clr_module('M').\n:- clr_export(p/1, multi, [in(v, atom)]).")
        );
    }

    [Fact]
    public void ANondetExportWithNoOutputsIsAccepted()
    {
        // Its facade streams a Unit per solution, per the facade determinism table.
        var contract = ReadValid(":- clr_module('M').\n:- clr_export(p/1, nondet, [in(v, atom)]).");

        Assert.Empty(contract.Exports[0].Outputs);
    }

    [Fact]
    public void ReaderDiagnosticsSurfaceFromTheContractItself()
    {
        var result = Read(":- clr_module('M')\n:- clr_export(p/1, det, [out(v, atom)]).");

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, d => d.Id == DiagnosticIds.MissingEndToken);
    }
}
