using System.Diagnostics.CodeAnalysis;

namespace Ametrin.Avalonia.Reactor;

public abstract class ReactorComponent
{
    private readonly List<object> hooks = [];
    private Node? node;
    private int hookIndex;

    protected abstract Element Render(Use use);

    internal Signal<T> State<T>(Func<T> initial)
    {
        if (!NextHook(out StateHook<T>? hook)) hook = AddHook(new StateHook<T>(new Signal<T>(initial())));
        Watch(hook.Signal);
        return hook.Signal;
    }

    internal Signal<T> State<T>(T initial)
    {
        if (!NextHook(out StateHook<T>? hook)) hook = AddHook(new StateHook<T>(new Signal<T>(initial)));
        Watch(hook.Signal);
        return hook.Signal;
    }

    internal T Memo<T>(Func<T> factory, ReadOnlySpan<object?> dependencies)
    {
        if (!NextHook(out MemoHook<T>? hook)) return AddHook(new MemoHook<T>(factory(), dependencies.ToArray())).Value;
        if (!Same(hook.Dependencies, dependencies))
        {
            hook.Value = factory();
            hook.Dependencies = dependencies.ToArray();
        }
        return hook.Value;
    }

    // everyRender ignores the dependencies, otherwise the effect only runs again when they change
    internal void Effect(Func<Action?> effect, ReadOnlySpan<object?> dependencies, bool everyRender)
    {
        if (!NextHook(out EffectHook? hook)) hook = AddHook(new EffectHook());
        else if (!everyRender && Same(hook.Dependencies, dependencies)) return;
        hook.Dependencies = dependencies.ToArray();
        node!.Root.QueueEffect(hook, effect);
    }

    // Renders read the signal directly, the subscription only schedules a render when the value moved on.
    internal T Watch<T>(IReadOnlySignal<T> signal)
    {
        var value = signal.Value;
        if (!NextHook(out WatchHook<T>? hook)) hook = AddHook(new WatchHook<T>(this));
        hook.Rendered = value;
        Effect(() => signal.Subscribe(hook).Dispose, [signal], everyRender: false);
        return value;
    }

    internal CallbackHook<TDelegate> Callback<TDelegate>(TDelegate latest) where TDelegate : Delegate
    {
        if (!NextHook(out CallbackHook<TDelegate>? hook)) hook = AddHook(new CallbackHook<TDelegate>());
        hook.Latest = latest;
        return hook;
    }

    internal T ReadContext<T>(Context<T> context)
    {
        for (var current = node!.Parent; current is not null; current = current.Parent)
        {
            if (current.Element is not ProviderElement provider || provider.Context != context) continue;
            (current.Consumers ??= []).Add(node);
            return (T)provider.Value!;
        }
        return context.HasDefault ? context.Default : throw new InvalidOperationException($"{GetType().Name} reads a {typeof(T).Name} context that is not provided");
    }

    internal virtual void SetProps(object? props) { }

    internal void Attach(Node owner, object? props)
    {
        node = owner;
        SetProps(props);
    }

    internal Element RunRender(bool resetOnHookMismatch)
    {
        try
        {
            return RenderWithHooks();
        }
        catch (HookOrderException) when (resetOnHookMismatch)
        {
            Unmount();
            hooks.Clear();
            return RenderWithHooks();
        }
    }

    internal void Unmount()
    {
        foreach (var hook in hooks)
        {
            if (hook is not EffectHook effect) continue;
            var cleanup = effect.Cleanup;
            effect.Pending = null;
            effect.Cleanup = null;
            cleanup?.Invoke();
        }
    }

    // A render that threw must not run the effects it queued before failing.
    internal void DiscardPendingEffects()
    {
        foreach (var hook in hooks)
            if (hook is EffectHook effect) effect.Pending = null;
    }

    internal void Invalidate()
    {
        if (node is { Unmounted: false }) node.Root.Invalidate(node);
    }

    internal void Dispatch(Action action)
    {
        if (node is null || node.Root.Dispatcher.CheckAccess()) action();
        else node.Root.Dispatcher.Post(action);
    }

    private Element RenderWithHooks()
    {
        hookIndex = 0;
        var element = Render(new Use(this));
        if (hookIndex != hooks.Count) throw new HookOrderException(GetType());
        return element;
    }

    private static bool Same(object?[] previous, ReadOnlySpan<object?> next) => previous.AsSpan().SequenceEqual(next, EqualityComparer<object?>.Default);

    private bool NextHook<THook>([NotNullWhen(true)] out THook? hook) where THook : class
    {
        if (hookIndex == hooks.Count)
        {
            hook = null;
            return false;
        }
        hook = hooks[hookIndex++] as THook ?? throw new HookOrderException(GetType());
        return true;
    }

    private THook AddHook<THook>(THook hook) where THook : class
    {
        hooks.Add(hook);
        hookIndex++;
        return hook;
    }
}

public abstract class ReactorComponent<TProps> : ReactorComponent
{
    public TProps Props { get; private set; } = default!;

    internal override void SetProps(object? props) => Props = (TProps)props!;
}

internal sealed class HookOrderException(Type component) : InvalidOperationException($"Hooks in {component.Name} must be called in the same order on every render");

internal sealed class StateHook<T>(Signal<T> signal)
{
    public Signal<T> Signal { get; } = signal;
}

internal sealed class WatchHook<T>(ReactorComponent owner) : IObserver<T>
{
    public T Rendered { get; set; } = default!;

    public void OnNext(T value)
    {
        if (!EqualityComparer<T>.Default.Equals(value, Rendered)) owner.Dispatch(owner.Invalidate);
    }

    public void OnError(Exception error) => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
    public void OnCompleted() { }
}

internal sealed class CallbackHook<TDelegate> where TDelegate : Delegate
{
    public TDelegate Latest { get; set; } = default!;
    public TDelegate? Stable { get; set; }
}

internal sealed class MemoHook<T>(T value, object?[] dependencies)
{
    public T Value { get; set; } = value;
    public object?[] Dependencies { get; set; } = dependencies;
}

internal sealed class EffectHook
{
    public object?[] Dependencies { get; set; } = [];
    public Func<Action?>? Pending { get; set; }
    public Action? Cleanup { get; set; }
}
