using System.ComponentModel;
using Avalonia.Controls;

namespace Ametrin.Avalonia.Reactor;

// Passed to Render. Being a ref struct, it cannot be captured by lambdas, stored or used after an await, so hooks can only run during render. Custom hooks are extension members on Use.
public readonly ref struct Use
{
    private readonly ReactorComponent component;

    internal Use(ReactorComponent component) => this.component = component;

    // Local state is a signal this component watches. To update only children, hold a signal without watching it (for example with Memo) and let the children watch it.
    public Signal<T> State<T>(T initial) => component.State(initial);

    public Signal<T> State<T>(Func<T> initial) => component.State(initial);

    // Recomputes when a dependency changes. Without dependencies the value is computed once.
    public T Memo<T>(Func<T> factory, params ReadOnlySpan<object?> dependencies) => component.Memo(factory, dependencies);

    public void OnMount(Func<Action?> effect) => component.Effect(effect, [], everyRender: false);

    public void OnMount(Action effect) => OnMount(Wrap(effect));

    public void OnRender(Func<Action?> effect) => component.Effect(effect, [], everyRender: true);

    public void OnRender(Action effect) => OnRender(Wrap(effect));

    // Also runs after the first render.
    public void OnChange(Func<Action?> effect, object? dependency, params ReadOnlySpan<object?> dependencies) => component.Effect(effect, [dependency, .. dependencies], everyRender: false);

    public void OnChange(Action effect, object? dependency, params ReadOnlySpan<object?> dependencies) => OnChange(Wrap(effect), dependency, dependencies);

    // Not a hook, so it may be called conditionally. The component renders again when the provided value changes.
    public T Context<T>(Context<T> context) => component.ReadContext(context);

    public ControlRef<T> Ref<T>() where T : Control => Memo(static () => new ControlRef<T>());

    // Stable delegates that always call the latest closure, so props holding them keep comparing equal.
    public Action Callback(Action callback)
    {
        var hook = component.Callback(callback);
        return hook.Stable ??= () => hook.Latest();
    }

    public Action<T> Callback<T>(Action<T> callback)
    {
        var hook = component.Callback(callback);
        return hook.Stable ??= arg => hook.Latest(arg);
    }

    public Func<TResult> Callback<TResult>(Func<TResult> callback)
    {
        var hook = component.Callback(callback);
        return hook.Stable ??= () => hook.Latest();
    }

    public Func<T, TResult> Callback<T, TResult>(Func<T, TResult> callback)
    {
        var hook = component.Callback(callback);
        return hook.Stable ??= arg => hook.Latest(arg);
    }

    // Renders again whenever the source changes.
    public T Watch<T>(IReadOnlySignal<T> signal) => component.Watch(signal);

    // Holds initial until the source pushes its first value.
    public T Watch<T>(IObservable<T> source, T initial)
    {
        var signal = Memo(() => new Signal<T>(initial), source);
        OnChange(() => source.Subscribe(new ActionObserver<T>(signal.Set)).Dispose, source);
        return Watch(signal);
    }

    public TValue Watch<TSource, TValue>(TSource source, Func<TSource, TValue> select) where TSource : INotifyPropertyChanged
    {
        var latestSelect = Callback(select);
        var signal = Memo(() => new Signal<TValue>(select(source)), source);
        OnChange(() =>
        {
            void OnChanged(object? sender, PropertyChangedEventArgs args) => signal.Value = latestSelect(source);
            source.PropertyChanged += OnChanged;
            // catches changes between render and subscribe
            signal.Value = latestSelect(source);
            return () => source.PropertyChanged -= OnChanged;
        }, source);
        return Watch(signal);
    }

    // Loads again when a dependency changes, without dependencies once. Superseded loads are cancelled.
    public AsyncState<T> Async<T>(Func<CancellationToken, Task<T>> load, params ReadOnlySpan<object?> dependencies)
    {
        var value = Memo(static () => new AsyncValue<T>());
        component.Effect(() =>
        {
            _ = value.Load(load);
            return value.Cancel;
        }, dependencies, everyRender: false);
        return Watch(value);
    }

    private static Func<Action?> Wrap(Action effect) => () =>
    {
        effect();
        return null;
    };
}
