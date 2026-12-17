namespace DotProlog.Compiler.Tests;

/// <summary>
/// A path is spelled as the file system spells it before it is used to tell one source file from
/// another. On a volume that does not tell letter cases apart, <c>Foo.pl</c> and <c>foo.pl</c> are
/// one file; on one that does, they are two. A symbolic link is the file it leads to.
/// </summary>
public sealed class SourcePathTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("dotprolog-paths-").FullName;

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void AnExistingFileIsSpelledAsItsDirectoryListsIt()
    {
        File.WriteAllText(Path.Combine(_directory, "Mixed.pl"), string.Empty);

        var spelled = SourcePath.Canonical(Path.Combine(_directory, "mixed.pl"));

        Assert.Equal(CompiledSourceOrderTests.VolumeIgnoresCase(_directory) ? "Mixed.pl" : "mixed.pl", Path.GetFileName(spelled));
    }

    [Fact]
    public void HiddenDirectoriesAndFilesParticipateInCaseLookup()
    {
        var directory = Directory.CreateDirectory(Path.Combine(_directory, ".Library"));
        var file = Path.Combine(directory.FullName, ".Rules.pl");
        File.WriteAllText(file, string.Empty);
        if (OperatingSystem.IsWindows())
        {
            directory.Attributes |= FileAttributes.Hidden;
            File.SetAttributes(file, File.GetAttributes(file) | FileAttributes.Hidden);
        }

        var requested = Path.Combine(".library", ".rules.pl");
        var expected = CompiledSourceOrderTests.VolumeIgnoresCase(_directory) ? Path.Combine(".Library", ".Rules.pl") : requested;
        var actual = SourcePath.Canonical(Path.Combine(_directory, requested));
        Assert.Equal(Path.Combine(SourcePath.Canonical(_directory), expected), actual);
    }

    // A directory is spelled the same way, so a file reached under either spelling of a directory
    // of its path is still the same file.
    [Fact]
    public void AnExistingDirectoryIsSpelledAsItsParentListsIt()
    {
        Directory.CreateDirectory(Path.Combine(_directory, "Lib"));

        var spelled = SourcePath.Canonical(Path.Combine(_directory, "lib", "absent.pl"));

        Assert.Equal(
            CompiledSourceOrderTests.VolumeIgnoresCase(_directory) ? "Lib" : "lib",
            Path.GetFileName(Path.GetDirectoryName(spelled))
        );
        Assert.Equal("absent.pl", Path.GetFileName(spelled));
    }

    [Fact]
    public void ThePartOfAPathThatDoesNotExistKeepsTheSpellingItWasGiven()
    {
        var spelled = SourcePath.Canonical(Path.Combine(_directory, "Absent.pl"));

        Assert.Equal("Absent.pl", Path.GetFileName(spelled));
        Assert.Equal(SourcePath.Canonical(_directory), Path.GetDirectoryName(spelled));
    }

    [Fact]
    public void ARelativePathIsMadeFull()
    {
        var spelled = SourcePath.Canonical(Path.Combine(_directory, "Absent.pl"));

        Assert.True(Path.IsPathFullyQualified(spelled));
        Assert.Equal(SourcePath.Canonical(Path.Combine(_directory, "Absent.pl")), spelled);
    }

    [Fact]
    public void ANameThatIsNoPathIsReturnedAsItWasGiven()
    {
        const string invalid = "no\0path";

        Assert.Equal(invalid, SourcePath.Canonical(invalid));
    }

    [Fact]
    public void TwoSpellingsOfOneFileAreOneNameWhereTheVolumeAllowsBoth()
    {
        Assert.SkipUnless(
            CompiledSourceOrderTests.VolumeIgnoresCase(_directory),
            "This volume tells letter cases apart, so the two spellings are two files."
        );
        File.WriteAllText(Path.Combine(_directory, "Mixed.pl"), string.Empty);

        Assert.Equal(
            SourcePath.Canonical(Path.Combine(_directory, "Mixed.pl")),
            SourcePath.Canonical(Path.Combine(_directory, "MIXED.pl"))
        );
    }

    [Fact]
    public void TwoFilesThatDifferOnlyInCaseStayTwoNames()
    {
        Assert.SkipWhen(
            CompiledSourceOrderTests.VolumeIgnoresCase(_directory),
            "This volume does not tell letter cases apart, so the second file cannot exist beside the first."
        );
        File.WriteAllText(Path.Combine(_directory, "Case.pl"), string.Empty);
        File.WriteAllText(Path.Combine(_directory, "case.pl"), string.Empty);

        Assert.NotEqual(
            SourcePath.Canonical(Path.Combine(_directory, "Case.pl")),
            SourcePath.Canonical(Path.Combine(_directory, "case.pl"))
        );
    }

    [Fact]
    public void APathThroughADirectoryThatIsASymbolicLinkIsTheFileItLeadsTo()
    {
        SkipWithoutSymbolicLinks();
        Directory.CreateDirectory(Path.Combine(_directory, "real"));
        File.WriteAllText(Path.Combine(_directory, "real", "file.pl"), string.Empty);
        File.CreateSymbolicLink(Path.Combine(_directory, "link"), Path.Combine(_directory, "real"));

        var throughLink = SourcePath.Canonical(Path.Combine(_directory, "link", "file.pl"));

        Assert.Equal(SourcePath.Canonical(Path.Combine(_directory, "real", "file.pl")), throughLink);
        Assert.Equal(Path.Combine("real", "file.pl"), Path.GetRelativePath(SourcePath.Canonical(_directory), throughLink));
    }

    [Fact]
    public void AFileThatIsASymbolicLinkIsTheFileItLeadsTo()
    {
        SkipWithoutSymbolicLinks();
        File.WriteAllText(Path.Combine(_directory, "target.pl"), string.Empty);
        File.CreateSymbolicLink(Path.Combine(_directory, "link.pl"), Path.Combine(_directory, "target.pl"));

        Assert.Equal(
            SourcePath.Canonical(Path.Combine(_directory, "target.pl")),
            SourcePath.Canonical(Path.Combine(_directory, "link.pl"))
        );
    }

    // Each of the two directories is a link to the other. The name is still settled.
    [Fact]
    public void ARingOfSymbolicLinksDoesNotKeepThePathFromBeingSettled()
    {
        SkipWithoutSymbolicLinks();
        File.CreateSymbolicLink(Path.Combine(_directory, "first"), Path.Combine(_directory, "second"));
        File.CreateSymbolicLink(Path.Combine(_directory, "second"), Path.Combine(_directory, "first"));

        var spelled = SourcePath.Canonical(Path.Combine(_directory, "first", "file.pl"));

        Assert.Equal("file.pl", Path.GetFileName(spelled));
    }

    [Fact]
    public void ASetOfSourceFilesHoldsAFileOnceHoweverItIsNamed()
    {
        SkipWithoutSymbolicLinks();
        Directory.CreateDirectory(Path.Combine(_directory, "real"));
        File.WriteAllText(Path.Combine(_directory, "real", "file.pl"), string.Empty);
        File.CreateSymbolicLink(Path.Combine(_directory, "link"), Path.Combine(_directory, "real"));
        SourceFileSet files = new();

        var link = new SourceFile(Path.Combine(_directory, "link", "file.pl"));
        var target = new SourceFile(Path.Combine(_directory, "real", "file.pl"));
        Assert.True(files.Add(link));
        Assert.True(files.Contains(target));
        Assert.False(files.Add(target));
        Assert.True(files.Remove(link));
        Assert.False(files.Contains(target));
    }

    private static void SkipWithoutSymbolicLinks() =>
        Assert.SkipWhen(
            OperatingSystem.IsWindows(),
            "Creating a symbolic link needs a privilege Windows does not grant by default."
        );
}
