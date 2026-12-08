using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Ametrin.Avalonia.Reactor;

internal sealed class Node(Element element, Node? parent, ReactorRoot root)
{
    private ChildHost? host;

    public Element Element { get; set; } = element;
    public Node? Parent { get; } = parent;
    public ReactorRoot Root { get; } = root;
    public int Depth { get; } = parent is null ? 0 : parent.Depth + 1;
    public List<Node> Children { get; set; } = [];
    // position among the unkeyed children of the parent, used to match it on the next render
    public int Slot { get; set; }
    public Dictionary<AvaloniaProperty, Node>? Slots { get; set; }
    public AvaloniaProperty? SlotProperty { get; set; }
    public ReactorComponent? Component { get; set; }
    public Control? OwnControl { get; set; }
    public Dictionary<RoutedEvent, EventBinding>? Handlers { get; set; }
    public HashSet<RoutedEvent>? AttachedEvents { get; set; }
    public Dictionary<AvaloniaProperty, Action<object?>>? PropertyHandlers { get; set; }
    public bool ListensToProperties { get; set; }
    public Dictionary<AvaloniaProperty, IDisposable>? Subscriptions { get; set; }
    public INotifyCollectionChanged? ObservedCollection { get; set; }
    public NotifyCollectionChangedEventHandler? CollectionHandler { get; set; }
    public HashSet<Node>? Consumers { get; set; }
    public Control? PlacedControl { get; set; }
    public Exception? Error { get; set; }
    public bool ShowsFallback { get; set; }
    public bool Dirty { get; set; }
    public bool Unmounted { get; set; }

    public Control Control => OwnControl ?? Children[0].Control;
    public ChildHost Host => host ??= ChildHost.For(OwnControl!);
}
