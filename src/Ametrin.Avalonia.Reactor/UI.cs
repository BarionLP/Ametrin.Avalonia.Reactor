[assembly: Ametrin.Avalonia.Reactor.GenerateElements("Avalonia.Controls", Namespace = "Ametrin.Avalonia.Reactor")]

namespace Ametrin.Avalonia.Reactor;

public static partial class UI
{
    public static ComponentElement Component<TComponent>() where TComponent : ReactorComponent, new() => new(typeof(TComponent), static () => new TComponent(), null);

    public static ComponentElement Component<TComponent, TProps>(TProps props) where TComponent : ReactorComponent<TProps>, new() => new(typeof(TComponent), static () => new TComponent(), props);

    // Function components are identified by their render method. Static lambdas keep the equal-props skip, capturing ones render with every parent render.
    public static ComponentElement Component(Func<Use, Element> render) => new(render.Method, static () => new FunctionComponent(), new FunctionProps(render, null));

    public static ComponentElement Component<TProps>(TProps props, Func<Use, TProps, Element> render) => new(render.Method, static () => new FunctionComponent<TProps>(), new FunctionProps(render, props));

    public static ProviderElement Provide<T>(Context<T> context, T value, Element child) => new(context, value, child);

    public static BoundaryElement Boundary(Element child, Func<Exception, Action, Element> fallback) => new(child, fallback);
}

// Generates element factories and property extensions for the controls of an assembly. Add the generator as an analyzer to use it outside the reactor.
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class GenerateElementsAttribute(string assemblyName) : Attribute
{
    public string AssemblyName { get; } = assemblyName;

    // Defaults to the name of the assembly the attribute is applied to.
    public string? Namespace { get; init; }
}
