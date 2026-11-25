using DotProlog.Runtime;

namespace DotProlog.Compiler;

/// <summary>
/// The files compiling a Prolog program reads beyond its own sources, so that a build can treat
/// them as inputs.
/// </summary>
public static class PrologSourceDependencies
{
    /// <summary>
    /// Lists the files that compiling <paramref name="sources"/> reads besides the sources
    /// themselves: the targets of <c>include/1</c>, <c>ensure_loaded/1</c> and <c>use_module/1,2</c>,
    /// and the files behind the library aliases in <paramref name="libraryFiles"/>.
    /// </summary>
    /// <remarks>
    /// The sources are loaded into an engine of their own to find out. A project's source glob does
    /// not contain these files, so without them a build would not notice that one of them changed.
    /// </remarks>
    public static IReadOnlyList<string> FilesRead(
        IReadOnlyList<(string Name, string Text)> sources,
        PrologLanguageMode languageMode,
        PrologFlagOverrides flagOverrides,
        IReadOnlyDictionary<string, string>? libraryFiles = null
    )
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(flagOverrides);

        return CompiledProgramBuilder.FilesRead(sources, languageMode, flagOverrides, libraryFiles);
    }
}
