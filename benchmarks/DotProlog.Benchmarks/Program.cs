using System.Reflection;
using BenchmarkDotNet.Running;

namespace DotProlog.Benchmarks;

/// <summary>Entry point for <c>dotnet run -c Release --project benchmarks/DotProlog.Benchmarks</c>.</summary>
internal static class Program
{
    internal static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "DotProlog.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not find the DotProlog repository root.");
    }

    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--profile-churn")
        {
            return RuntimeChurnProfile.Run(args.AsSpan(1));
        }

        if (args.Length > 0 && args[0] == "--measure-startup")
        {
            return StartupBenchmarks.Measure(args.AsSpan(1));
        }

        if (args.Length > 0 && args[0] == "--profile-execution")
        {
            return CompilerExecutionProfile.Run(args.AsSpan(1));
        }

        if (args.Length == 1 && args[0] == "--measure-stream-reader")
        {
            StreamTermReaderBenchmarks.Measure();
            return 0;
        }

        if (args.Length == 1 && args[0] == "--measure-reload-indexes")
        {
            ReloadBenchmarks.MeasureIndexes();
            return 0;
        }

        if (args.Length == 1 && args[0] == "--measure-consult")
        {
            ConsultProfile.Run();
            return 0;
        }

        if (args.Length == 1 && args[0] == "--measure-reload-gc")
        {
            ConsultProfile.MeasureReloadGc();
            return 0;
        }

        if (args.Length == 1 && args[0] == "--measure-reader-chains")
        {
            ReaderBenchmarks.MeasureChains();
            return 0;
        }

        if (args.Length == 1 && args[0] == "--measure-query-setup")
        {
            QueryBindingBenchmarks.MeasureSetup();
            return 0;
        }

        if (args.Length == 1 && args[0] == "--compiler-metrics")
        {
            CompilerArtifactMetrics.Write();
            return 0;
        }

        if (args.Length > 0 && args[0] == "--aot-linq")
        {
            return AotLinqComparison.Run(args.AsSpan(1));
        }

        BenchmarkSwitcher.FromAssembly(Assembly.GetExecutingAssembly()).Run(args);
        return 0;
    }
}
