using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Ametrin.Avalonia.Reactor;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.VisualTree;
using static Ametrin.Avalonia.Reactor.UI;

namespace ReactorTests;

public sealed class ReconcilerTests
{
    [Test]
    public async Task PropsAreAppliedOnlyWhenChangedAndClearedWhenRemoved()
    {
        var result = await Ui.Run(() =>
        {
            var host = Ui.Mount(Grid().Width(100).RowDefinitions("Auto,*").Classes("card selected"));
            var grid = (Grid)host.Child!;
            var (width, rows, classes) = (grid.Width, grid.RowDefinitions, string.Join(" ", grid.Classes));
            host.Render(Grid().RowDefinitions("Auto,*").Classes("card"));
            var (widthSet, rowsKept, changedClasses) = (grid.IsSet(Layoutable.WidthProperty), ReferenceEquals(rows, grid.RowDefinitions), string.Join(" ", grid.Classes));
            host.Render(Grid());
            return (width, rows.Count, classes, widthSet, rowsKept, changedClasses, grid.RowDefinitions.Count, grid.Classes.Count);
        });

        await Assert.That(result).IsEqualTo((100d, 2, "card selected", false, true, "card", 0, 0));
    }

    [Test]
    public async Task ObservablePropUpdatesTheControlDirectlyUntilReplaced()
    {
        var result = await Ui.Run(() =>
        {
            var source = new Signal<string?>("a");
            var host = Ui.Mount(TextBlock().Text(source));
            var target = (TextBlock)host.Child!;
            var first = target.Text;
            var writer = new Thread(() => source.Update(text => text + "b"));
            writer.Start();
            writer.Join();
            var beforeDispatch = target.Text;
            Ui.Flush();
            var pushed = target.Text;
            host.Render(TextBlock("plain"));
            source.Value = "c";
            return (first, beforeDispatch, pushed, target.Text);
        });

        await Assert.That(result).IsEqualTo(("a", "a", "ab", "plain"));
    }

    [Test]
    public async Task ForRendersOnlyNewItemsAndStopsListeningWhenRemoved()
    {
        var result = await Ui.Run(() =>
        {
            var items = new CountingCollection { "a", "b" };
            var renders = 0;
            var host = Ui.Mount(StackPanel().For(items, item =>
            {
                renders++;
                return TextBlock(item);
            }));
            var panel = (StackPanel)host.Child!;
            var first = panel.Children[0];
            items.Insert(0, "z");
            items.Remove("b");
            Ui.Flush();
            var texts = string.Join(",", panel.Children.Cast<TextBlock>().Select(t => t.Text));
            var kept = ReferenceEquals(first, panel.Children[1]);
            var listening = items.Listeners;
            host.Render(StackPanel());
            return (texts, kept, renders, listening, items.Listeners, panel.Children.Count);
        });

        await Assert.That(result).IsEqualTo(("z,a", true, 3, 1, 0, 0));
    }

    [Test]
    public async Task SlotContentIsPartOfTheTree()
    {
        var result = await Ui.Run(() =>
        {
            var remote = new SlotRemote();
            var host = Ui.Mount(SplitView(TextBlock("main")).Pane(Component<SlotContent, SlotRemote>(remote)));
            var split = (SplitView)host.Child!;
            var first = split.Pane?.GetType().Name;
            remote.SetOn!(true);
            Ui.Flush();
            var swapped = split.Pane?.GetType().Name;
            host.Render(SplitView(TextBlock("main")).Pane(Component<SlotContent, SlotRemote>(remote)));
            var kept = split.Pane?.GetType().Name;
            ReactorHost.RefreshAll();
            Ui.Flush();
            var renders = remote.Renders;
            host.Render(SplitView(TextBlock("main")));
            return (first, swapped, kept, renders, split.Pane is null, remote.Unmounted);
        });

        await Assert.That(result).IsEqualTo(("TextBlock", "Button", "Button", 3, true, true));
    }

    private sealed class SlotRemote
    {
        public Action<bool>? SetOn { get; set; }
        public int Renders { get; set; }
        public bool Unmounted { get; set; }
    }

    private sealed class SlotContent : ReactorComponent<SlotRemote>
    {
        protected override Element Render(Use use)
        {
            var (on, setOn) = use.State(false);
            Props.SetOn = setOn;
            Props.Renders++;
            use.OnMount(() => () => Props.Unmounted = true);
            return on ? Button("on") : TextBlock("off");
        }
    }

    private sealed class CountingCollection : ObservableCollection<string>
    {
        public int Listeners { get; private set; }

        public override event NotifyCollectionChangedEventHandler? CollectionChanged
        {
            add
            {
                base.CollectionChanged += value;
                Listeners++;
            }
            remove
            {
                base.CollectionChanged -= value;
                Listeners--;
            }
        }
    }

    [Test]
    public async Task KeyedChildrenKeepTheirControlsWhenReordered()
    {
        var (sameInstances, texts, duplicates) = await Ui.Run(() =>
        {
            var host = Ui.Mount(StackPanel(TextBlock("a").WithKey("a"), TextBlock("b").WithKey("b"), TextBlock("c").WithKey("c")));
            var panel = (StackPanel)host.Child!;
            var before = panel.Children.ToArray();
            host.Render(StackPanel(TextBlock("c").WithKey("c"), TextBlock("a").WithKey("a")));
            var after = panel.Children.ToArray();
            var duplicates = new[] { "a", "new" }.Count(key => Throws(() => host.Render(StackPanel(TextBlock(key).WithKey(key), TextBlock(key).WithKey(key)))));
            return (ReferenceEquals(after[0], before[2]) && ReferenceEquals(after[1], before[0]), string.Join(",", after.Cast<TextBlock>().Select(t => t.Text)), duplicates);
        });

        await Assert.That(sameInstances).IsTrue();
        await Assert.That(texts).IsEqualTo("c,a");
        await Assert.That(duplicates).IsEqualTo(2);
    }

    private static bool Throws(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    [Test]
    public async Task ConditionalChildrenDoNotRemountTheirSiblings()
    {
        var result = await Ui.Run(() =>
        {
            var host = Ui.Mount(StackPanel(null, TextBox()));
            var panel = (StackPanel)host.Child!;
            var input = panel.Children[0];
            host.Render(StackPanel(TextBlock("hint"), TextBox()));
            var keptWhenShown = ReferenceEquals(input, panel.Children[1]);
            host.Render(StackPanel(null, TextBox()));
            return (keptWhenShown, ReferenceEquals(input, panel.Children[0]), panel.Children.Count);
        });

        await Assert.That(result).IsEqualTo((true, true, 1));
    }

    [Test]
    public async Task ChangedControlTypeReplacesTheControl()
    {
        var (sameType, childType) = await Ui.Run(() =>
        {
            var host = Ui.Mount(StackPanel(TextBlock("a"), TextBlock("b")));
            var panel = (StackPanel)host.Child!;
            var second = panel.Children[1];
            host.Render(StackPanel(TextBlock("a"), Button("b")));
            return (ReferenceEquals(second, panel.Children[1]), panel.Children[1].GetType());
        });

        await Assert.That(sameType).IsFalse();
        await Assert.That(childType).IsEqualTo(typeof(Button));
    }

    [Test]
    public async Task VirtualizedItemsSeeContextAndKeepStateOnlyForTheSameKey()
    {
        var result = await Ui.Run(() =>
        {
            var host = Ui.Mount(Provide(Unit, "px", ListBox().For(new[] { 2, 3 }, item => item % 10, item => Component<InitialSquare, int>(item))));
            var blocks = host.GetVisualDescendants().OfType<TextBlock>().ToArray();
            var texts = string.Join(",", blocks.Select(t => t.Text));
            var itemHost = (Control)blocks[0].Parent!;
            itemHost.DataContext = 12;
            var sameKey = blocks[0].Text;
            itemHost.DataContext = 5;
            return (texts, sameKey, blocks[0].Text, ReferenceEquals(host.GetVisualDescendants().OfType<TextBlock>().First(), blocks[0]));
        });

        await Assert.That(result).IsEqualTo(("4px,9px", "4px", "25px", true));
    }

    private static readonly Context<string> Unit = new();

    // Shows the square of its first props, so the text only changes when its state resets.
    private sealed class InitialSquare : ReactorComponent<int>
    {
        protected override Element Render(Use use)
        {
            var (initial, _) = use.State(Props);
            return TextBlock($"{initial * initial}{use.Context(Unit)}");
        }
    }
}
