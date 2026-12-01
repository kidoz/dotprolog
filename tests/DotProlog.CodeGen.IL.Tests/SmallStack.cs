namespace DotProlog.CodeGen.IL.Tests;

/// <summary>Runs work on a thread with an explicitly sized stack.</summary>
/// <remarks>
/// A walk that recurses once per list link or body goal overflows a thread with far less stack
/// than the default, where the same walk might survive on the default one. A stack overflow
/// cannot be caught, so the test run ends; an ordinary exception is handed back to the calling
/// thread as the failure instead.
/// </remarks>
internal static class SmallStack
{
    /// <summary>The stack a new thread gets by default.</summary>
    internal const int DefaultBytes = 1024 * 1024;

    internal static T Run<T>(Func<T> action, int bytes = DefaultBytes)
    {
        T result = default!;
        Exception? failure = null;
        var worker = new Thread(
            () =>
            {
                try
                {
                    result = action();
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
            },
            bytes
        );

        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(60)), "The work did not finish on the thread.");
        Assert.Null(failure);
        return result;
    }
}
