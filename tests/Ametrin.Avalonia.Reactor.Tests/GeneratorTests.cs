using Ametrin.Avalonia.Reactor;
using Avalonia;
using Avalonia.Controls;
using ReactorTests.Elements;
using static Ametrin.Avalonia.Reactor.UI;
using static ReactorTests.Elements.UI;

[assembly: GenerateElements("Ametrin.Avalonia.Reactor.Tests", Namespace = "ReactorTests.Elements")]

namespace ReactorTests;

public sealed class Gauge : Control
{
    public static readonly StyledProperty<double> LevelProperty = AvaloniaProperty.Register<Gauge, double>(nameof(Level));

    public double Level
    {
        get => GetValue(LevelProperty);
        set => SetValue(LevelProperty, value);
    }
}

public sealed class GeneratorTests
{
    // Width comes from the reactor, so a duplicate extension in this assembly would make the call ambiguous and fail to compile.
    [Test]
    public async Task AppsGenerateElementsForTheirOwnControls()
    {
        var result = await Ui.Run(() =>
        {
            var host = Ui.Mount(StackPanel(Gauge().Level(0.5).Width(10)));
            var gauge = (Gauge)((StackPanel)host.Child!).Children[0];
            return (gauge.Level, gauge.Width);
        });

        await Assert.That(result).IsEqualTo((0.5, 10d));
    }
}
