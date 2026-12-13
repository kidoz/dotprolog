namespace DotProlog.Compiler;

internal sealed record CompiledModuleImport(string Name, int Arity, string From, bool IsoImport);
