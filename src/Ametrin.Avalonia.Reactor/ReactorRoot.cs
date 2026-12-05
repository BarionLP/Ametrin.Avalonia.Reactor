using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Ametrin.Avalonia.Reactor;

internal sealed class ReactorRoot
{
    private static readonly ConditionalWeakTable<ReactorRoot, object?> roots = new();

    private readonly HashSet<Node> dirty = [];
    private readonly List<EffectHook> effects = [];
    private readonly HashSet<Node> controlledChecks = [];
    private readonly HashSet<Node> staleChildren = [];
    private bool flushPosted;
    private bool attached;
    private bool resetPending;
    private Element? content;

    // parent links an item root to the node of its list, so context and boundaries above reach the items
    public ReactorRoot(Control host, Node? parent = null)
    {
        Dispatcher = host.Dispatcher;
        Node = new Node(RootElement.Instance, parent, this) { OwnControl = host };
        roots.Add(this, null);
    }

    public Dispatcher Dispatcher { get; }
    public Node Node { get; }
    public bool IsCommitting { get; private set; }
    public bool ResetHooksOnMismatch { get; private set; }
    public bool ResettingState { get; private set; }

    // resetState replaces every component instance in the tree while still reusing matching controls.
    public void Render(Element element, bool resetState = false)
    {
        content = element;
        resetPending |= resetState;
        if (attached) Commit([element]);
    }

    public void Attach()
    {
        attached = true;
        if (content is not null) Commit([content]);
    }

    // Deferred so moving the host to another parent within one dispatcher job keeps its state.
    public void Detach()
    {
        attached = false;
        Dispatcher.Post(() =>
        {
            if (!attached) Commit([]);
        });
    }

    public void Invalidate(Node node)
    {
        node.Dirty = true;
        dirty.Add(node);
        PostFlush();
    }

    public void QueueEffect(EffectHook hook, Func<Action?> effect)
    {
        if (hook.Pending is null) effects.Add(hook);
        hook.Pending = effect;
        PostFlush();
    }

    public void InvalidateChildren(Node node)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Post(() => InvalidateChildren(node));
            return;
        }
        staleChildren.Add(node);
        PostFlush();
    }

    public void QueueControlledCheck(Node node)
    {
        controlledChecks.Add(node);
        PostFlush();
    }

    public static void InvalidateAll(bool resetHooksOnMismatch)
    {
        foreach (var (root, _) in roots) root.Dispatcher.Post(() => root.InvalidateTree(resetHooksOnMismatch));
    }

    private void InvalidateTree(bool resetHooksOnMismatch)
    {
        ResetHooksOnMismatch |= resetHooksOnMismatch;
        Visit(Node);

        void Visit(Node node)
        {
            if (node.Component is not null) Invalidate(node);
            foreach (var child in node.Children) Visit(child);
            if (node.Slots is { } slots)
                foreach (var slot in slots.Values) Visit(slot);
        }
    }

    private void Commit(ReadOnlySpan<Element> elements)
    {
        IsCommitting = true;
        ResettingState = resetPending;
        resetPending = false;
        try
        {
            Reconciler.ReconcileChildren(Node, elements);
        }
        finally
        {
            IsCommitting = false;
            ResettingState = false;
        }
    }

    private void PostFlush()
    {
        if (flushPosted) return;
        flushPosted = true;
        Dispatcher.Post(Flush);
    }

    private void Flush()
    {
        flushPosted = false;
        IsCommitting = true;
        try
        {
            RenderDirty();
            if (staleChildren.Count > 0)
            {
                var stale = staleChildren.ToArray();
                staleChildren.Clear();
                foreach (var node in stale) Reconciler.RefreshChildren(node);
            }
            foreach (var node in controlledChecks) Reconciler.RestoreControlledValues(node);
            controlledChecks.Clear();
        }
        finally
        {
            IsCommitting = false;
            ResetHooksOnMismatch = false;
        }
        RunEffects();
    }

    private void RenderDirty()
    {
        if (dirty.Count == 0) return;
        var batch = dirty.ToArray();
        dirty.Clear();
        Array.Sort(batch, static (a, b) => a.Depth.CompareTo(b.Depth));
        foreach (var node in batch)
        {
            if (!node.Dirty || node.Unmounted) continue;
            var previous = node.Control;
            Reconciler.Rerender(node);
            if (node.Control == previous) continue;
            Reconciler.ReplaceInParent(node, previous);
            Reconciler.PlaceOnNewControl(node);
        }
    }

    private void RunEffects()
    {
        if (effects.Count == 0) return;
        var pending = effects.ToArray();
        effects.Clear();
        foreach (var hook in pending)
        {
            if (hook.Pending is not { } effect) continue;
            hook.Pending = null;
            hook.Cleanup?.Invoke();
            hook.Cleanup = effect();
        }
    }
}
