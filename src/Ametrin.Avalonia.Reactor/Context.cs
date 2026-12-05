namespace Ametrin.Avalonia.Reactor;

// Identifies a value that Provide passes down the tree. Components below read it with use.Context, the default applies without a provider.
public sealed class Context<T>(T defaultValue)
{
    public T Default { get; } = defaultValue;
}

public sealed class ProviderElement : Element
{
    internal ProviderElement(object context, object? value, Element child)
    {
        Context = context;
        Value = value;
        Child = child;
    }

    internal object Context { get; }
    internal object? Value { get; }
    internal Element Child { get; }
}
