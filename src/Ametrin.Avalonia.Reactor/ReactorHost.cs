using System.Reflection.Metadata;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;

[assembly: MetadataUpdateHandler(typeof(Ametrin.Avalonia.Reactor.HotReload))]

namespace Ametrin.Avalonia.Reactor;

public sealed class ReactorHost : Decorator
{
    private readonly ReactorRoot root;

    public ReactorHost(Element content)
    {
        root = new ReactorRoot(this);
        root.Render(content);
    }

    public void Render(Element content) => root.Render(content);

    // Re-renders every component in every host, including those whose props did not change. Meant for app-wide changes that components do not subscribe to, such as the UI language. Safe to call from any thread.
    public static void RefreshAll() => ReactorRoot.InvalidateAll(resetHooksOnMismatch: false);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        root.Attach();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        root.Detach();
    }
}

internal sealed record ItemRenderer(Func<object?, Element?> Render, Func<object?, object?> Key);

// One template per ItemsControl node. Its realized items render in their own roots whose parent is that node, so context and boundaries reach them.
internal sealed class ReactorItemTemplate(Node owner) : IRecyclingDataTemplate
{
    private readonly HashSet<ReactorItemHost> attached = [];

    public Node Owner => owner;
    public ItemRenderer Renderer { get; private set; } = new(_ => null, _ => null);

    // Renders the realized items again with the latest render function, the same way For on a panel renders its children again.
    public void Update(ItemRenderer renderer)
    {
        Renderer = renderer;
        foreach (var host in attached) host.Refresh();
    }

    public Control Build(object? param) => new ReactorItemHost(this);
    public Control Build(object? data, Control? existing) => existing is ReactorItemHost host && host.Template == this ? host : Build(data);
    public bool Match(object? data) => true;

    internal void Track(ReactorItemHost host, bool isAttached)
    {
        if (isAttached) attached.Add(host);
        else attached.Remove(host);
    }
}

internal sealed class ReactorItemHost : Decorator
{
    private readonly ReactorRoot root;
    private object? key;
    private bool rendered;

    public ReactorItemHost(ReactorItemTemplate template)
    {
        Template = template;
        root = new ReactorRoot(this, template.Owner);
    }

    public ReactorItemTemplate Template { get; }

    public void Refresh() => Render(resetState: false);

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        var nextKey = Template.Renderer.Key(DataContext);
        // a recycled container keeps the state of the previous item only when it has the same key
        Render(resetState: rendered && !Equals(nextKey, key));
        key = nextKey;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Template.Track(this, isAttached: true);
        root.Attach();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Template.Track(this, isAttached: false);
        root.Detach();
    }

    private void Render(bool resetState)
    {
        if (Template.Renderer.Render(DataContext) is not { } element) return;
        root.Render(element, resetState);
        rendered = true;
    }
}

internal static class HotReload
{
    public static void UpdateApplication(Type[]? updatedTypes) => ReactorRoot.InvalidateAll(resetHooksOnMismatch: true);
}
