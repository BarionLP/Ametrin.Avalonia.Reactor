using System.Diagnostics.CodeAnalysis;

namespace Ametrin.Avalonia.Reactor;

public abstract class ReactorComponent
{
    private readonly List<object> hooks = [];
    private Node? node;
    private int hookIndex;

    protected abstract Element Render(Use use);

    internal StateHandle<T> State<T>(T initial)
    {
        if (!NextHook(out StateHook<T>? hook)) hook = AddHook(new StateHook<T>(initial, this));
        return new(hook.Value, hook.Set, hook.Update);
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

    internal void Effect(Func<Action?> effect, ReadOnlySpan<object?> dependencies)
    {
        if (!NextHook(out EffectHook? hook)) hook = AddHook(new EffectHook());
        else if (Same(hook.Dependencies, dependencies)) return;
        hook.Dependencies = dependencies.ToArray();
        node!.Root.QueueEffect(hook, effect);
    }

    internal T ReadContext<T>(Context<T> context)
    {
        for (var current = node!.Parent; current is not null; current = current.Parent)
        {
            if (current.Element is not ProviderElement provider || provider.Context != context) continue;
            (current.Consumers ??= []).Add(node);
            return (T)provider.Value!;
        }
        return context.Default;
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

internal sealed class StateHook<T>
{
    public StateHook(T initial, ReactorComponent owner)
    {
        Value = initial;
        Set = value => owner.Dispatch(() => Apply(value, owner));
        Update = change => owner.Dispatch(() => Apply(change(Value), owner));
    }

    public T Value { get; private set; }
    public Action<T> Set { get; }
    public Action<Func<T, T>> Update { get; }

    private void Apply(T value, ReactorComponent owner)
    {
        if (EqualityComparer<T>.Default.Equals(Value, value)) return;
        Value = value;
        owner.Invalidate();
    }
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
