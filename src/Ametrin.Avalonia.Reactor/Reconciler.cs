using System.Collections.Specialized;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Ametrin.Avalonia.Reactor;

internal static class Reconciler
{
    public static Node Reconcile(Node? old, Element next, Node parent)
    {
        if (old is not null && CanReuse(old.Element, next))
        {
            Update(old, next);
            return old;
        }
        if (old is not null) Unmount(old);
        return Mount(next, parent);
    }

    // A render that throws below a boundary leaves an empty placeholder, so this commit stays consistent, and the boundary switches to its fallback in the next flush.
    public static void RenderComponent(Node node)
    {
        node.Dirty = false;
        Element element;
        try
        {
            element = node.Component!.RunRender(node.Root.ResetHooksOnMismatch);
        }
        catch (Exception error) when (FindBoundary(node) is { } boundary)
        {
            node.Component!.DiscardPendingEffects();
            boundary.Error ??= error;
            boundary.Root.Invalidate(boundary);
            element = new ControlElement<Panel>();
        }
        if (node.Children.Count == 0) node.Children.Add(Reconcile(null, element, node));
        else node.Children[0] = Reconcile(node.Children[0], element, node);
    }

    // Renders a node that was invalidated on its own, a component or a boundary.
    public static void Rerender(Node node)
    {
        if (node.Component is not null) RenderComponent(node);
        else if (node.Element is BoundaryElement boundary)
        {
            node.Dirty = false;
            node.Children[0] = Reconcile(node.Children[0], BoundaryContent(node, boundary), node);
        }
    }

    // Placement of components that share the replaced control has to move to the new one.
    public static void PlaceOnNewControl(Node node)
    {
        for (var current = node; current is { OwnControl: null }; current = current.Parent)
            if (current.Element is ComposedElement { Placement: { } placement }) ApplyPlacement(current, placement, placement);
    }

    // Without slots, unkeyed children take consecutive positions.
    public static void ReconcileChildren(Node parent, ReadOnlySpan<Element> next, ReadOnlySpan<int> slots = default)
    {
        var old = parent.Children;
        if (next.Length == 0 && old.Count == 0) return;

        // Keys stay in the map with a null node once used, which also catches duplicates.
        Dictionary<object, Node?>? keyed = null;
        Dictionary<int, Node>? unkeyed = null;
        foreach (var child in old)
        {
            if (child.Element.Key is { } key) (keyed ??= []).Add(key, child);
            else (unkeyed ??= []).Add(child.Slot, child);
        }

        var nextSlot = 0;
        var result = new List<Node>(next.Length);
        for (var i = 0; i < next.Length; i++)
        {
            var element = next[i];
            Node? match = null;
            var position = -1;
            if (element.Key is not { } key)
            {
                position = slots.IsEmpty ? nextSlot++ : slots[i];
                unkeyed?.Remove(position, out match);
            }
            else
            {
                ref var slot = ref CollectionsMarshal.GetValueRefOrAddDefault(keyed ??= [], key, out var seen);
                if (seen && slot is null) throw new InvalidOperationException($"Duplicate key '{key}' among the children of {parent.Element.GetType().Name}");
                match = slot;
                slot = null;
            }
            var node = Reconcile(match, element, parent);
            node.Slot = position;
            result.Add(node);
        }

        if (keyed is not null)
            foreach (var stale in keyed.Values)
                if (stale is not null) Unmount(stale);
        if (unkeyed is not null)
            foreach (var stale in unkeyed.Values) Unmount(stale);

        parent.Children = result;
        SyncHost(parent.Host, result);
    }

    public static void ReplaceInParent(Node node, Control previous)
    {
        var current = node;
        while (current.SlotProperty is null && current.Parent!.OwnControl is null) current = current.Parent;
        var owner = current.Parent!;
        if (current.SlotProperty is { } property)
        {
            owner.OwnControl!.SetValue(property, node.Control);
            return;
        }
        var host = owner.Host;
        var index = host.IndexOf(previous);
        host.RemoveAt(index);
        host.Insert(index, node.Control);
    }

    public static void Unmount(Node node)
    {
        node.Unmounted = true;
        foreach (var child in node.Children) Unmount(child);
        if (node.Slots is { } slots)
            foreach (var slot in slots.Values) Unmount(slot);
        node.Component?.Unmount();
        if (node.Subscriptions is { } subscriptions)
            foreach (var subscription in subscriptions.Values) subscription.Dispose();
        node.ObservedCollection?.CollectionChanged -= node.CollectionHandler;
        if (node.Element is ControlElement { RefTarget: { } target }) target.Detach(node.OwnControl!);
    }

    public static void RefreshChildren(Node node)
    {
        if (!node.Unmounted && node.Element is ControlElement element) ReconcileChildren(node, ChildrenOf(element), SlotsOf(element));
    }

    public static void RestoreControlledValues(Node node)
    {
        if (node.Unmounted || node.Element is not ControlElement { PropertyHandlers: { } handlers } element) return;
        var control = node.OwnControl!;
        foreach (var (property, value) in element.Props)
            if (value is not (BoundValue or Element) && handlers.ContainsKey(property) && !Equals(control.GetValue(property), value))
                control.SetValue(property, value);
    }

    private static bool CanReuse(Element old, Element next) => Equals(old.Key, next.Key) && (old, next) switch
    {
        (ControlElement a, ControlElement b) => a.ControlType == b.ControlType,
        (ComponentElement a, ComponentElement b) => a.Identity.Equals(b.Identity),
        (ProviderElement a, ProviderElement b) => a.Context == b.Context,
        (BoundaryElement, BoundaryElement) => true,
        _ => false,
    };

    private static Node Mount(Element element, Node parent)
    {
        var node = new Node(element, parent, parent.Root);
        switch (element)
        {
            case ControlElement control:
                node.OwnControl = control.Create();
                UpdateProps(node, null, control);
                UpdatePlainProps(node.OwnControl, null, control.PlainProps);
                UpdateEvents(node, control);
                UpdatePropertyHandlers(node, control);
                ReconcileChildren(node, ChildrenOf(control), SlotsOf(control));
                UpdateCollectionSubscription(node, control);
                UpdateItems(node, null, control);
                control.RefTarget?.Attach(node.OwnControl);
                break;
            case ComponentElement component:
                MountComponent(node, component);
                break;
            case ProviderElement provider:
                node.Children.Add(Reconcile(null, provider.Child, node));
                break;
            case BoundaryElement boundary:
                node.Children.Add(Reconcile(null, BoundaryContent(node, boundary), node));
                break;
            default:
                throw new NotSupportedException($"Cannot mount {element.GetType().Name}");
        }
        if (element is ComposedElement composed) ApplyPlacement(node, null, composed.Placement);
        return node;
    }

    private static void MountComponent(Node node, ComponentElement element)
    {
        node.Component = element.Create();
        node.Component.Attach(node, element.Props);
        RenderComponent(node);
    }

    private static void Update(Node node, Element next)
    {
        var previous = node.Element;
        var reset = node.Root.ResettingState;
        if (ReferenceEquals(previous, next) && !node.Dirty && !reset) return;
        node.Element = next;
        switch (next)
        {
            case ControlElement control:
                var old = (ControlElement)previous;
                UpdateProps(node, old.Props, control);
                UpdatePlainProps(node.OwnControl!, old.PlainProps, control.PlainProps);
                UpdateEvents(node, control);
                UpdatePropertyHandlers(node, control);
                ReconcileChildren(node, ChildrenOf(control), SlotsOf(control));
                UpdateCollectionSubscription(node, control);
                UpdateItems(node, old, control);
                if (old.RefTarget != control.RefTarget) old.RefTarget?.Detach(node.OwnControl!);
                control.RefTarget?.Attach(node.OwnControl!);
                break;
            case ProviderElement provider:
                if (!Equals(((ProviderElement)previous).Value, provider.Value)) InvalidateConsumers(node);
                node.Children[0] = Reconcile(node.Children[0], provider.Child, node);
                break;
            case BoundaryElement boundary:
                node.Dirty = false;
                node.Children[0] = Reconcile(node.Children[0], BoundaryContent(node, boundary), node);
                break;
            case ComponentElement component when reset:
                node.Component!.Unmount();
                MountComponent(node, component);
                break;
            case ComponentElement component when node.Dirty || !Equals(((ComponentElement)previous).Props, component.Props):
                node.Component!.SetProps(component.Props);
                RenderComponent(node);
                break;
        }
        if (next is ComposedElement composed) ApplyPlacement(node, ((ComposedElement)previous).Placement, composed.Placement);
    }

    // Sets everything again when the root control changed, otherwise only what changed.
    private static void ApplyPlacement(Node node, List<PropValue<AvaloniaProperty>>? previous, List<PropValue<AvaloniaProperty>>? next)
    {
        if (previous is null && next is null) return;
        var control = node.Control;
        var moved = !ReferenceEquals(node.PlacedControl, control);
        if (next is not null)
            foreach (var (property, value) in next)
                if (moved || !TryFind(previous, property, out var old) || !Equals(old, value)) control.SetValue(property, value);
        if (previous is not null && !moved)
            foreach (var (property, _) in previous)
                if (!TryFind(next, property, out _)) control.ClearValue(property);
        node.PlacedControl = next is null ? null : control;
    }

    private static Node? FindBoundary(Node node)
    {
        for (var current = node.Parent; current is not null; current = current.Parent)
            if (current is { Element: BoundaryElement, ShowsFallback: false }) return current;
        return null;
    }

    private static Element BoundaryContent(Node node, BoundaryElement boundary)
    {
        node.ShowsFallback = node.Error is not null;
        return node.Error is { } error ? boundary.Fallback(error, () => ResetBoundary(node)) : boundary.Child;
    }

    private static void ResetBoundary(Node node)
    {
        if (!node.Root.Dispatcher.CheckAccess())
        {
            node.Root.Dispatcher.Post(() => ResetBoundary(node));
            return;
        }
        if (node.Unmounted || node.Error is null) return;
        node.Error = null;
        node.Root.Invalidate(node);
    }

    private static void UpdateItems(Node node, ControlElement? previous, ControlElement next)
    {
        if (node.OwnControl is not ItemsControl itemsControl) return;
        if (next.Items is { } renderer)
        {
            if (itemsControl.ItemTemplate is not ReactorItemTemplate template || template.Owner != node)
                itemsControl.ItemTemplate = template = new ReactorItemTemplate(node);
            template.Update(renderer);
        }
        else if (previous?.Items is not null) itemsControl.ClearValue(ItemsControl.ItemTemplateProperty);
    }

    // dirty consumers below are rendered during the reconcile that follows, the rest in the next flush
    private static void InvalidateConsumers(Node provider)
    {
        if (provider.Consumers is not { } consumers) return;
        consumers.RemoveWhere(static consumer => consumer.Unmounted);
        // consumers can live in item roots below the provider
        foreach (var consumer in consumers) consumer.Root.Invalidate(consumer);
    }

    private static ReadOnlySpan<int> SlotsOf(ControlElement element) => element.Source is null ? element.ChildSlots : default;

    private static ReadOnlySpan<Element> ChildrenOf(ControlElement element)
    {
        if (element.Source is null) return element.ChildElements;
        if (element.ChildElements.Length > 0) throw new InvalidOperationException($"{element.ControlType.Name} cannot combine For with Children");
        return CollectionsMarshal.AsSpan(element.Source.Elements());
    }

    private static void UpdateCollectionSubscription(Node node, ControlElement next)
    {
        var collection = next.Source?.Items as INotifyCollectionChanged;
        if (ReferenceEquals(collection, node.ObservedCollection)) return;
        node.ObservedCollection?.CollectionChanged -= node.CollectionHandler;
        node.ObservedCollection = collection;
        if (collection is null) return;
        node.CollectionHandler ??= (_, _) => node.Root.InvalidateChildren(node);
        collection.CollectionChanged += node.CollectionHandler;
    }

    // Controlled props compare against the live value because the control may have changed it since the last render.
    private static void UpdateProps(Node node, List<PropValue<AvaloniaProperty>>? previous, ControlElement next)
    {
        var control = node.OwnControl!;
        foreach (var (property, value) in next.Props)
        {
            if (value is Element content)
            {
                Unbind(node, property);
                ReconcileSlot(node, property, content);
                continue;
            }
            var controlled = value is not BoundValue && (next.PropertyHandlers?.ContainsKey(property) ?? false);
            var changed = controlled ? !Equals(control.GetValue(property), value) : !TryFind(previous, property, out var old) || !Equals(old, value);
            if (!changed) continue;
            Release(node, property);
            if (value is BoundValue bound) (node.Subscriptions ??= [])[property] = bound.Subscribe(control, property);
            else control.SetValue(property, value);
        }
        if (previous is null) return;
        foreach (var (property, _) in previous)
        {
            if (TryFind(next.Props, property, out _)) continue;
            Release(node, property);
            control.ClearValue(property);
        }
    }

    private static void ReconcileSlot(Node node, AvaloniaProperty property, Element content)
    {
        var slots = node.Slots ??= [];
        slots.TryGetValue(property, out var old);
        var slot = Reconcile(old, content, node);
        slot.SlotProperty = property;
        slots[property] = slot;
        if (!ReferenceEquals(node.OwnControl!.GetValue(property), slot.Control)) node.OwnControl.SetValue(property, slot.Control);
    }

    private static void Release(Node node, AvaloniaProperty property)
    {
        Unbind(node, property);
        if (node.Slots is { } slots && slots.Remove(property, out var slot)) Unmount(slot);
    }

    private static void Unbind(Node node, AvaloniaProperty property)
    {
        if (node.Subscriptions is { } subscriptions && subscriptions.Remove(property, out var subscription)) subscription.Dispose();
    }

    private static void UpdatePlainProps(Control control, List<PropValue<PlainProperty>>? previous, List<PropValue<PlainProperty>>? next)
    {
        if (next is not null)
            foreach (var (property, value) in next)
                if (!TryFind(previous, property, out var old) || !Equals(old, value)) property.Apply(control, value);
        if (previous is not null)
            foreach (var (property, _) in previous)
                if (!TryFind(next, property, out _)) property.Reset(control);
    }

    private static bool TryFind<TProperty>(List<PropValue<TProperty>>? props, TProperty property, out object? value) where TProperty : class
    {
        if (props is not null)
        {
            foreach (var prop in props)
            {
                if (prop.Property != property) continue;
                value = prop.Value;
                return true;
            }
        }
        value = null;
        return false;
    }

    private static void UpdateEvents(Node node, ControlElement next)
    {
        if (next.Events is { } events)
        {
            foreach (var routedEvent in events.Keys)
            {
                if (!(node.AttachedEvents ??= []).Add(routedEvent)) continue;
                // subscribes to everything once, the current binding decides which invocations it wants
                node.OwnControl!.AddHandler(routedEvent, (EventHandler<RoutedEventArgs>)((_, args) =>
                {
                    if (node.Handlers is { } handlers && handlers.TryGetValue(routedEvent, out var binding) && binding.Routes.HasFlag(args.Route) && (binding.HandledEventsToo || !args.Handled))
                        binding.Handler(args);
                }), routedEvent.RoutingStrategies, handledEventsToo: true);
            }
        }
        node.Handlers = next.Events;
    }

    private static void UpdatePropertyHandlers(Node node, ControlElement next)
    {
        if (next.PropertyHandlers is not null && !node.ListensToProperties)
        {
            node.ListensToProperties = true;
            node.OwnControl!.PropertyChanged += (_, args) => OnPropertyChanged(node, args);
        }
        node.PropertyHandlers = next.PropertyHandlers;
    }

    private static void OnPropertyChanged(Node node, AvaloniaPropertyChangedEventArgs args)
    {
        if (node.Root.IsCommitting || node.Unmounted || node.PropertyHandlers is not { } handlers || !handlers.TryGetValue(args.Property, out var handler)) return;
        handler(args.NewValue);
        node.Root.QueueControlledCheck(node);
    }

    private static void SyncHost(ChildHost host, List<Node> nodes)
    {
        if (InSync(host, nodes)) return;

        var wanted = new HashSet<Control>(nodes.Count);
        foreach (var node in nodes) wanted.Add(node.Control);

        for (var i = host.Count - 1; i >= 0; i--)
            if (!wanted.Contains(host.Get(i))) host.RemoveAt(i);

        for (var i = 0; i < nodes.Count; i++)
        {
            var control = nodes[i].Control;
            if (i < host.Count && host.Get(i) == control) continue;
            var index = host.IndexOf(control);
            if (index == -1) host.Insert(i, control);
            else host.Move(index, i);
        }
    }

    private static bool InSync(ChildHost host, List<Node> nodes)
    {
        if (host.Count != nodes.Count) return false;
        for (var i = 0; i < nodes.Count; i++)
            if (host.Get(i) != nodes[i].Control) return false;
        return true;
    }
}
