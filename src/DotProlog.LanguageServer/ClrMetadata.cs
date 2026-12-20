using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using DotProlog.CodeGen.CSharp;

namespace DotProlog.LanguageServer;

// Read signatures without loading the assembly, resolving arbitrary dependencies or running attributes.
internal static class ClrMetadata
{
    internal sealed record Method(string Type, string Name, string[] Signature, MethodDefinitionHandle Handle, string? Reason)
    {
        internal string Identity => $"{Type}.{Name}({string.Join(',', Signature.SkipLast(1))})";
    }

    internal sealed record Index(string Assembly, string Identity, HashSet<string> Types, List<Method> Methods);

    internal static Index Read(PEReader pe, CancellationToken token)
    {
        var reader = pe.GetMetadataReader();
        var assembly = reader.GetAssemblyDefinition();
        var result = new Index(
            reader.GetString(assembly.Name),
            assembly.GetAssemblyName().FullName,
            new(StringComparer.Ordinal),
            []
        );
        foreach (var handle in reader.TypeDefinitions)
        {
            token.ThrowIfCancellationRequested();
            var type = reader.GetTypeDefinition(handle);
            if (
                (type.Attributes & TypeAttributes.VisibilityMask) != TypeAttributes.Public
                || (type.Attributes & TypeAttributes.Interface) != 0
                || type.GetGenericParameters().Count != 0
                || type.Namespace.IsNil
            )
                continue;
            var name = reader.GetString(type.Namespace) + "." + reader.GetString(type.Name);
            if (name.Length > 1024 || !SyntaxFacts.IsDottedIdentifierSequence(name))
                continue;
            result.Types.Add(name);
            foreach (var methodHandle in type.GetMethods())
            {
                var method = reader.GetMethodDefinition(methodHandle);
                var flags = method.Attributes;
                if (
                    (flags & MethodAttributes.MemberAccessMask) != MethodAttributes.Public
                    || (flags & MethodAttributes.Static) == 0
                    || (flags & MethodAttributes.SpecialName) != 0
                )
                    continue;
                var member = reader.GetString(method.Name);
                if (member.Length > 512 || (!SyntaxFacts.IsIdentifier(member) && !SyntaxFacts.IsKeyword(member)))
                    continue;
                var signature = reader.GetBlobReader(method.Signature);
                var header = signature.ReadSignatureHeader();
                if (header.IsGeneric || header.CallingConvention != SignatureCallingConvention.Default || header.IsInstance)
                    continue;
                var count = signature.ReadCompressedInteger();
                if (count is < 0 or > 254)
                    continue;
                var types = new string[count + 1];
                types[count] = ReadType(reader, ref signature, 0);
                for (var i = 0; i < count && types[count].Length > 0; i++)
                {
                    types[i] = ReadType(reader, ref signature, 0);
                    if (types[i].Length == 0)
                        break;
                }
                if (types.Any(string.IsNullOrEmpty) || signature.RemainingBytes != 0 || types.Sum(t => (long)t.Length) > 8192)
                    continue;
                string? reason = null;
                if (
                    (flags & (MethodAttributes.Abstract | MethodAttributes.PinvokeImpl)) != 0
                    || HasAttribute(
                        reader,
                        method.GetCustomAttributes(),
                        "System.Runtime.InteropServices.UnmanagedCallersOnlyAttribute"
                    )
                )
                    reason = "Requires an ordinary managed method";
                foreach (var parameterHandle in method.GetParameters())
                {
                    var p = reader.GetParameter(parameterHandle);
                    if (
                        (p.Attributes & ParameterAttributes.Optional) != 0
                        || HasAttribute(
                            reader,
                            p.GetCustomAttributes(),
                            "System.ParamArrayAttribute",
                            "System.Runtime.CompilerServices.ParamCollectionAttribute"
                        )
                    )
                        reason = "Optional and params parameters are unsupported";
                }
                result.Methods.Add(new Method(name, member, types, methodHandle, reason));
            }
        }
        return result;
    }

    private static bool HasAttribute(
        MetadataReader reader,
        CustomAttributeHandleCollection attributes,
        params ReadOnlySpan<string> names
    )
    {
        foreach (var attribute in attributes)
        {
            var ctor = reader.GetCustomAttribute(attribute).Constructor;
            var type = ctor.Kind switch
            {
                HandleKind.MemberReference => reader.GetMemberReference((MemberReferenceHandle)ctor).Parent,
                HandleKind.MethodDefinition => reader.GetMethodDefinition((MethodDefinitionHandle)ctor).GetDeclaringType(),
                _ => default(EntityHandle),
            };
            if (names.Contains(Name(reader, type)))
                return true;
        }
        return false;
    }

    private static string Name(MetadataReader reader, EntityHandle handle)
    {
        if (handle.IsNil)
            return "";
        if (handle.Kind == HandleKind.TypeReference)
        {
            var t = reader.GetTypeReference((TypeReferenceHandle)handle);
            if (t.ResolutionScope.Kind != HandleKind.TypeReference)
                return reader.GetString(t.Namespace) + "." + reader.GetString(t.Name);
        }
        if (handle.Kind == HandleKind.TypeDefinition)
        {
            var t = reader.GetTypeDefinition((TypeDefinitionHandle)handle);
            if (!t.IsNested)
                return reader.GetString(t.Namespace) + "." + reader.GetString(t.Name);
        }
        return "";
    }

    // Decode only the finite shape grammar. An unknown encoding invalidates the entire method.
    private static string ReadType(MetadataReader reader, ref BlobReader blob, int depth)
    {
        if (depth > 8)
            return "";
        var code = blob.ReadSignatureTypeCode();
        if (
            code
            is SignatureTypeCode.Boolean
                or SignatureTypeCode.Byte
                or SignatureTypeCode.SByte
                or SignatureTypeCode.Int16
                or SignatureTypeCode.UInt16
                or SignatureTypeCode.Int32
                or SignatureTypeCode.UInt32
                or SignatureTypeCode.Int64
                or SignatureTypeCode.UInt64
                or SignatureTypeCode.Single
                or SignatureTypeCode.Double
                or SignatureTypeCode.String
        )
            return "System." + code;
        if (code == SignatureTypeCode.TypeHandle)
            return Name(reader, blob.ReadTypeHandle());
        if (code == SignatureTypeCode.SZArray)
        {
            var element = ReadType(reader, ref blob, depth + 1);
            return element.Length == 0 ? "" : element + "[]";
        }
        if (
            code == SignatureTypeCode.GenericTypeInstance
            && blob.ReadSignatureTypeCode() == SignatureTypeCode.TypeHandle
            && Name(reader, blob.ReadTypeHandle()) == "System.Collections.Generic.IReadOnlyList`1"
            && blob.ReadCompressedInteger() == 1
        )
        {
            var element = ReadType(reader, ref blob, depth + 1);
            return element.Length == 0 ? "" : ClrSelection.ListPrefix + element + "]";
        }
        return "";
    }
}
