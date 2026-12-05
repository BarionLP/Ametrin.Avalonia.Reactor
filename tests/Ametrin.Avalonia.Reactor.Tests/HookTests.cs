using Ametrin.Avalonia.Reactor;
using Avalonia.Controls;
using Avalonia.Interactivity;
using static Ametrin.Avalonia.Reactor.UI;

namespace ReactorTests;

public sealed class HookTests
{
    [Test]
    public async Task FunctionComponentsKeepStateAndSkipRendersWithEqualProps()
    {
        var result = await Ui.Run(() =>
        {
            var log = new RenderLog();
            var host = Ui.Mount(Component(new ClickerProps(log, "a"), Clicker));
            var button = (Button)host.Child!;
            button.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            Ui.Flush();
            var clicked = button.Content;
            host.Render(Component(new ClickerProps(log, "a"), Clicker));
            var rendersAfterEqual = log.Renders;
            host.Render(Component(new ClickerProps(log, "b"), Clicker));
            return (clicked, rendersAfterEqual, button.Content, ReferenceEquals(button, host.Child));
        });

        await Assert.That(result).IsEqualTo(((object?)"a 1", 2, (object?)"b 1", true));
    }

    [Test]
    public async Task CallbacksKeepPropsEqualAndCallTheLatestClosure()
    {
        var result = await Ui.Run(() =>
        {
            var log = new RenderLog();
            var reported = new List<int>();
            var host = Ui.Mount(Component<CallbackParent, (RenderLog, List<int>)>((log, reported)));
            var panel = (StackPanel)host.Child!;
            panel.Children[0].RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            Ui.Flush();
            panel.Children[0].RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            Ui.Flush();
            panel.Children[1].RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            return (log.Renders, string.Join(",", reported));
        });

        await Assert.That(result).IsEqualTo((1, "2"));
    }

    [Test]
    public async Task OnRenderRunsAfterEveryRenderAndOnMountOnce()
    {
        var log = await Ui.Run(() =>
        {
            var log = new List<string>();
            var host = Ui.Mount(Component<EffectLog, (List<string>, int)>((log, 1)));
            host.Render(Component<EffectLog, (List<string>, int)>((log, 2)));
            Ui.Flush();
            host.Render(Component<EffectLog, (List<string>, int)>((log, 3)));
            Ui.Flush();
            return string.Join(",", log);
        });

        await Assert.That(log).IsEqualTo("effect 1,mount,effect 2,effect 3");
    }

    private sealed class RenderLog
    {
        public int Renders { get; set; }
    }

    private sealed record ClickerProps(RenderLog Log, string Label);

    private static readonly Func<Use, ClickerProps, Element> Clicker = static (use, props) =>
    {
        props.Log.Renders++;
        var (clicks, setClicks) = use.State(0);
        return Button($"{props.Label} {clicks}").OnClick(() => setClicks(clicks + 1));
    };

    private sealed class CallbackParent : ReactorComponent<(RenderLog Log, List<int> Reported)>
    {
        protected override Element Render(Use use)
        {
            var (count, setCount) = use.State(0);
            var report = use.Callback(() => Props.Reported.Add(count));
            return StackPanel(
                Button("+1").OnClick(() => setCount(count + 1)),
                Component<Reporter, (RenderLog, Action)>((Props.Log, report))
            );
        }
    }

    private sealed class Reporter : ReactorComponent<(RenderLog Log, Action Report)>
    {
        protected override Element Render(Use use)
        {
            Props.Log.Renders++;
            return Button("report").OnClick(Props.Report);
        }
    }

    private sealed class EffectLog : ReactorComponent<(List<string> Log, int Render)>
    {
        protected override Element Render(Use use)
        {
            var (log, render) = Props;
            use.OnRender(() => log.Add($"effect {render}"));
            use.OnMount(() => log.Add("mount"));
            return TextBlock($"{render}");
        }
    }
}
