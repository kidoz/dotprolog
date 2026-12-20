using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Candidate = DotProlog.Foreign.SourceGenerator.PrologForeignPredicateGenerator.Candidate;

namespace DotProlog.Foreign.SourceGenerator;

internal sealed class ImportBinding(string name, string target, ImportShape[] signature)
{
    private const string Marker = "DotProlog.Generated.ClrImportAttribute";

    private static readonly DiagnosticDescriptor MissingType = new(
        "DPL4005",
        "CLR import type not found",
        "Cannot bind {0}: no globally visible referenced type '{1}'. Check the project reference and CLR namespace.",
        "DotProlog.Foreign",
        DiagnosticSeverity.Error,
        true
    );

    private static readonly DiagnosticDescriptor InvalidMethod = new(
        "DPL4006",
        "CLR import signature mismatch",
        "Cannot bind {0}: expected a public static method '{1}'. Check the name and exact parameter and return types.",
        "DotProlog.Foreign",
        DiagnosticSeverity.Error,
        true
    );

    private static readonly DiagnosticDescriptor Ambiguous = new(
        "DPL4007",
        "Ambiguous CLR import",
        "Cannot bind {0}: '{1}' is ambiguous or shadowed ({2}). Use a uniquely named wrapper.",
        "DotProlog.Foreign",
        DiagnosticSeverity.Error,
        true
    );

    private static readonly DiagnosticDescriptor InvalidRecord = new(
        "DPL4008",
        "Invalid CLR record mapping",
        "Cannot bind {0}: {1}",
        "DotProlog.Foreign",
        DiagnosticSeverity.Error,
        true
    );

    // Exports already have a generated facade. Validate the referenced types without
    // registering any predicates or assuming the project also declares imports.
    internal static void CheckExports(SourceProductionContext context, Compilation compilation)
    {
        var marker = compilation.Assembly.GetTypeByMetadataName("DotProlog.Generated.ClrExportRecordAttribute");
        if (marker is null)
            return;

        foreach (var attribute in compilation.Assembly.GetAttributes())
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (!SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, marker))
                continue;
            var args = attribute.ConstructorArguments;
            if (
                args.Length != 7
                || args[0].Value is not string indicator
                || args[1].Value is not bool construct
                || args[2].Value is not string descriptor
                || args[3].Value is not string path
                || args[4].Value is not int offset
                || offset < 0
                || args[5].Value is not int line
                || line < 1
                || args[6].Value is not int column
                || column < 1
                || attribute.ApplicationSyntaxReference is not { } source
                || ImportShape.Parse(descriptor) is not { } shape
            )
                continue;

            var model = compilation.GetSemanticModel(source.SyntaxTree);
            foreach (var record in shape.Records())
            {
                // A facade constructs output records and reads input properties.
                var error = record.Bind(model, source.Span.Start, 0, input: construct);
                if (error is null)
                    continue;
                var start = new LinePosition(line - 1, column - 1);
                var location = Location.Create(path, new TextSpan(offset, 0), new LinePositionSpan(start, start));
                context.ReportDiagnostic(Diagnostic.Create(InvalidRecord, location, indicator, error));
                break;
            }
        }
    }

    internal static Candidate[] Read(Compilation compilation, CancellationToken token)
    {
        var marker = compilation.Assembly.GetTypeByMetadataName(Marker);
        if (marker is null)
            return [];

        List<Candidate> imports = [];
        SemanticModel? model = null;
        foreach (var attribute in compilation.Assembly.GetAttributes())
        {
            token.ThrowIfCancellationRequested();
            if (!SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, marker))
                continue;
            var args = attribute.ConstructorArguments;
            if (
                args.Length != 8
                || args[0].Value is not string type
                || args[1].Value is not string method
                || args[2].Value is not string predicate
                || args[3].Value is not string types
                || args[4].Value is not string path
                || args[5].Value is not int offset
                || args[6].Value is not int line
                || args[7].Value is not int column
                || offset < 0
                || line < 1
                || column < 1
            )
                continue;

            var start = new LinePosition(line - 1, column - 1);
            var location = Location.Create(path, new TextSpan(offset, 0), new LinePositionSpan(start, start));
            var tokens = types.Split(',');
            var signature = new ImportShape[tokens.Length];
            for (var i = 0; i < tokens.Length; i++)
            {
                if (ImportShape.Parse(tokens[i]) is not { } shape)
                {
                    signature = [];
                    break;
                }
                signature[i] = shape;
            }
            if (signature.Length is < 1 or > 255)
                continue;
            var source = attribute.ApplicationSyntaxReference!;
            if (model?.SyntaxTree != source.SyntaxTree)
                model = compilation.GetSemanticModel(source.SyntaxTree);
            var diagnostic = Resolve(
                model,
                source.Span.Start,
                type,
                method,
                predicate,
                signature,
                location,
                attribute.NamedArguments.FirstOrDefault(pair => pair.Key == "AssemblyName").Value.Value as string,
                out var target
            );
            imports.Add(
                new Candidate(
                    predicate,
                    "",
                    "det",
                    signature.Length,
                    target,
                    location,
                    diagnostic,
                    new ImportBinding(predicate, target, signature)
                )
            );
        }
        return imports.ToArray();
    }

    private static Diagnostic? Resolve(
        SemanticModel model,
        int position,
        string type,
        string method,
        string predicate,
        ImportShape[] signature,
        Location location,
        string? assemblyName,
        out string target
    )
    {
        var compilation = model.Compilation;
        target = string.Empty;
        var indicator = predicate + "/" + signature.Length.ToString(CultureInfo.InvariantCulture);
        var matches = compilation
            .GetTypesByMetadataName(type)
            .Where(symbol =>
                symbol.DeclaredAccessibility == Accessibility.Public
                && symbol.TypeKind is TypeKind.Class or TypeKind.Struct
                && !symbol.IsGenericType
                && symbol.ContainingType is null
                && IsGlobalReference(compilation, symbol.ContainingAssembly)
            )
            .ToArray();
        if (matches.Length == 0)
            return Diagnostic.Create(MissingType, location, indicator, type);

        var provider = matches[0];
        if (matches.Length != 1 || !SymbolEqualityComparer.Default.Equals(compilation.GetTypeByMetadataName(type), provider))
        {
            var identities = matches
                .Select(symbol => symbol.ContainingAssembly.Identity.ToString())
                .OrderBy(id => id, StringComparer.Ordinal);
            return Diagnostic.Create(Ambiguous, location, indicator, type, string.Join(", ", identities));
        }

        if (assemblyName is not null && !string.Equals(provider.ContainingAssembly.Name, assemblyName, StringComparison.Ordinal))
            return Diagnostic.Create(MissingType, location, indicator, type + " in " + assemblyName);

        var converter = 0;
        for (var i = 0; i < signature.Length; i++)
        {
            foreach (var record in signature[i].Records())
            {
                var error = record.Bind(model, position, converter++, input: i < signature.Length - 1);
                if (error is not null)
                    return Diagnostic.Create(InvalidRecord, location, indicator, error);
            }
        }

        var overloads = provider.GetMembers(method).OfType<IMethodSymbol>().Where(m => Matches(m, signature)).ToArray();
        if (overloads.Length > 1)
            return Diagnostic.Create(
                Ambiguous,
                location,
                indicator,
                type + "." + method,
                provider.ContainingAssembly.Identity.ToString()
            );
        if (overloads.Length == 0)
        {
            var expected =
                signature[signature.Length - 1].ClrType()
                + " "
                + type
                + "."
                + method
                + "("
                + string.Join(", ", signature.Take(signature.Length - 1).Select(value => value.ClrType()))
                + ")";
            return Diagnostic.Create(InvalidMethod, location, indicator, expected);
        }

        target = provider.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + ".@" + method;
        // OverloadResolutionPriority can make C# prefer a widening overload over an exact match.
        // Check the invocation in the consumer's own compilation before emitting it.
        var arguments = signature.Take(signature.Length - 1).Select(t => "default(" + t.ClrType() + ")");
        var call = SyntaxFactory.ParseExpression(target + "(" + string.Join(", ", arguments) + ")");
        var selected = model.GetSpeculativeSymbolInfo(position, call, SpeculativeBindingOption.BindAsExpression).Symbol;
        if (!SymbolEqualityComparer.Default.Equals(selected, overloads[0]))
            return Diagnostic.Create(Ambiguous, location, indicator, target, provider.ContainingAssembly.Identity.ToString());
        return null;
    }

    internal static bool IsGlobalReference(Compilation compilation, IAssemblySymbol assembly)
    {
        var reference = compilation.GetMetadataReference(assembly);
        return reference is not null
            && (reference.Properties.Aliases.IsDefaultOrEmpty || reference.Properties.Aliases.Contains("global"));
    }

    private static bool Matches(IMethodSymbol method, ImportShape[] signature)
    {
        if (
            method.DeclaredAccessibility != Accessibility.Public
            || !method.IsStatic
            || method.MethodKind != MethodKind.Ordinary
            || method.IsAbstract
            || method.IsExtern
            || method.IsGenericMethod
            || method.IsVararg
            || method
                .GetAttributes()
                .Any(attribute =>
                    attribute.AttributeClass?.ToDisplayString() == "System.Runtime.InteropServices.UnmanagedCallersOnlyAttribute"
                )
            || method.RefKind != RefKind.None
            || method.Parameters.Length != signature.Length - 1
            || !signature[signature.Length - 1].Matches(method.ReturnType)
        )
            return false;
        foreach (var parameter in method.Parameters)
        {
            if (
                parameter.IsOptional
                || parameter.IsParams
                || parameter.RefKind != RefKind.None
                || !signature[parameter.Ordinal].Matches(parameter.Type)
            )
                return false;
        }
        return true;
    }

    internal void AppendAdapter(StringBuilder text)
    {
        var count = signature.Length - 1;
        text.Append("            (")
            .Append(SymbolDisplay.FormatLiteral(name, true))
            .Append(", ")
            .Append(signature.Length.ToString(CultureInfo.InvariantCulture))
            .AppendLine(", static machine =>");
        text.AppendLine("            {");
        foreach (var record in signature.SelectMany(shape => shape.Records()))
            record.AppendConverter(text);
        text.AppendLine("                var context = new global::DotProlog.Runtime.ClrImportContext(machine);");
        for (var i = 0; i < count; i++)
        {
            var index = i.ToString(CultureInfo.InvariantCulture);
            // Declaring the exact type matters when the provider overloads on T[] and IReadOnlyList<T>.
            var value = signature[i].Read("context", $"machine.Argument({index})");
            text.Append("                ")
                .Append(signature[i].ClrType())
                .Append(" arg")
                .Append(index)
                .Append(" = ")
                .Append(value)
                .AppendLine(";");
        }

        text.Append("                ").Append(signature[count].ClrType(result: true)).AppendLine(" result;");
        text.AppendLine("                try");
        text.AppendLine("                {");
        text.Append("                    result = ").Append(target).Append("(");
        text.Append(string.Join(", ", Enumerable.Range(0, count).Select(i => "arg" + i.ToString(CultureInfo.InvariantCulture))));
        text.AppendLine(");");
        text.AppendLine("                }");
        text.AppendLine(
            "                catch (global::System.Exception error) when (global::DotProlog.Runtime.ClrImportContext.IsProviderError(error))"
        );
        text.AppendLine("                {");
        text.AppendLine("                    throw global::DotProlog.Runtime.PrologErrors.System(machine);");
        text.AppendLine("                }");
        text.Append("                return machine.Unify(machine.Argument(")
            .Append(count.ToString(CultureInfo.InvariantCulture))
            .Append("), ")
            .Append(signature[count].Write("context", "result"))
            .AppendLine(");");
        text.AppendLine("            }),");
    }
}
