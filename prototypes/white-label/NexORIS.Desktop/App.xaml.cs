using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NexORIS.Desktop.Daily;
using NexORIS.Desktop.Theme;

namespace NexORIS.Desktop;

public partial class App : Application
{
    /// <summary>Only the styles, without a splash screen and a window. For tests, which open their own.</summary>
    internal bool Idle { get; init; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (Idle)
            return;
        string Option(string name, string fallback)
        {
            var i = Array.IndexOf(e.Args, "--" + name);
            return i >= 0 && i + 1 < e.Args.Length ? e.Args[i + 1] : fallback;
        }

        var page = Option("page", "executive");
        var shell = new Shell(Option("lang", "sr-Latn-RS"), Option("profile", ""), Option("theme", "light") == "dark", page switch { "splash" or "dialog" => "executive", "basket" or "sold" or "asked" => "sale", "request" or "refundrequest" => "requests", "refund" => "refunds", "draft" => "orders", "trip" or "settlement" or "drive" => "travels", "notification" or "menu" => "components", "executive" or "sale" or "orders" or "refunds" or "stock" or "card" or "travels" or "requests" or "users" or "recipients" or "branding" or "modules" or "login" or "components" or "document" => page, _ => "document" })
        {
            CanSwitchBrand = e.Args.Contains("--brands"),
        };
        // The name of a kind of document opens the documents page on it.
        var document = shell.Documents.FirstOrDefault(d => d.Id == page);
        if (document is not null)
        {
            shell.SignIn("direktor"); // Some documents are not for everybody.
            shell.Document = document;
        }
        else if (shell.Page != page && shell.Page == "document")
            throw new ArgumentException($"Unknown page: {page}");
        if (Option("shot", "") is not { Length: > 0 } file)
        {
            var display = Display.ForThisComputer(Shell.Data);
            display.Prepare();
            Exit += (_, _) => display.Leave();
            // While nobody knows whether the window can be seen, this screen stays in front of it.
            var splash = new SplashWindow(shell) { Topmost = !display.Known };
            splash.ShowWhile(() => Open(shell, display, splash.Close));
            return;
        }

        // One picture, then exit. "splash", "dialog" and "menu" are windows of their own, the name of a document is the paper alone, "notification", "basket", "sold", "draft", "asked", "request", "refund", "refundrequest", "trip", "settlement" and "drive" are states, everything else is a page.
        Motion.Off = true;
        Window window = page switch
        {
            "splash" => new SplashWindow(shell),
            "dialog" => new MessageDialog(shell.RestoreQuestion) { WindowStartupLocation = WindowStartupLocation.CenterScreen },
            _ => new MainWindow(shell),
        };
        MainWindow = window;
        if (Option("size", "") is { Length: > 0 } size)
            (window.Width, window.Height) = (int.Parse(size.Split('x')[0]), int.Parse(size.Split('x')[1]));
        if (page is "basket" or "sold" or "draft" or "asked" or "request")
            Fill(shell, page);
        if (page is "trip" or "settlement" or "drive")
            Fill(shell.Daily.Travel, page);
        if (page is "refund" or "refundrequest")
            Return(shell, page);
        if (window is SplashWindow splashWindow)
            splashWindow.Report(60);
        if (page == "notification")
            shell.Notify("Success", shell["cmp.saved"]);
        window.ContentRendered += (_, _) =>
        {
            FrameworkElement subject = window;
            if (page == "menu")
            {
                ((MainWindow)window).OpenMenu(window, new());
                Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                subject = ((MainWindow)window).MenuButton.ContextMenu!;
            }
            if (document is not null)
                subject = ((MainWindow)window).Paper;
            Save(subject, file);
            Shutdown();
        };
        window.Show();
    }

    /// <summary>The window stays hidden until its content is ready, so nobody looks at an empty one while the program loads.</summary>
    private void Open(Shell shell, Display display, Action visible)
    {
        var window = new MainWindow(shell);
        MainWindow = window;
        // On a small or enlarged screen the whole window still has to fit.
        var room = SystemParameters.WorkArea;
        (window.MinWidth, window.MinHeight) = (Math.Min(window.MinWidth, room.Width), Math.Min(window.MinHeight, room.Height));
        (window.Width, window.Height) = (Math.Min(window.Width, room.Width), Math.Min(window.Height, room.Height));
        WindowFrame.Hide(window, true);
        // Shown in any case after a while, also when Windows never says that the content is ready.
        var limit = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        void Reveal(object? sender, EventArgs e)
        {
            limit.Stop();
            limit.Tick -= Reveal;
            window.ContentRendered -= Reveal;
            WindowFrame.Hide(window, false);
            window.Activate();
            // The first start on a computer keeps the splash screen until the window has been seen. Later ones look without waiting.
            if (display.Known)
                visible();
            display.Watch(window, display.Known ? () => { } : visible);
        }
        limit.Tick += Reveal;
        window.ContentRendered += Reveal;
        limit.Start();
        window.Show();
    }

    /// <summary>A basket as the seller would fill it, taken as far as the picture needs.</summary>
    private static void Fill(Shell shell, string page)
    {
        var daily = shell.Daily;
        if (page == "request")
            shell.SignIn("prodavac-1");
        foreach (var code in page == "draft" ? ["100102", "300303", "900001"] : new[] { "300303", "400401", "500501", "900001" })
            daily.Sale.Add(daily.Store.Items.Single(i => i.Code == code));
        if (page == "draft")
        {
            daily.Sale.Order();
            var draft = daily.Orders.Draft!;
            (draft.Customer, draft.Contact, draft.Address, draft.Advance) = ("Kupac K (demo)", "[Telefon]", "[Ulica i broj, mesto]", "30.000");
            draft.Lines[0].Note = "Sivi štof 05, noge bukva, dva mala jastuka";
            return;
        }
        (daily.Sale.Lines[1].Quantity, daily.Sale.Lines[2].Quantity, daily.Sale.Lines[2].Discount) = ("2", "4", "10");
        daily.Sale.Payments[0].Text = "80.000";
        if (page is "asked" or "request")
        {
            daily.Sale.Gate.Ask();
            shell.OpenAs(page == "asked" ? "sale" : "requests");
            shell.CloseNotice();
        }
        if (page == "sold")
        {
            daily.Sale.Lines[2].Discount = "";
            daily.Ask = _ => true;
            daily.Sale.Pay();
        }
    }

    /// <summary>A refund as the seller writes it, or as the director sees it.</summary>
    private static void Return(Shell shell, string page)
    {
        shell.SignIn("prodavac-1");
        var form = shell.Daily.Refunds.Form!;
        (form.Entries[0].Text, form.Reason) = ("1", "Kupac je kupio pogrešnu veličinu, roba je neoštećena.");
        if (page == "refund")
            return;
        shell.Daily.Refunds.Ask();
        shell.OpenAs("requests");
        shell.CloseNotice();
    }

    /// <summary>A travel order in the middle of the work.</summary>
    private static void Fill(TravelModel travel, string page)
    {
        switch (page)
        {
            case "trip":
                travel.StartTrip();
                var trip = travel.Trip!;
                (trip.Place, trip.Purpose, trip.LeaveDate, trip.ReturnDate, trip.Estimate, trip.Advance) = ("[Mesto K]", "Pregled salona i dogovor o izložbenim primercima.", "28.12.2026.", "29.12.2026.", "8.500", "10.000");
                (trip.Lodging, trip.ReturnTime) = (trip.Lodgings[1], "16:30");
                break;
            case "settlement":
                travel.Filter = travel.Filters.Single(f => f.Value == TravelFilter.Late);
                travel.StartSettlement();
                var costs = travel.Settlement!;
                costs.Add();
                (costs.Costs[0].Kind, costs.Costs[0].Document, costs.Costs[0].Amount) = (costs.Costs[0].Kinds[2], "Potvrde 1 i 2 (demo)", "1.240");
                costs.Report = "Kuhinja je montirana. Zamenjena su dva fronta.";
                break;
            default:
                travel.Select(travel.Rows.First(r => r.Paper is NexORIS.Demo.VehicleOrder).Paper);
                break;
        }
    }

    private static void Save(FrameworkElement source, string file)
    {
        var content = source is Window window ? (FrameworkElement)window.Content : source;
        var picture = new RenderTargetBitmap((int)(content.ActualWidth + content.Margin.Left + content.Margin.Right) * 2, (int)(content.ActualHeight + content.Margin.Top + content.Margin.Bottom) * 2, 192, 192, PixelFormats.Pbgra32);
        picture.Render(content);
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
        using var stream = File.Create(file);
        encoder.Save(stream);
    }
}
