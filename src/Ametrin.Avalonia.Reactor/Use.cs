using System.ComponentModel;
using Avalonia.Controls;

namespace Ametrin.Avalonia.Reactor;

// Passed to Render. Being a ref struct, it cannot be captured by lambdas, stored or used after an await, so hooks can only run during render. Custom hooks are extension members on Use.
public readonly ref struct Use
{
    private readonly ReactorComponent component;

    internal Use(ReactorComponent component) => this.component = component;

    public StateHandle<T> State<T>(T initial) => component.State(initial);

    public T Memo<T>(Func<T> factory, params ReadOnlySpan<object?> dependencies) => component.Memo(factory, dependencies);

    // Not a hook, so it may be called conditionally. The component re-renders when the provided value changes.
    public T Context<T>(Context<T> context) => component.ReadContext(context);

    public ControlRef<T> Ref<T>() where T : Control => Memo(static () => new ControlRef<T>());

    public void Effect(Func<Action?> effect, params ReadOnlySpan<object?> dependencies) => component.Effect(effect, dependencies);

    public void Effect(Action effect, params ReadOnlySpan<object?> dependencies) => component.Effect(() =>
    {
        effect();
        return null;
    }, dependencies);

    // Holds initial until the source pushes its first value, which happens after the first render.
    public T Observable<T>(IObservable<T> source, T initial)
    {
        var (value, setValue) = State(initial);
        Effect(() => source.Subscribe(new ActionObserver<T>(setValue)).Dispose, source);
        return value;
    }

    public T Signal<T>(IReadOnlySignal<T> signal) => Observable(signal, signal.Value);

    public TValue Property<TSource, TValue>(TSource source, Func<TSource, TValue> select) where TSource : INotifyPropertyChanged
    {
        var value = select(source);
        var (_, setLatest) = State(value);
        Effect(() =>
        {
            void OnChanged(object? sender, PropertyChangedEventArgs args) => setLatest(select(source));
            source.PropertyChanged += OnChanged;
            // Resyncs after switching sources and catches changes between render and subscribe.
            setLatest(select(source));
            return () => source.PropertyChanged -= OnChanged;
        }, source);
        return value;
    }

    // Pending from the first render, so the initial value is never shown as loaded. Changing a dependency starts a new load and keeps the previous value until it finishes.
    public AsyncValue<T> Async<T>(Func<CancellationToken, Task<T>> load, T initial, params ReadOnlySpan<object?> dependencies)
    {
        var value = Memo(() =>
        {
            var created = new AsyncValue<T>(initial);
            created.MarkPending();
            return created;
        });
        Effect(() =>
        {
            _ = value.Load(load);
            return value.Cancel;
        }, dependencies);
        Observable(value, value.Value);
        Observable(value.IsPending, value.IsPending.Value);
        Observable(value.Error, value.Error.Value);
        return value;
    }
}

// Update applies the change to the latest value when it runs, so several updates before the next render build on each other.
public readonly struct StateHandle<T>(T value, Action<T> set, Action<Func<T, T>> update)
{
    public T Value { get; } = value;
    public Action<T> Set { get; } = set;
    public Action<Func<T, T>> Update { get; } = update;

    public void Deconstruct(out T value, out Action<T> set) => (value, set) = (Value, Set);

    public void Deconstruct(out T value, out Action<T> set, out Action<Func<T, T>> update) => (value, set, update) = (Value, Set, Update);
}
