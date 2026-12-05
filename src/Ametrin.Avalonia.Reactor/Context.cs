namespace Ametrin.Avalonia.Reactor;

// Identifies a value that Provide passes down the tree. Without a default, reading it outside a provider throws.
public sealed class Context<T>
{
    public Context() { }

    public Context(T defaultValue)
    {
        Default = defaultValue;
        HasDefault = true;
    }

    public T Default { get; } = default!;
    public bool HasDefault { get; }
}

public sealed class ProviderElement : ComposedElement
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
