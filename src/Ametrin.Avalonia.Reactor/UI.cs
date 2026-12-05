using Avalonia.Controls.Templates;

[assembly: Ametrin.Avalonia.Reactor.GenerateElements("Avalonia.Controls")]

namespace Ametrin.Avalonia.Reactor;

public static partial class UI
{
    public static ComponentElement Component<TComponent>() where TComponent : ReactorComponent, new() => new(typeof(TComponent), static () => new TComponent(), null);

    public static ComponentElement Component<TComponent, TProps>(TProps props) where TComponent : ReactorComponent<TProps>, new() => new(typeof(TComponent), static () => new TComponent(), props);

    public static ProviderElement Provide<T>(Context<T> context, T value, Element child) => new(context, value, child);

    public static IDataTemplate ItemTemplate<TComponent, TItem>() where TComponent : ReactorComponent<TItem>, new() => ItemTemplateCache<TComponent, TItem>.Instance;
}

[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
internal sealed class GenerateElementsAttribute(string assemblyName) : Attribute
{
    public string AssemblyName { get; } = assemblyName;
}
