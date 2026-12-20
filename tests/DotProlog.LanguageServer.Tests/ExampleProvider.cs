namespace DotProlog.LanguageServer.Tests;

// Inspection must never invoke any of these methods.
public static class ExampleProvider
{
    public static decimal Total(int price) => throw new InvalidOperationException();

    public static decimal Total(long price) => throw new InvalidOperationException();

    public static decimal Total(ref int price) => throw new InvalidOperationException();

    public static decimal Total<T>(T price) => throw new InvalidOperationException();
}
