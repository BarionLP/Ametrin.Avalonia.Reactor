using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Ametrin.Avalonia.Reactor;

public abstract class Element
{
    public object? Key { get; internal set; }
}

internal sealed record EventBinding(Action<RoutedEventArgs> Handler, RoutingStrategies Routes, bool HandledEventsToo);

internal static class AsyncHandler
{
    // async void hands exceptions to the dispatcher's synchronization context, exactly like a throwing synchronous handler
    public static async void Run(Task task) => await task;
}

internal readonly record struct PropValue<TProperty>(TProperty Property, object? Value);

public abstract class PlainProperty
{
    private protected PlainProperty() { }

    internal abstract void Apply(Control control, object? value);
    internal abstract void Reset(Control control);
}

// For CLR properties that are not Avalonia properties. Values are compared with Equals, so prefer values that compare by content.
public sealed class PlainProperty<TControl, TValue>(Action<TControl, TValue> apply, Action<TControl> reset) : PlainProperty where TControl : Control
{
    internal override void Apply(Control control, object? value) => apply((TControl)control, (TValue)value!);
    internal override void Reset(Control control) => reset((TControl)control);
}

public abstract class ControlElement : Element
{
    internal List<PropValue<AvaloniaProperty>> Props { get; } = [];
    internal List<PropValue<PlainProperty>>? PlainProps { get; private set; }
    internal Dictionary<RoutedEvent, EventBinding>? Events { get; private protected set; }
    internal Dictionary<AvaloniaProperty, Action<object?>>? PropertyHandlers { get; private protected set; }
    internal Element[] ChildElements { get; private protected set; } = [];
    internal ChildSource? Source { get; set; }
    internal ControlRef? RefTarget { get; set; }
    internal abstract Type ControlType { get; }
    internal abstract Control Create();

    internal void SetPlain(PlainProperty property, object? value) => Put(PlainProps ??= [], property, value);

    private protected static void Put<TProperty>(List<PropValue<TProperty>> props, TProperty property, object? value) where TProperty : class
    {
        for (var i = 0; i < props.Count; i++)
        {
            if (props[i].Property != property) continue;
            props[i] = new(property, value);
            return;
        }
        props.Add(new(property, value));
    }
}

public sealed class ControlElement<T> : ControlElement where T : Control, new()
{
    internal override Type ControlType => typeof(T);
    internal override Control Create() => new T();

    public ControlElement<T> Set<TValue>(AvaloniaProperty<TValue> property, TValue value)
    {
        Put(Props, property, value);
        return this;
    }

    // Values from the source go straight to the control without rendering. Updates from other threads are posted to the UI thread.
    public ControlElement<T> Bind<TValue>(AvaloniaProperty<TValue> property, IObservable<TValue> source)
    {
        Put(Props, property, new BoundValue<TValue>(source));
        return this;
    }

    // Mounts the content in this tree and sets the property to its control, for properties like SplitView.Pane that take a control instead of children. Null clears the property.
    public ControlElement<T> Slot(AvaloniaProperty<object?> property, Element? content)
    {
        Put(Props, property, content);
        return this;
    }

    // The defaults match Avalonia's AddHandler. Use RoutingStrategies.Tunnel or handledEventsToo to see events a control handles itself, like Enter in a TextBox.
    public ControlElement<T> On<TArgs>(RoutedEvent<TArgs> routedEvent, Action<TArgs> handler, RoutingStrategies routes = RoutingStrategies.Direct | RoutingStrategies.Bubble, bool handledEventsToo = false) where TArgs : RoutedEventArgs
    {
        (Events ??= [])[routedEvent] = new(args => handler((TArgs)args), routes, handledEventsToo);
        return this;
    }

    // Exceptions surface on the dispatcher like those of synchronous handlers instead of being lost.
    public ControlElement<T> On<TArgs>(RoutedEvent<TArgs> routedEvent, Func<TArgs, Task> handler, RoutingStrategies routes = RoutingStrategies.Direct | RoutingStrategies.Bubble, bool handledEventsToo = false) where TArgs : RoutedEventArgs
        => On(routedEvent, (TArgs args) => AsyncHandler.Run(handler(args)), routes, handledEventsToo);

    public ControlElement<T> OnChanged<TValue>(AvaloniaProperty<TValue> property, Action<TValue> handler)
    {
        (PropertyHandlers ??= [])[property] = value => handler((TValue)value!);
        return this;
    }

    // null entries are skipped, so children can be conditional
    public ControlElement<T> Children(params ReadOnlySpan<Element?> children)
    {
        List<Element> all = [.. ChildElements];
        foreach (var child in children)
            if (child is not null) all.Add(child);
        ChildElements = [.. all];
        return this;
    }
}

public sealed class ComponentElement : Element
{
    internal ComponentElement(Type componentType, Func<ReactorComponent> create, object? props)
    {
        ComponentType = componentType;
        Create = create;
        Props = props;
    }

    internal Type ComponentType { get; }
    internal Func<ReactorComponent> Create { get; }
    internal object? Props { get; }
}

internal sealed class RootElement : Element
{
    public static RootElement Instance { get; } = new();
}

public static class ElementExtensions
{
    public static TElement WithKey<TElement>(this TElement element, object key) where TElement : Element
    {
        element.Key = key;
        return element;
    }

    public static ControlElement<T> Ref<T, TControl>(this ControlElement<T> element, ControlRef<TControl> target) where T : TControl, new() where TControl : Control
    {
        element.RefTarget = target;
        return element;
    }

    public static ControlElement<T> Set<T, TControl, TValue>(this ControlElement<T> element, PlainProperty<TControl, TValue> property, TValue value) where T : TControl, new() where TControl : Control
    {
        element.SetPlain(property, value);
        return element;
    }

    // Items are keys, so they must be unique and not null. A collection that raises CollectionChanged updates the children incrementally, and must be changed on the UI thread.
    public static ControlElement<T> For<T, TItem>(this ControlElement<T> element, IEnumerable<TItem> items, Func<TItem, Element> render) where T : Panel, new()
    {
        element.Source = new ChildSource<TItem>(items, render);
        return element;
    }
}
