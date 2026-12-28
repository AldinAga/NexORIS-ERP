using System.Windows;
using System.Windows.Threading;
using NexORIS.Desktop.Theme;

namespace NexORIS.Desktop;

public partial class SplashWindow : Window
{
    public SplashWindow(Shell shell)
    {
        DataContext = shell;
        InitializeComponent();
    }

    public void Report(double percent) => Motion.SetProgress(Bar, percent);

    /// <summary>Shows the screen and starts the loading as soon as it is drawn. Whoever loads closes it.</summary>
    public void ShowWhile(Action load)
    {
        Motion.SetProgress(Bar, 60);
        ContentRendered += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, load);
        Show();
    }

    /// <summary>Only to look at the screen from the list of components.</summary>
    public void ShowBriefly(Action finished)
    {
        Show();
        Report(100);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            finished();
            Close();
        };
        timer.Start();
    }
}
