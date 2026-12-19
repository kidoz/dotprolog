using DotProlog.Runtime;

namespace DotProlog.CodeGen.CSharp.Tests;

internal static class RepositoryContract
{
    // Repository fixtures keep their mapping files beside the contract and its matching .pl file.
    internal static ContractReadResult Read(string path)
    {
        var files = Directory.EnumerateFiles(Path.GetDirectoryName(path)!, "*.dplmap");
        var mappings = SharedRecordMappings.Read([.. files.Select(file => (file, File.ReadAllText(file)))]);
        return ContractReader.Read(File.ReadAllText(path), "Corpus", path, PrologLanguageMode.Modern, mappings);
    }
}
