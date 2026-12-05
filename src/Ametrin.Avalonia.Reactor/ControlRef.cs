using Avalonia.Controls;

namespace Ametrin.Avalonia.Reactor;

public abstract class ControlRef
{
    private protected ControlRef() { }

    internal abstract void Attach(Control control);
    internal abstract void Detach(Control control);
}

// Points to the mounted control of the element it is passed to. Set after the commit, so it is available in effects and event handlers but not during render.
public sealed class ControlRef<T> : ControlRef where T : Control
{
    public T? Current { get; private set; }

    internal override void Attach(Control control) => Current = (T)control;

    // Only clears if still pointing at this control, because a replacement may already have attached.
    internal override void Detach(Control control)
    {
        if (ReferenceEquals(Current, control)) Current = null;
    }
}
