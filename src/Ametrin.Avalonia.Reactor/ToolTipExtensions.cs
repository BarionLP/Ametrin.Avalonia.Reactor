using Avalonia.Controls;

namespace Ametrin.Avalonia.Reactor;

// The attached ToolTip.Tip is generated as ToolTipTip, this is the name people look for.
public static class ToolTipExtensions
{
    public static ControlElement<T> ToolTip<T>(this ControlElement<T> element, object? tip) where T : Control, new() => element.ToolTipTip(tip);

    public static ControlElement<T> ToolTip<T>(this ControlElement<T> element, Element? content) where T : Control, new() => element.ToolTipTip(content);
}
