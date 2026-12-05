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
