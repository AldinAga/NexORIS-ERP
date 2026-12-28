using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using NexORIS.Desktop.Theme;

namespace NexORIS.Desktop.Tests;

/// <summary>The program finds out by itself whether its window is seen, and remembers what worked on this computer.</summary>
public sealed class DisplayTests(Ui ui) : IDisposable
{
    private readonly string _file = Path.Combine(Directory.CreateTempSubdirectory("nexoris-display-").FullName, "sub", "display.txt");

    [Fact]
    public void The_look_tells_a_drawn_window_from_a_white_one() => ui.Run(() =>
    {
        Ui.With(new MainWindow(ui.Shell("kucica", page: "sale")) { Topmost = true }, () => Until(window => Display.Look(window) == true));
        Ui.With(White(), () => Until(window => Display.Look(window) == false));
    });

    [Fact]
    public void A_window_that_is_covered_or_minimized_is_not_judged() => ui.Run(() =>
    {
        var window = White();
        Ui.With(window, () =>
        {
            Until(w => Display.Look(w) == false);
            Ui.With(new Window { Topmost = true, WindowStyle = WindowStyle.None, Left = window.Left - 20, Top = window.Top - 20, Width = 700, Height = 540 }, () => Until(_ => Display.Look(window) is null));
            window.WindowState = WindowState.Minimized;
            Until(w => Display.Look(w) is null);
        });
    });

    [Fact]
    public void White_window_is_handed_to_the_processor_and_stays_there() => ui.Run(() =>
    {
        // Stands in for a card that shows nothing: the content appears only when the processor draws. The look is the real one.
        var window = White();
        var display = new Display(_file, "computer 1", w =>
        {
            if (Mode(w) == RenderMode.SoftwareOnly)
                ((UIElement)w.Content).Visibility = Visibility.Visible;
            return Display.Look(w);
        });
        display.Prepare();
        Assert.False(display.Known);
        Ui.With(window, () => Watched(display, window));

        Assert.Equal(RenderMode.SoftwareOnly, RenderOptions.ProcessRenderMode);
        Assert.Equal(["processor", "computer 1", "0"], File.ReadAllLines(_file));

        RenderOptions.ProcessRenderMode = RenderMode.Default;
        var looks = 0;
        var next = new Display(_file, "computer 1", _ => { looks++; return true; });
        next.Prepare();
        Assert.True(next.Known);
        Assert.Equal(RenderMode.SoftwareOnly, RenderOptions.ProcessRenderMode);
        Ui.With(White(), () => Watched(next, window));
        Assert.Equal(0, looks);
    });

    [Fact]
    public void Visible_window_keeps_the_card() => ui.Run(() =>
    {
        var display = new Display(_file, "computer 1", _ => true);
        display.Prepare();
        Ui.With(White(), () => Watched(display, White()));
        Assert.Equal(RenderMode.Default, RenderOptions.ProcessRenderMode);
        Assert.Equal("card", File.ReadAllLines(_file)[0]);
    });

    [Fact]
    public void Two_lost_starts_in_a_row_count_against_the_card_and_one_does_not() => ui.Run(() =>
    {
        Lose();
        var ended = new Display(_file, "computer 1", _ => true);
        ended.Prepare();
        ended.Leave(); // Ended in order, so the count starts again.
        Lose();
        Lose();
        Assert.Equal(RenderMode.Default, RenderOptions.ProcessRenderMode);
        var display = new Display(_file, "computer 1", _ => true);
        display.Prepare();
        Assert.Equal("processor", File.ReadAllLines(_file)[0]);
        Assert.Equal(RenderMode.SoftwareOnly, RenderOptions.ProcessRenderMode);
    });

    [Fact]
    public void Closing_before_the_decision_leaves_it_open() => ui.Run(() =>
    {
        var display = new Display(_file, "computer 1", _ => null);
        display.Prepare();
        var (window, finished) = (White(), 0);
        window.Show();
        display.Watch(window, () => finished++);
        window.Close();
        Assert.Equal(1, finished);
        Assert.Equal(["", "computer 1", "0"], File.ReadAllLines(_file));
    });

    [Fact]
    public void Few_foreign_pixels_do_not_make_a_white_window_visible()
    {
        HashSet<int> White() => [0xFFFFFF];
        var tiles = Enumerable.Range(0, 160).Select(_ => White()).ToList();
        Assert.False(Display.Judge(tiles, 160));
        foreach (var tile in tiles.Take(6))
            tile.UnionWith([0, 0x00FF00]); // A frame counter in the corner.
        Assert.False(Display.Judge(tiles, 160));
        for (var i = 0; i < 30; i++)
            tiles[i] = [0x1F5C45]; // Two plain areas are content.
        Assert.True(Display.Judge(tiles, 160));
        Assert.Null(Display.Judge(tiles.Take(79).ToList(), 160));
    }

    [Fact]
    public void White_window_with_a_foreign_frame_and_corners_is_still_white() => ui.Run(() =>
    {
        // What Windows 11 leaves at the edge: a thin frame and cut corners.
        var window = White();
        window.Content = new Border { BorderBrush = Brushes.Black, BorderThickness = new(1), CornerRadius = new(8), Background = Brushes.White };
        window.Background = Brushes.Gray;
        Ui.With(window, () =>
        {
            Wait(() => false, 1);
            Assert.False(Display.Look(window));
        });
    });

    [Fact]
    public void Other_graphics_are_looked_at_again() => ui.Run(() =>
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        File.WriteAllLines(_file, ["processor", "computer 1, old driver", "0"]);
        var display = new Display(_file, "computer 1, new driver", _ => true);
        display.Prepare();
        Assert.False(display.Known);
        Assert.Equal(RenderMode.Default, RenderOptions.ProcessRenderMode);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public void Program_opens_and_decides_nothing_when_no_way_shows_the_window(bool? seen) => ui.Run(() =>
    {
        var display = new Display(_file, "computer 1", _ => seen);
        display.Prepare();
        var window = White();
        Ui.With(window, () => Watched(display, window));
        Assert.Equal("", File.ReadAllLines(_file)[0]);
    });

    public void Dispose()
    {
        ui.Run(() => RenderOptions.ProcessRenderMode = RenderMode.Default);
        Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(_file))!, recursive: true);
    }

    /// <summary>A start that hung before a window was seen and was ended from outside.</summary>
    private void Lose() => new Display(_file, "computer 1", _ => true).Prepare();

    private static Window White() => new()
    {
        Topmost = true, Width = 640, Height = 480, Left = 200, Top = 150, WindowStartupLocation = WindowStartupLocation.Manual, Background = Brushes.White,
        Content = new Border { Background = Brushes.Purple, Margin = new(60), Visibility = Visibility.Collapsed },
    };

    private static RenderMode Mode(Window window) => ((HwndSource)PresentationSource.FromVisual(window)).CompositionTarget.RenderMode;

    private static void Watched(Display display, Window window)
    {
        var finished = 0;
        display.Watch(window, () => finished++);
        Wait(() => finished > 0);
        Wait(() => false, 0.4);
        Assert.Equal(1, finished);
    }

    private static void Until(Func<Window, bool> state)
    {
        var window = Application.Current.Windows.Cast<Window>().First(w => w.IsVisible);
        Assert.True(Wait(() => state(window)), "The window did not come to the expected state.");
    }

    private static bool Wait(Func<bool> done, double seconds = 15)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < end)
        {
            if (done())
                return true;
            Ui.Settle();
            Thread.Sleep(20);
        }
        return false;
    }
}
