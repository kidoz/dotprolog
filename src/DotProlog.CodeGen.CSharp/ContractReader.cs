using DotProlog.Runtime;
using DotProlog.Syntax;

namespace DotProlog.CodeGen.CSharp;

/// <summary>
/// Reads a <c>.dpli</c> contract, which declares the .NET surface of a Prolog module.
/// </summary>
/// <remarks>
/// The contract is written in Prolog syntax so the existing reader parses it and there is no second
/// grammar to maintain. It is a separate file from the <c>.pl</c> so the Prolog source stays plain
/// ISO and loadable by other systems — the same split as DotPython's <c>.pyi</c> beside its <c>.py</c>.
/// <code>
/// :- clr_module('Pricing').
/// :- clr_namespace('Contoso.Pricing').
/// :- clr_export(discount/3, det, [in(price, float), in(percent, integer), out(result, float)]).
/// </code>
/// </remarks>
public static class ContractReader
{
    /// <summary>Reads a contract from source text.</summary>
    /// <param name="text">The contract's contents.</param>
    /// <param name="defaultNamespace">Namespace used when the contract does not declare one.</param>
    /// <param name="fileName">File name used in diagnostics, when known.</param>
    public static ContractReadResult Read(string text, string defaultNamespace, string? fileName = null) =>
        Read(text, defaultNamespace, fileName, PrologLanguageMode.Modern);

    /// <summary>Reads a contract and checks whether its declarations are available in the target language mode.</summary>
    public static ContractReadResult Read(
        string text,
        string defaultNamespace,
        string? fileName,
        PrologLanguageMode languageMode
    ) => Read(text, defaultNamespace, fileName, languageMode, null);

    /// <summary>Reads a contract with the shared record mappings from the current project.</summary>
    public static ContractReadResult Read(
        string text,
        string defaultNamespace,
        string? fileName,
        PrologLanguageMode languageMode,
        SharedRecordMappings? sharedMappings
    )
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(defaultNamespace);

        if (sharedMappings is { Success: false })
            return new ContractReadResult(null, sharedMappings.Diagnostics);
        if (languageMode == PrologLanguageMode.StrictIso && sharedMappings is { Count: > 0 })
            return new ContractReadResult(
                null,
                [
                    new Diagnostic(
                        CodeGenDiagnosticIds.InvalidMappingFile,
                        DiagnosticSeverity.Error,
                        "Shared record mappings require Modern mode.",
                        SourceSpan.None,
                        fileName
                    ),
                ]
            );

        return ReadParsed(
            TermReader.ReadProgram(text, fileName),
            defaultNamespace,
            fileName,
            languageMode,
            sharedMappings,
            out _
        );
    }

    internal static ContractReadResult ReadParsed(
        ParseResult parsed,
        string defaultNamespace,
        string? fileName,
        PrologLanguageMode languageMode,
        SharedRecordMappings? sharedMappings,
        out IReadOnlyDictionary<string, ImportType>? localRecords,
        Action<ImportType, string, IReadOnlyList<SourceSpan>>? recordFields = null
    )
    {
        localRecords = null;
        List<Diagnostic> diagnostics = [.. parsed.Diagnostics];

        if (!parsed.Success)
        {
            return new ContractReadResult(null, diagnostics);
        }

        string? typeName = null;
        string? declaredNamespace = null;
        List<ContractExport> exports = [];
        List<ContractImport> imports = [];
        var mappings = new ContractMappingReader(diagnostics, fileName, sharedMappings, recordFields);
        if (
            languageMode == PrologLanguageMode.Modern
            && (!mappings.Collect(parsed.Clauses, fileName, sharedFile: false) || !mappings.ResolveDeclarations())
        )
            return new ContractReadResult(null, diagnostics);

        localRecords = mappings.Resolved;
        foreach (var clause in parsed.Clauses)
        {
            if (clause is not CompoundTerm { Name: ":-", Arity: 1 } directive)
            {
                Report(
                    diagnostics,
                    CodeGenDiagnosticIds.UnknownDirective,
                    "A contract holds directives only.",
                    clause.Span,
                    fileName
                );
                continue;
            }

            switch (directive.Arguments[0])
            {
                case CompoundTerm { Name: "clr_module", Arity: 1 } module when module.Arguments[0] is AtomTerm name:
                    if (!SyntaxFacts.IsIdentifier(name.Name))
                    {
                        Report(
                            diagnostics,
                            CodeGenDiagnosticIds.InvalidModuleTypeName,
                            $"'{name.Name}' is not a valid C# identifier, so it cannot name the generated type.",
                            module.Span,
                            fileName
                        );
                    }

                    typeName = name.Name;
                    break;

                case CompoundTerm { Name: "clr_namespace", Arity: 1 } space when space.Arguments[0] is AtomTerm name:
                    if (!SyntaxFacts.IsDottedIdentifierSequence(name.Name))
                    {
                        Report(
                            diagnostics,
                            CodeGenDiagnosticIds.InvalidNamespace,
                            $"'{name.Name}' is not a dot-separated sequence of C# identifiers, so it cannot name the namespace.",
                            space.Span,
                            fileName
                        );
                    }

                    declaredNamespace = name.Name;
                    break;

                case CompoundTerm { Name: "clr_record" } declaration:
                    if (languageMode == PrologLanguageMode.StrictIso)
                        Report(
                            diagnostics,
                            CodeGenDiagnosticIds.InvalidRecordDeclaration,
                            "Named record mappings require Modern mode.",
                            declaration.Span,
                            fileName
                        );
                    break;

                case CompoundTerm { Name: "clr_import" } import:
                    if (languageMode == PrologLanguageMode.StrictIso)
                    {
                        Report(
                            diagnostics,
                            CodeGenDiagnosticIds.ImportInStrictIso,
                            "CLR imports require Modern mode.",
                            import.Span,
                            fileName
                        );
                    }
                    else if (ReadImport(import, diagnostics, fileName, mappings) is { } binding)
                    {
                        imports.Add(binding);
                    }
                    break;

                case CompoundTerm { Name: "clr_export", Arity: 3 or 4 } export:
                {
                    var read = ReadExport(export, diagnostics, fileName, languageMode, mappings);
                    if (read is not null)
                    {
                        exports.Add(read);
                    }

                    break;
                }

                default:
                    Report(
                        diagnostics,
                        CodeGenDiagnosticIds.UnknownDirective,
                        "Expected clr_module/1, clr_namespace/1, clr_record/4, clr_export/3-4, or clr_import/4.",
                        directive.Span,
                        fileName
                    );
                    break;
            }
        }

        if (typeName is null)
        {
            Report(
                diagnostics,
                CodeGenDiagnosticIds.MissingModuleDeclaration,
                "The contract must declare its CLR type name with clr_module/1.",
                SourceSpan.None,
                fileName
            );

            return new ContractReadResult(null, diagnostics);
        }

        RejectClashingSignatures(typeName, exports, diagnostics, fileName);

        var contract = new ModuleContract(typeName, declaredNamespace ?? defaultNamespace, exports) { Imports = imports };
        return new ContractReadResult(
            diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error) ? null : contract,
            diagnostics
        );
    }

    /// <summary>Rejects emitted methods, fields, result types, and parameters that collide after normalization.</summary>
    /// <remarks>
    /// A predicate exported in more than one mode gets one method per mode, and overloading sorts most
    /// of them out. Two modes with the same input types do clash, though — <c>append(+,-,+)</c> and
    /// <c>append(-,+,+)</c> both take two lists — and the fix is to name one of them with
    /// <c>clr_export/4</c>. Catching it here makes that a contract error rather than a compile error
    /// in code the author never wrote.
    /// </remarks>
    private static void RejectClashingSignatures(
        string typeName,
        List<ContractExport> exports,
        List<Diagnostic> diagnostics,
        string? fileName
    )
    {
        HashSet<string> methods = new(StringComparer.Ordinal) { "Create()", "Dispose()" };
        HashSet<string> resultTypes = new(StringComparer.Ordinal);
        HashSet<string> fields = new(StringComparer.Ordinal);
        HashSet<(string Name, int Arity)> predicates = [];

        // Everything the facade class holds that is not a method. A clr_export/4 name is emitted
        // verbatim, and C# also rejects a member named like its own class.
        HashSet<string> nonMethods = new(StringComparer.Ordinal)
        {
            FacadeGenerator.CompiledModuleTypeName,
            "_host",
            "_ownedEngine",
            typeName + "Module",
        };
        nonMethods.UnionWith(exports.Select(export => $"_{SyntaxFacts.Camel(export.PredicateName)}{export.Arity}"));

        foreach (var export in exports)
        {
            if (predicates.Add((export.PredicateName, export.Arity)))
            {
                var field = $"_{SyntaxFacts.Camel(export.PredicateName)}{export.Arity}";
                if (!fields.Add(field))
                {
                    Report(
                        diagnostics,
                        CodeGenDiagnosticIds.EmittedNameCollision,
                        $"Predicate {export.PredicateName}/{export.Arity} would generate the backing field {field}, which another predicate already generates.",
                        SourceSpan.None,
                        fileName
                    );
                }
            }

            var methodName = export.ClrName ?? SyntaxFacts.Pascal(export.PredicateName);
            var emittedName = export.Determinism == Determinism.Semidet && export.Outputs.Any() ? $"Try{methodName}" : methodName;
            if (nonMethods.Contains(emittedName))
            {
                Report(
                    diagnostics,
                    CodeGenDiagnosticIds.EmittedNameCollision,
                    $"{export.PredicateName}/{export.Arity} would generate the method {emittedName}, which collides with a field, the compiled program, "
                        + "or the name of the generated class. Rename it with clr_export/4, or the module with clr_module/1.",
                    SourceSpan.None,
                    fileName
                );
            }

            var parameterTypes = export.Inputs.Select(input => input.Type.ClrTypeName).ToList();
            if (export.IsStreaming)
            {
                parameterTypes.Add("global::System.Threading.CancellationToken");
            }

            var signature = $"{emittedName}({string.Join(",", parameterTypes)})";
            if (!methods.Add(signature))
            {
                Report(
                    diagnostics,
                    CodeGenDiagnosticIds.DuplicateMethodSignature,
                    $"{export.PredicateName}/{export.Arity} would generate the method {signature}, which collides with another generated member. "
                        + "Give one of them a name with clr_export/4.",
                    SourceSpan.None,
                    fileName
                );
            }

            RejectParameterCollisions(export, diagnostics, fileName);

            ContractArgument[] outputs = [.. export.Outputs];
            if (outputs.Length <= 1)
            {
                continue;
            }

            var resultType = $"{methodName}Result";
            if (!resultTypes.Add(resultType))
            {
                Report(
                    diagnostics,
                    CodeGenDiagnosticIds.EmittedNameCollision,
                    $"More than one export would generate the result type {resultType}. Give one of them a name with clr_export/4.",
                    SourceSpan.None,
                    fileName
                );
            }

            HashSet<string> members = new(StringComparer.Ordinal);
            foreach (var output in outputs)
            {
                var member = SyntaxFacts.Pascal(output.Name);
                if (member == resultType || !members.Add(member))
                {
                    Report(
                        diagnostics,
                        CodeGenDiagnosticIds.EmittedNameCollision,
                        $"Output {output.Name} would generate the result member {member}, which collides with its result type or another member.",
                        SourceSpan.None,
                        fileName
                    );
                }

                if (SyntaxFacts.IsRecordMember(member))
                {
                    Report(
                        diagnostics,
                        CodeGenDiagnosticIds.EmittedNameCollision,
                        $"Output {output.Name} would generate the result member {member}, which collides with a member every record has. Give the output another name.",
                        SourceSpan.None,
                        fileName
                    );
                }
            }
        }
    }

    private static void RejectParameterCollisions(ContractExport export, List<Diagnostic> diagnostics, string? fileName)
    {
        HashSet<string> parameters = new(StringComparer.Ordinal);
        foreach (var input in export.Inputs)
        {
            RejectParameterCollision(input.Name, SyntaxFacts.Camel(input.Name), parameters, diagnostics, fileName);
        }

        if (export.IsStreaming)
        {
            RejectParameterCollision("cancellationToken", "cancellationToken", parameters, diagnostics, fileName);
        }

        if (export.Determinism == Determinism.Semidet && export.Outputs.Any())
        {
            ContractArgument[] outputs = [.. export.Outputs];
            var name = outputs.Length > 1 ? "result" : SyntaxFacts.Camel(outputs[0].Name);
            RejectParameterCollision(name, name, parameters, diagnostics, fileName);
        }
    }

    private static void RejectParameterCollision(
        string sourceName,
        string emittedName,
        HashSet<string> parameters,
        List<Diagnostic> diagnostics,
        string? fileName
    )
    {
        if (parameters.Add(emittedName))
        {
            return;
        }

        Report(
            diagnostics,
            CodeGenDiagnosticIds.EmittedNameCollision,
            $"Argument {sourceName} would generate the parameter {emittedName}, which collides with another generated parameter.",
            SourceSpan.None,
            fileName
        );
    }

    private static ContractImport? ReadImport(
        CompoundTerm import,
        List<Diagnostic> diagnostics,
        string? fileName,
        ContractMappingReader mappings
    )
    {
        ContractImport? Invalid(string message, SyntaxTerm term)
        {
            Report(diagnostics, CodeGenDiagnosticIds.InvalidImport, message, term.Span, fileName);
            return null;
        }

        if (
            import.Arguments is not [AtomTerm type, AtomTerm method, var indicator, var modes]
            || !type.Name.Contains('.')
            || !SyntaxFacts.IsDottedIdentifierSequence(type.Name)
            || !(SyntaxFacts.IsIdentifier(method.Name) || SyntaxFacts.IsKeyword(method.Name))
        )
        {
            return Invalid("Expected clr_import('Namespace.Type', 'Method', Name/Arity, Modes).", import);
        }

        if (
            indicator is not CompoundTerm { Name: "/", Arguments: [AtomTerm name, IntegerTerm { Value: >= 1 and <= 255 } arity] }
            || name.Name.Length == 0
            || name.Name.StartsWith('$')
            || name.Name.Contains(':')
            || name.Name.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029')
        )
        {
            return Invalid("Expected an unqualified predicate name with arity 1 through 255.", indicator);
        }

        List<ImportType> signature = [];
        while (modes is CompoundTerm { Name: ".", Arguments: [var head, var tail] })
        {
            var direction = signature.Count == arity.Value - 1 ? "out" : "in";
            if (
                signature.Count >= arity.Value
                || head is not CompoundTerm { Arguments: [var typeTerm] } mode
                || mode.Name != direction
            )
            {
                return Invalid("Use zero or more in(Type) arguments and one final out(Type) matching the predicate arity.", head);
            }

            var kind = mappings.Read(typeTerm, 0, CodeGenDiagnosticIds.InvalidImport);
            if (kind is null)
                return null;
            signature.Add(kind);
            modes = tail;
        }

        if (modes is not AtomTerm { Name: "[]" } || signature.Count != arity.Value)
        {
            return Invalid("Expected a proper list of modes matching the predicate arity.", import.Arguments[3]);
        }

        return new ContractImport(type.Name, method.Name, name.Name, signature, import.Span) { MethodSpan = method.Span };
    }

    private static ContractExport? ReadExport(
        CompoundTerm export,
        List<Diagnostic> diagnostics,
        string? fileName,
        PrologLanguageMode languageMode,
        ContractMappingReader mappings
    )
    {
        if (
            export.Arguments[0] is not CompoundTerm { Name: "/", Arity: 2 } indicator
            || indicator.Arguments[0] is not AtomTerm name
            || indicator.Arguments[1] is not IntegerTerm arity
        )
        {
            Report(diagnostics, CodeGenDiagnosticIds.InvalidPredicateIndicator, "Expected Name/Arity.", export.Span, fileName);
            return null;
        }

        if (!SyntaxFacts.MapsToIdentifier(name.Name))
        {
            Report(
                diagnostics,
                CodeGenDiagnosticIds.NameDoesNotMapToIdentifier,
                $"'{name.Name}' does not map to a C# identifier; only letters, digits, and underscores do.",
                indicator.Span,
                fileName
            );

            return null;
        }

        if (export.Arguments[1] is not AtomTerm determinismTerm || !TryReadDeterminism(determinismTerm.Name, out var determinism))
        {
            Report(
                diagnostics,
                CodeGenDiagnosticIds.UnknownDeterminism,
                "Expected det, semidet, multi, or nondet.",
                export.Arguments[1].Span,
                fileName
            );

            return null;
        }

        List<ContractArgument> arguments = [];
        var list = export.Arguments[2];

        while (list is CompoundTerm { Name: ".", Arity: 2 } pair)
        {
            var argument = ReadArgument(pair.Arguments[0], diagnostics, fileName, languageMode, mappings);
            if (argument is null)
            {
                return null;
            }

            arguments.Add(argument);
            list = pair.Arguments[1];
        }

        if (list is not AtomTerm { Name: "[]" })
        {
            Report(
                diagnostics,
                CodeGenDiagnosticIds.InvalidArgument,
                "Expected a list of argument specifications.",
                list.Span,
                fileName
            );
            return null;
        }

        if (arguments.Count != arity.Value)
        {
            Report(
                diagnostics,
                CodeGenDiagnosticIds.ArityMismatch,
                $"{name.Name}/{arity.Value} was given {arguments.Count} argument specifications.",
                export.Span,
                fileName
            );

            return null;
        }

        if (determinism == Determinism.Det && arguments.TrueForAll(argument => argument.Mode == ArgumentMode.In))
        {
            Report(
                diagnostics,
                CodeGenDiagnosticIds.DeterministicExportNeedsOutput,
                $"{name.Name}/{arity.Value} is det with no outputs; declare it semidet instead.",
                export.Span,
                fileName
            );

            return null;
        }

        // The facade contract defines no signature for multi with no outputs; nondet with none streams units.
        if (determinism == Determinism.Multi && arguments.TrueForAll(argument => argument.Mode == ArgumentMode.In))
        {
            Report(
                diagnostics,
                CodeGenDiagnosticIds.MultiExportNeedsOutput,
                $"{name.Name}/{arity.Value} is multi with no outputs; declare it nondet or semidet instead.",
                export.Span,
                fileName
            );

            return null;
        }

        string? clrName = null;
        if (export.Arity == 4)
        {
            if (export.Arguments[3] is not AtomTerm alias)
            {
                Report(
                    diagnostics,
                    CodeGenDiagnosticIds.InvalidClrName,
                    "The fourth argument of clr_export/4 must be an atom naming the generated method.",
                    export.Arguments[3].Span,
                    fileName
                );

                return null;
            }

            // The alias is emitted verbatim as the method name, so it has to be legal as written.
            if (!SyntaxFacts.IsIdentifier(alias.Name))
            {
                Report(
                    diagnostics,
                    CodeGenDiagnosticIds.InvalidClrName,
                    $"'{alias.Name}' is not a valid C# identifier, so it cannot name the generated method.",
                    export.Arguments[3].Span,
                    fileName
                );

                return null;
            }

            clrName = alias.Name;
        }

        return new ContractExport(name.Name, (int)arity.Value, determinism, arguments, clrName);
    }

    private static ContractArgument? ReadArgument(
        SyntaxTerm term,
        List<Diagnostic> diagnostics,
        string? fileName,
        PrologLanguageMode languageMode,
        ContractMappingReader mappings
    )
    {
        if (
            term is not CompoundTerm { Arity: 2 } specification
            || specification.Name is not ("in" or "out")
            || specification.Arguments[0] is not AtomTerm name
        )
        {
            Report(
                diagnostics,
                CodeGenDiagnosticIds.InvalidArgument,
                "Expected in(Name, Type) or out(Name, Type).",
                term.Span,
                fileName
            );
            return null;
        }

        if (!SyntaxFacts.MapsToIdentifier(name.Name))
        {
            Report(
                diagnostics,
                CodeGenDiagnosticIds.NameDoesNotMapToIdentifier,
                $"'{name.Name}' does not map to a C# identifier; only letters, digits, and underscores do.",
                name.Span,
                fileName
            );

            return null;
        }

        var type = ReadType(specification.Arguments[1], diagnostics, fileName, languageMode, mappings);
        if (type is null)
        {
            return null;
        }

        return new ContractArgument(specification.Name == "in" ? ArgumentMode.In : ArgumentMode.Out, name.Name, type);
    }

    private static ContractType? ReadType(
        SyntaxTerm term,
        List<Diagnostic> diagnostics,
        string? fileName,
        PrologLanguageMode languageMode,
        ContractMappingReader mappings,
        int depth = 0
    )
    {
        switch (term)
        {
            case AtomTerm
            {
                Name: "guid"
                    or "date_only"
                    or "time_only"
                    or "date_time_offset"
                    or "time_span"
                    or "sbyte"
                    or "byte"
                    or "int16"
                    or "uint16"
                    or "uint32"
                    or "uint64"
                    or "single"
                    or "decimal"
            } when languageMode == PrologLanguageMode.Modern:
            case CompoundTerm { Name: "record" } when languageMode == PrologLanguageMode.Modern:
                var mapping = mappings.Read(term, depth, CodeGenDiagnosticIds.UnknownType);
                return mapping is null ? null : ContractType.FromMapping(mapping, term.Span);

            case AtomTerm { Name: "string" } when languageMode == PrologLanguageMode.Modern:
                return new ContractType(ContractTypeKind.String);

            case AtomTerm { Name: "atom" }:
                return new ContractType(ContractTypeKind.Atom);

            case AtomTerm { Name: "integer" }:
                return new ContractType(ContractTypeKind.Integer);

            case AtomTerm { Name: "float" }:
                return new ContractType(ContractTypeKind.Float);

            case AtomTerm { Name: "term" }:
                return new ContractType(ContractTypeKind.Term);

            case CompoundTerm { Name: "list", Arity: 1 } list:
            {
                var element = ReadType(list.Arguments[0], diagnostics, fileName, languageMode, mappings, depth + 1);
                return element is null ? null : new ContractType(ContractTypeKind.List, element);
            }

            default:
                Report(
                    diagnostics,
                    CodeGenDiagnosticIds.UnknownType,
                    languageMode == PrologLanguageMode.Modern
                        ? "Expected atom, string, a numeric, GUID or date/time type, term, list(Type), record(Name), or record(Type, Functor, Fields)."
                        : "Expected atom, integer, float, term, or list(Type).",
                    term.Span,
                    fileName
                );

                return null;
        }
    }

    private static bool TryReadDeterminism(string name, out Determinism determinism)
    {
        switch (name)
        {
            case "det":
                determinism = Determinism.Det;
                return true;
            case "semidet":
                determinism = Determinism.Semidet;
                return true;
            case "multi":
                determinism = Determinism.Multi;
                return true;
            case "nondet":
                determinism = Determinism.Nondet;
                return true;
            default:
                determinism = default;
                return false;
        }
    }

    private static void Report(List<Diagnostic> diagnostics, string id, string message, SourceSpan span, string? fileName) =>
        diagnostics.Add(new Diagnostic(id, DiagnosticSeverity.Error, message, span, fileName));
}
