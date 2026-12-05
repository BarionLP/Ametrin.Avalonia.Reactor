using Ametrin.Avalonia.Reactor;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using static Ametrin.Avalonia.Reactor.UI;

namespace ReactorTests;

public sealed class ElementApiTests
{
    [Test]
    public async Task RefPointsToTheMountedControlUntilItIsUnmounted()
    {
        var result = await Ui.Run(() =>
        {
            var target = new ControlRef<TextBlock>();
            var host = Ui.Mount(TextBlock("a").TextWrapping(TextWrapping.Wrap).Ref(target));
            var mounted = ReferenceEquals(target.Current, host.Child);
            var wrapping = target.Current!.TextWrapping;
            host.Render(Button("b"));
            return (mounted, wrapping, target.Current is null);
        });

        await Assert.That(result).IsEqualTo((true, TextWrapping.Wrap, true));
    }

    [Test]
    public async Task HandlersCanOptIntoTunnelingAndHandledEvents()
    {
        var log = await Ui.Run(() =>
        {
            var log = new List<string>();
            var host = Ui.Mount(
                Border(
                    Border(
                        TextBlock("input").On(InputElement.KeyDownEvent, args =>
                        {
                            log.Add("tunnel");
                            args.Handled = true;
                        }, RoutingStrategies.Tunnel)
                    ).On(InputElement.KeyDownEvent, _ => log.Add("handled too"), handledEventsToo: true)
                ).On(InputElement.KeyDownEvent, _ => log.Add("bubble")));

            var input = ((Border)((Border)host.Child!).Child!).Child!;
            input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            return string.Join(",", log);
        });

        await Assert.That(log).IsEqualTo("tunnel,handled too");
    }

    [Test]
    public async Task ConsumersBehindSkippedComponentsSeeProvidedValues()
    {
        var texts = await Ui.Run(() =>
        {
            var host = Ui.Mount(Provide(Theme, "a", Component<ThemeWrapper>()));
            var first = ((TextBlock)host.Child!).Text;
            host.Render(Provide(Theme, "b", Component<ThemeWrapper>()));
            Ui.Flush();
            var changed = ((TextBlock)host.Child!).Text;
            host.Render(Component<ThemeWrapper>());
            return (first, changed, ((TextBlock)host.Child!).Text);
        });

        await Assert.That(texts).IsEqualTo(("a", "b", "default"));
    }

    [Test]
    public async Task NullChildrenAreSkipped()
    {
        var texts = await Ui.Run(() =>
        {
            var host = Ui.Mount(StackPanel(TextBlock("a"), null, TextBlock("b")));
            return string.Join(",", ((StackPanel)host.Child!).Children.Cast<TextBlock>().Select(t => t.Text));
        });

        await Assert.That(texts).IsEqualTo("a,b");
    }

    [Test]
    public async Task PlacementOnComponentsFollowsTheirRootControl()
    {
        var columns = await Ui.Run(() =>
        {
            var toggle = new Signal<bool>(false);
            var host = Ui.Mount(Grid(TextBlock("a"), Component<Toggled, Signal<bool>>(toggle).GridColumn(1)).ColumnDefinitions("*,*"));
            var grid = (Grid)host.Child!;
            var first = Avalonia.Controls.Grid.GetColumn(grid.Children[1]);
            toggle.Value = true;
            Ui.Flush();
            var swapped = (grid.Children[1].GetType().Name, Avalonia.Controls.Grid.GetColumn(grid.Children[1]));
            host.Render(Grid(TextBlock("a"), Component<Toggled, Signal<bool>>(toggle)).ColumnDefinitions("*,*"));
            return (first, swapped, Avalonia.Controls.Grid.GetColumn(grid.Children[1]));
        });

        await Assert.That(columns).IsEqualTo((1, ("Button", 1), 0));
    }

    [Test]
    public async Task KeyedForKeepsControlsWhenRecordsAreReplaced()
    {
        var result = await Ui.Run(() =>
        {
            Element Render(Line[] lines) => StackPanel().For(lines, line => line.Id, line => TextBlock(line.Text));
            var host = Ui.Mount(Render([new(1, "a"), new(2, "b")]));
            var panel = (StackPanel)host.Child!;
            var first = panel.Children[0];
            host.Render(Render([new(2, "b"), new(1, "a2")]));
            return (ReferenceEquals(first, panel.Children[1]), string.Join(",", panel.Children.Cast<TextBlock>().Select(t => t.Text)));
        });

        await Assert.That(result).IsEqualTo((true, "b,a2"));
    }

    [Test]
    public async Task BoundaryShowsTheFallbackAndRecoversOnReset()
    {
        var result = await Ui.Run(() =>
        {
            var crash = new Signal<bool>(false);
            var host = Ui.Mount(Boundary(Component<Faulty, Signal<bool>>(crash), (error, reset) => Button(error.Message).OnClick(() =>
            {
                crash.Value = false;
                reset();
            })));
            crash.Value = true;
            Ui.Flush();
            var fallback = ((Button)host.Child!).Content;
            host.Child!.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            Ui.Flush();
            return (fallback, ((TextBlock)host.Child!).Text);
        });

        await Assert.That(result).IsEqualTo(((object?)"boom", "ok"));
    }

    private sealed record Line(int Id, string Text);

    private sealed class Toggled : ReactorComponent<Signal<bool>>
    {
        protected override Element Render(Use use) => use.Watch(Props) ? Button("on") : TextBlock("off");
    }

    private sealed class Faulty : ReactorComponent<Signal<bool>>
    {
        protected override Element Render(Use use) => use.Watch(Props) ? throw new InvalidOperationException("boom") : TextBlock("ok");
    }

    private static readonly Context<string> Theme = new("default");

    private sealed class ThemeWrapper : ReactorComponent
    {
        protected override Element Render(Use use) => Component<ThemeConsumer>();
    }

    private sealed class ThemeConsumer : ReactorComponent
    {
        protected override Element Render(Use use) => TextBlock(use.Context(Theme));
    }
}
