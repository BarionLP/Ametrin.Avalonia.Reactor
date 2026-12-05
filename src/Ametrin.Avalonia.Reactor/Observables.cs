using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Avalonia;
using Avalonia.Controls;

namespace Ametrin.Avalonia.Reactor;

// Equal when wrapping the same observable, so re-rendering with the same source keeps the subscription.
internal abstract class BoundValue
{
    protected abstract object Source { get; }
    public abstract IDisposable Subscribe(Control control, AvaloniaProperty property);

    public override bool Equals(object? obj) => obj is BoundValue other && ReferenceEquals(Source, other.Source);
    public override int GetHashCode() => RuntimeHelpers.GetHashCode(Source);
}

internal sealed class BoundValue<T>(IObservable<T> source) : BoundValue
{
    protected override object Source => source;
    public override IDisposable Subscribe(Control control, AvaloniaProperty property) => new PropertySubscription<T>(control, property, source);
}

internal sealed class PropertySubscription<T> : IObserver<T>, IDisposable
{
    private readonly Control control;
    private readonly AvaloniaProperty property;
    private readonly IDisposable subscription;
    private bool disposed;

    public PropertySubscription(Control control, AvaloniaProperty property, IObservable<T> source)
    {
        this.control = control;
        this.property = property;
        subscription = source.Subscribe(this);
    }

    public void OnNext(T value)
    {
        if (control.Dispatcher.CheckAccess()) Set(value);
        else control.Dispatcher.Post(() => Set(value));
    }

    public void OnError(Exception error) => ExceptionDispatchInfo.Throw(error);
    public void OnCompleted() { }

    public void Dispose()
    {
        disposed = true;
        subscription.Dispose();
    }

    private void Set(T value)
    {
        if (!disposed) control.SetValue(property, value);
    }
}

internal sealed class ActionObserver<T>(Action<T> onNext) : IObserver<T>
{
    public void OnNext(T value) => onNext(value);
    public void OnError(Exception error) => ExceptionDispatchInfo.Throw(error);
    public void OnCompleted() { }
}

internal abstract class ChildSource
{
    public abstract object Items { get; }
    public abstract List<Element> Elements();
}

// Caches the element of each key, so a collection change only renders the new items and the reconciler skips the rest.
internal sealed class ChildSource<TItem>(IEnumerable<TItem> items, Func<TItem, object> key, Func<TItem, Element> render) : ChildSource
{
    private Dictionary<object, Element> cache = [];
    private Dictionary<object, Element> spare = [];

    public override object Items => items;

    public override List<Element> Elements()
    {
        var elements = new List<Element>(cache.Count);
        foreach (var item in items)
        {
            var itemKey = (item is null ? null : key(item)) ?? throw new InvalidOperationException("For does not support null items or keys");
            if (!cache.TryGetValue(itemKey, out var element)) element = render(item).WithKey(itemKey);
            spare[itemKey] = element;
            elements.Add(element);
        }
        (cache, spare) = (spare, cache);
        spare.Clear();
        return elements;
    }
}
