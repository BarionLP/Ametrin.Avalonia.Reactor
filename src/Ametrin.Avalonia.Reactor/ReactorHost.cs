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

internal sealed class ReactorItemHost<TComponent, TItem> : Decorator where TComponent : ReactorComponent<TItem>, new()
{
    private readonly ReactorRoot root;

    public ReactorItemHost() => root = new ReactorRoot(this);

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is TItem item) root.Render(UI.Component<TComponent, TItem>(item), resetState: true);
    }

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

internal static class ItemTemplateCache<TComponent, TItem> where TComponent : ReactorComponent<TItem>, new()
{
    public static readonly IDataTemplate Instance = new FuncDataTemplate<TItem>((_, _) => new ReactorItemHost<TComponent, TItem>(), supportsRecycling: true);
}

internal static class HotReload
{
    public static void UpdateApplication(Type[]? updatedTypes) => ReactorRoot.InvalidateAll(resetHooksOnMismatch: true);
}
