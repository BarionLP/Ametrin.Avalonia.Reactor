using System.ComponentModel;
using Ametrin.Avalonia.Reactor;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using static Ametrin.Avalonia.Reactor.UI;

namespace ReactorTests;

public sealed class ComponentTests
{
    [Test]
    public async Task ClicksUpdateStateThroughTheLatestHandler()
    {
        var (counted, added, sameControl) = await Ui.Run(() =>
        {
            var host = Ui.Mount(Component<Counter>());
            var panel = (StackPanel)host.Child!;
            var button = (Button)panel.Children[0];
            button.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            Ui.Flush();
            button.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            Ui.Flush();
            var counted = button.Content;
            panel.Children[1].RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            Ui.Flush();
            return (counted, button.Content, ReferenceEquals(button, panel.Children[0]));
        });

        await Assert.That((counted, added)).IsEqualTo(((object?)"Count 2", (object?)"Count 4"));
        await Assert.That(sameControl).IsTrue();
    }

    [Test]
    public async Task ComponentWithEqualPropsIsNotRenderedAgain()
    {
        var renders = await Ui.Run(() =>
        {
            var log = new RenderLog();
            var host = Ui.Mount(Component<Logged, LoggedProps>(new(log, "a")));
            host.Render(Component<Logged, LoggedProps>(new(log, "a")));
            var afterEqual = log.Renders;
            host.Render(Component<Logged, LoggedProps>(new(log, "b")));
            var afterChanged = log.Renders;
            ReactorHost.RefreshAll();
            Ui.Flush();
            return (afterEqual, afterChanged, log.Renders);
        });

        await Assert.That(renders).IsEqualTo((1, 2, 3));
    }

    [Test]
    public async Task EffectsRunAfterCommitAndCleanUpOnChangeAndUnmount()
    {
        var steps = await Ui.Run(() =>
        {
            var log = new List<string>();
            var host = Ui.Mount(Component<Effectful, EffectProps>(new(log, 1)));
            host.Render(Component<Effectful, EffectProps>(new(log, 2)));
            host.Render(Component<Effectful, EffectProps>(new(log, 3)));
            log.Add("committed 3");
            Ui.Flush();
            var window = (Window)host.Parent!;
            window.Content = null;
            Ui.Flush();
            host.Render(Component<Effectful, EffectProps>(new(log, 4)));
            Ui.Flush();
            log.Add("detached");
            window.Content = host;
            Ui.Flush();
            var remounted = TopLevel.GetTopLevel(host.Child) is not null;
            host.Render(TextBlock("gone"));
            return (string.Join(",", log), remounted);
        });

        await Assert.That(steps).IsEqualTo(("run 1,committed 3,cleanup 1,run 3,cleanup 3,detached,run 4,cleanup 4", true));
    }

    [Test]
    public async Task SubscriptionHooksRenderTheLatestValues()
    {
        var result = await Ui.Run(() =>
        {
            var person = new Person { Name = "Ada" };
            var source = new TextBlock { Text = "1" };
            var status = new Signal<string>("away");
            var host = Ui.Mount(Component<Badge, BadgeProps>(new(person, source.GetObservable(Avalonia.Controls.TextBlock.TextProperty), status)));
            var text = (TextBlock)host.Child!;
            var initial = text.Text;
            person.Name = "Bob";
            Ui.Flush();
            var renamed = text.Text;
            source.Text = "2";
            Ui.Flush();
            var counted = text.Text;
            status.Value = "online";
            Ui.Flush();
            return (initial, renamed, counted, text.Text);
        });

        await Assert.That(result).IsEqualTo(("Ada 1 away", "Bob 1 away", "Bob 2 away", "Bob 2 online"));
    }

    [Test]
    public async Task UseAsyncHoldsTheLastValueAndDropsSupersededLoads()
    {
        var steps = await Ui.Run(() =>
        {
            var requests = new Dictionary<int, TaskCompletionSource<string>>();
            var renders = new List<string>();
            var host = Ui.Mount(Component<Loader, LoaderProps>(new(requests, renders, 1)));
            var text = (TextBlock)host.Child!;
            var log = new List<string?> { text.Text };
            requests[1].SetResult("a");
            Ui.Flush();
            log.Add(text.Text);
            host.Render(Component<Loader, LoaderProps>(new(requests, renders, 2)));
            Ui.Flush();
            log.Add(text.Text);
            host.Render(Component<Loader, LoaderProps>(new(requests, renders, 3)));
            Ui.Flush();
            requests[2].SetResult("stale");
            Ui.Flush();
            log.Add(text.Text);
            requests[3].SetResult("c");
            Ui.Flush();
            log.Add(text.Text);
            return (renders[0], string.Join(",", log));
        });

        await Assert.That(steps).IsEqualTo(("none pending", "none pending,a done,a pending,a pending,c done"));
    }

    [Test]
    public async Task StateChangeThatSwapsTheRootControlUpdatesTheParent()
    {
        var childType = await Ui.Run(() =>
        {
            var remote = new Remote();
            var host = Ui.Mount(StackPanel(TextBlock("before"), Component<Switch, Remote>(remote)));
            remote.Set!(true);
            Ui.Flush();
            return ((StackPanel)host.Child!).Children[1].GetType();
        });

        await Assert.That(childType).IsEqualTo(typeof(Button));
    }

    [Test]
    public async Task ControlledTextBoxRevertsWhenStateIsNotUpdated()
    {
        var text = await Ui.Run(() =>
        {
            var host = Ui.Mount(TextBox().Text("fixed", _ => { }));
            var textBox = (TextBox)host.Child!;
            textBox.Text = "typed";
            Ui.Flush();
            return textBox.Text;
        });

        await Assert.That(text).IsEqualTo("fixed");
    }

    [Test]
    public async Task ControlledTextBoxFeedsStateBack()
    {
        var mirrored = await Ui.Run(() =>
        {
            var host = Ui.Mount(Component<Mirror>());
            var panel = (StackPanel)host.Child!;
            ((TextBox)panel.Children[0]).Text = "abc";
            Ui.Flush();
            return (((TextBox)panel.Children[0]).Text, ((TextBlock)panel.Children[1]).Text);
        });

        await Assert.That(mirrored).IsEqualTo(("abc", "abc"));
    }

    private sealed class Counter : ReactorComponent
    {
        protected override Element Render(Use use)
        {
            var (count, setCount, updateCount) = use.State(0);
            return StackPanel(
                Button($"Count {count}").OnClick(() => setCount(count + 1)),
                // Both updates run before the next render, so they must build on each other.
                Button("+2").OnClick(() =>
                {
                    updateCount(c => c + 1);
                    updateCount(c => c + 1);
                })
            );
        }
    }

    private sealed class RenderLog
    {
        public int Renders { get; set; }
    }

    private sealed record LoggedProps(RenderLog Log, string Text);

    private sealed class Logged : ReactorComponent<LoggedProps>
    {
        protected override Element Render(Use use)
        {
            Props.Log.Renders++;
            return TextBlock(Props.Text);
        }
    }

    private sealed record EffectProps(List<string> Log, int Dependency);

    private sealed class Effectful : ReactorComponent<EffectProps>
    {
        protected override Element Render(Use use)
        {
            var (log, dependency) = Props;
            use.OnChange(() =>
            {
                log.Add($"run {dependency}");
                return () => log.Add($"cleanup {dependency}");
            }, dependency);
            return TextBlock($"{dependency}");
        }
    }

    private sealed class Person : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public string Name
        {
            get;
            set
            {
                field = value;
                PropertyChanged?.Invoke(this, new(nameof(Name)));
            }
        } = "";
    }

    private sealed record BadgeProps(Person Person, IObservable<string?> Count, Signal<string> Status);

    private sealed class Badge : ReactorComponent<BadgeProps>
    {
        protected override Element Render(Use use)
        {
            var name = use.Watch(Props.Person, p => p.Name);
            var count = use.Watch(Props.Count, "");
            var status = use.Watch(Props.Status);
            return TextBlock($"{name} {count} {status}");
        }
    }

    private sealed record LoaderProps(Dictionary<int, TaskCompletionSource<string>> Requests, List<string> Renders, int Id);

    private sealed class Loader : ReactorComponent<LoaderProps>
    {
        protected override Element Render(Use use)
        {
            var (requests, renders, id) = Props;
            var user = use.Async(_ => (requests[id] = new()).Task, id);
            var text = user switch
            {
                Loading<string> => "none pending",
                Loaded<string> loaded => $"{loaded.Value} {(loaded.IsReloading ? "pending" : "done")}",
                Failed<string> failed => failed.Error.Message,
            };
            renders.Add(text);
            return TextBlock(text);
        }
    }

    private sealed class Remote
    {
        public Action<bool>? Set { get; set; }
    }

    private sealed class Switch : ReactorComponent<Remote>
    {
        protected override Element Render(Use use)
        {
            var (on, setOn) = use.State(false);
            Props.Set = setOn;
            return on ? Button("on") : TextBlock("off");
        }
    }

    private sealed class Mirror : ReactorComponent
    {
        protected override Element Render(Use use)
        {
            var (text, setText) = use.State("");
            return StackPanel(TextBox().Text(text, value => setText(value ?? "")), TextBlock(text));
        }
    }
}
