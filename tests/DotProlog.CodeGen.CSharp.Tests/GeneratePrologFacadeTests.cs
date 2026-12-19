using DotProlog.Build.Tasks;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace DotProlog.CodeGen.CSharp.Tests;

/// <summary>
/// Runs the facade task in process, the way MSBuild does, and inspects what it logs and writes.
/// </summary>
public sealed class GeneratePrologFacadeTests
{
    private const string ForgedLine = "Program.cs(1,1): error CS0001: forged";

    [Theory]
    [InlineData("Demo;class Injected{}")]
    [InlineData("my-app")]
    [InlineData("Contoso.9rules")]
    [InlineData("Demo\n" + ForgedLine)]
    public void AnInvalidRootNamespaceIsReportedAgainstTheProjectFileAndWritesNothing(string rootNamespace)
    {
        using var project = new Project();
        project.Add("main.pl", ":- initialization(true).");
        var engine = new RecordingBuildEngine();

        Assert.False(project.Task(engine, rootNamespace).Execute());

        var error = Assert.Single(engine.Errors);
        Assert.Equal("DPL2012", error.Code);
        Assert.Equal(project.ProjectFile, error.File);
        Assert.Contains("RootNamespace", error.Message, StringComparison.Ordinal);
        Assert.Contains("Set RootNamespace", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(error.Message!, char.IsControl);
        Assert.Empty(Directory.Exists(project.Output) ? Directory.GetFiles(project.Output) : []);
    }

    [Theory]
    [InlineData("Demo;class Injected{}", "Demo;class Injected{}")]
    [InlineData("Demo\n" + ForgedLine, "Demo\\n" + ForgedLine)]
    public void AnInvalidRootNamespaceIsShownOnOneLine(string rootNamespace, string shown)
    {
        using var project = new Project();
        project.Add("main.pl", ":- initialization(true).");
        var engine = new RecordingBuildEngine();

        Assert.False(project.Task(engine, rootNamespace).Execute());

        Assert.Contains($"'{shown}'", Assert.Single(engine.Errors).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Contoso.class.Rules", "Contoso.@class.Rules")]
    [InlineData("class", "@class")]
    public void AKeywordSegmentOfTheRootNamespaceIsEscapedInAnApplicationEntryPoint(string rootNamespace, string emitted)
    {
        using var project = new Project();
        project.Add("main.pl", ":- initialization(true).");
        var engine = new RecordingBuildEngine();
        var task = project.Task(engine, rootNamespace);

        Assert.True(task.Execute(), string.Join("\n", engine.Errors.Select(error => error.Message)));

        var generated = Assert.Single(task.GeneratedFiles).ItemSpec;
        Assert.Equal(System.IO.Path.Combine(project.Output, "PrologProgram.g.cs"), generated);
        var source = File.ReadAllText(generated);
        Assert.Contains($"namespace {emitted};", source, StringComparison.Ordinal);
        Assert.NotNull(GeneratedFacadeTests.CompileGenerated(source).GetType($"{rootNamespace}.PrologProgram"));
    }

    [Theory]
    [InlineData("Contoso.class.Rules", "Contoso.@class.Rules")]
    [InlineData("class", "@class")]
    public void AKeywordSegmentOfTheRootNamespaceIsEscapedInAFacade(string rootNamespace, string emitted)
    {
        using var project = new Project();
        project.Add("rules.pl", "p(a).");
        project.Add("rules.dpli", ":- clr_module('Rules'). :- clr_export(p/1, semidet, [in(v, atom)]).");
        var engine = new RecordingBuildEngine();
        var task = project.Task(engine, rootNamespace, application: false);

        Assert.True(task.Execute(), string.Join("\n", engine.Errors.Select(error => error.Message)));

        var source = File.ReadAllText(Assert.Single(task.GeneratedFiles).ItemSpec);
        Assert.Contains($"namespace {emitted};", source, StringComparison.Ordinal);
        Assert.NotNull(GeneratedFacadeTests.CompileGenerated(source).GetType($"{rootNamespace}.RulesModule"));
    }

    [Fact]
    public void OneSharedFileSuppliesBothFacadesWithoutASeparateSourceOrModule()
    {
        using var project = new Project();
        project.Add("model.dplmap", ":- clr_record(item, 'Shop.Item', item, [field('Title', atom)]).");
        project.Add("a.pl", "first(item(apple)).");
        project.Add("a.dpli", ":- clr_module('First'). :- clr_export(first/1, det, [out(result, record(item))]).");
        project.Add("b.pl", "second(item(pear)).");
        project.Add("b.dpli", ":- clr_module('Second'). :- clr_export(second/1, det, [out(result, record(item))]).");
        var engine = new RecordingBuildEngine();
        var task = project.Task(engine, "Shop", application: false);
        Assert.True(task.Execute(), string.Join("\n", engine.Errors.Select(e => e.Message)));
        Assert.Equal(3, task.GeneratedFiles.Length);
        foreach (var name in new[] { "FirstModule.g.cs", "SecondModule.g.cs" })
            Assert.Contains(
                "new global::Shop.Item(",
                File.ReadAllText(Path.Combine(project.Output, name)),
                StringComparison.Ordinal
            );
    }

    [Fact]
    public void InvalidSharedMappingsAreReportedOnceBeforeGeneratingAnyFacade()
    {
        using var project = new Project();
        project.Add("bad.dplmap", "% header\n:- clr_record(item, 'Shop.Item', item, [field('Next', record(missing))]).");
        project.Add("a.pl", "a.");
        project.Add("b.pl", "b.");
        project.Add("a.dpli", ":- clr_module('First').");
        project.Add("b.dpli", ":- clr_module('Second').");
        var engine = new RecordingBuildEngine();
        var task = project.Task(engine, "Shop", application: false);
        Assert.False(task.Execute());
        Assert.Empty(task.GeneratedFiles);
        var error = Assert.Single(engine.Errors);
        Assert.Equal(project.FilePath("bad.dplmap"), error.File);
        Assert.Equal(2, error.LineNumber);
        Assert.Equal("DPL2021", error.Code);
    }

    [Fact]
    public void AContractDiagnosticCannotForgeAnotherBuildLine()
    {
        // The predicate name is a quoted atom written with the \n escape, so the atom itself holds
        // a line break, and the reader quotes the name in its message. Logged as is, the second
        // half would print as an error of its own.
        using var project = new Project();
        project.Add("rules.dpli", $":- clr_module('Rules').\n:- clr_export('forged\\n{ForgedLine}'/1, det, [out(v, atom)]).\n");
        project.Add("rules.pl", "p(a).");
        var engine = new RecordingBuildEngine();

        Assert.False(project.Task(engine, "Rules", application: false).Execute());

        var error = Assert.Single(engine.Errors);
        Assert.Equal("DPL2013", error.Code);
        Assert.Equal(project.FilePath("rules.dpli"), error.File);
        Assert.Equal(2, error.LineNumber);
        Assert.Contains($"'forged\\n{ForgedLine}'", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(error.Message!, char.IsControl);
    }

    private sealed class Project : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "dotprolog-facade-" + Guid.NewGuid().ToString("N"));

        internal Project()
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(ProjectFile, "<Project />");
        }

        internal string ProjectFile => Path.Combine(root, "Demo.dplproj");

        internal string Output => Path.Combine(root, "obj", "prolog");

        internal string FilePath(string name) => Path.Combine(root, name);

        internal void Add(string name, string text) => File.WriteAllText(FilePath(name), text);

        /// <summary>The task as the SDK invokes it, for an application or for a library.</summary>
        internal GeneratePrologFacade Task(IBuildEngine engine, string rootNamespace, bool application = true) =>
            new()
            {
                BuildEngine = engine,
                Sources = Items("*.pl"),
                Contracts = Items("*.dpli"),
                Mappings = Items("*.dplmap"),
                ProjectDirectory = root,
                OutputPath = Output,
                RootNamespace = rootNamespace,
                GenerateEntryPoint = application,
            };

        private TaskItem[] Items(string pattern) =>
            [.. Directory.GetFiles(root, pattern).Order(StringComparer.Ordinal).Select(path => new TaskItem(path))];

        public void Dispose()
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private sealed class RecordingBuildEngine : IBuildEngine
    {
        internal List<BuildErrorEventArgs> Errors { get; } = [];

        public bool BuildProjectFile(
            string projectFileName,
            string[] targetNames,
            System.Collections.IDictionary globalProperties,
            System.Collections.IDictionary targetOutputs
        ) => throw new NotSupportedException();

        public void LogCustomEvent(CustomBuildEventArgs e) { }

        public void LogErrorEvent(BuildErrorEventArgs e) => Errors.Add(e);

        public void LogMessageEvent(BuildMessageEventArgs e) { }

        public void LogWarningEvent(BuildWarningEventArgs e) =>
            throw new InvalidOperationException("No warning is expected here.");

        public bool ContinueOnError => false;

        public int LineNumberOfTaskNode => 0;

        public int ColumnNumberOfTaskNode => 0;

        public string ProjectFileOfTaskNode => string.Empty;
    }
}
