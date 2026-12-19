using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DotProlog.Foreign.SourceGenerator;

/// <summary>A positional mapping between a compound term and a referenced class.</summary>
internal sealed class ImportRecord(string typeName, string functor, (string Property, ImportShape Type)[] fields)
{
    internal (string Property, ImportShape Type)[] Fields => fields;
    internal INamedTypeSymbol? Symbol { get; private set; }
    internal string ClrType => Symbol!.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    internal string Converter { get; private set; } = "";
    private bool _input;

    internal string? Bind(SemanticModel model, int position, int index, bool input)
    {
        var compilation = model.Compilation;
        var type = compilation.GetTypeByMetadataName(typeName);
        if (
            type
                is not {
                    TypeKind: TypeKind.Class,
                    DeclaredAccessibility: Accessibility.Public,
                    IsGenericType: false,
                    IsStatic: false,
                    ContainingType: null,
                    SpecialType: SpecialType.None
                }
            || !ImportBinding.IsGlobalReference(compilation, type.ContainingAssembly)
        )
            return $"Expected one visible, public, non-generic top-level class '{typeName}' in a referenced assembly.";

        Symbol = type;
        Converter = "ConvertRecord" + index.ToString(CultureInfo.InvariantCulture);
        _input = input;
        foreach (var (property, shape) in fields)
        {
            var members = type.GetMembers(property);
            if (
                members.Length != 1
                || members[0]
                    is not IPropertySymbol
                    {
                        IsStatic: false,
                        IsIndexer: false,
                        RefKind: RefKind.None,
                        GetMethod.DeclaredAccessibility: Accessibility.Public
                    } member
                || !shape.Matches(member.Type)
            )
                return $"Expected public readable instance property '{typeName}.{property}' of type '{shape.ClrType()}'.";
        }
        if (!input)
            return null;

        var arguments = fields.Select(f => "default(" + f.Type.ClrType() + ")");
        var creation = SyntaxFactory.ParseExpression($"new {ClrType}({string.Join(", ", arguments)})");
        var selected = model.GetSpeculativeSymbolInfo(position, creation, SpeculativeBindingOption.BindAsExpression).Symbol;
        if (
            type.IsAbstract
            || selected
                is not IMethodSymbol { MethodKind: MethodKind.Constructor, DeclaredAccessibility: Accessibility.Public } ctor
            || !SymbolEqualityComparer.Default.Equals(type, ctor.ContainingType)
            || ctor.IsVararg
            || ctor.Parameters.Length != fields.Length
            || ctor.Parameters.Any(p =>
                p.IsOptional || p.IsParams || p.RefKind != RefKind.None || !fields[p.Ordinal].Type.Matches(p.Type)
            )
        )
            return $"Expected an exact public constructor '{typeName}({string.Join(", ", fields.Select(f => f.Type.ClrType()))})' in field order.";

        if (
            !ctor.GetAttributes()
                .Any(a => a.AttributeClass?.ToDisplayString() == "System.Diagnostics.CodeAnalysis.SetsRequiredMembersAttribute")
        )
        {
            for (var current = type; current is not null; current = current.BaseType)
                if (current.GetMembers().Any(m => m is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true }))
                    return $"The constructor for '{typeName}' must initialize all required members.";
        }
        return null;
    }

    internal void AppendConverter(StringBuilder text)
    {
        const string cell = "global::DotProlog.Runtime.Cell";
        const string context = "global::DotProlog.Runtime.ClrImportContext";
        var label = SymbolDisplay.FormatLiteral(functor, quote: true);
        var count = fields.Length.ToString(CultureInfo.InvariantCulture);
        var names = Enumerable.Range(0, fields.Length).Select(i => "field" + i.ToString(CultureInfo.InvariantCulture)).ToArray();
        // Keep conversion outside provider catches so machine errors retain their Prolog terms.
        if (_input)
        {
            text.AppendLine($"                static {ClrType} {Converter}({context} ctx, {cell} term)");
            text.AppendLine("                {");
            text.AppendLine($"                    global::System.Span<{cell}> parts = stackalloc {cell}[{count}];");
            text.AppendLine($"                    ctx.ReadRecord(term, {label}, parts);");
            for (var i = 0; i < fields.Length; i++)
            {
                var shape = fields[i].Type;
                var read = shape.Read("ctx", "parts[" + i.ToString(CultureInfo.InvariantCulture) + "]");
                text.AppendLine($"                    {shape.ClrType()} {names[i]} = {read};");
            }
            text.AppendLine($"                    try {{ return new {ClrType}({string.Join(", ", names)}); }}");
        }
        else
        {
            text.AppendLine($"                static {cell} {Converter}({context} ctx, {ClrType}? value)");
            text.AppendLine("                {");
            text.AppendLine("                    if (value is null) throw ctx.ProviderError();");
            for (var i = 0; i < fields.Length; i++)
                text.AppendLine($"                    {fields[i].Type.ClrType(result: true)} {names[i]};");
            text.AppendLine("                    try");
            text.AppendLine("                    {");
            for (var i = 0; i < fields.Length; i++)
                text.AppendLine($"                        {names[i]} = value.@{fields[i].Property};");
            text.AppendLine("                    }");
        }
        text.AppendLine($"                    catch (global::System.Exception error) when ({context}.IsProviderError(error))");
        text.AppendLine("                    {");
        text.AppendLine("                        throw ctx.ProviderError();");
        text.AppendLine("                    }");
        if (!_input)
        {
            var values = fields.Select((f, i) => f.Type.Write("ctx", names[i]));
            text.AppendLine($"                    return ctx.WriteRecord({label}, [{string.Join(", ", values)}]);");
        }
        text.AppendLine("                }");
    }
}
