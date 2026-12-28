using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NexORIS.Desktop.Theme;

/// <summary>
/// Decides whether the graphics card or the processor draws the windows, so that nobody has to choose.
/// On some computers the card leaves a window white without any error, so the program looks at its own window on the screen.
/// What worked is remembered for this computer until its graphics, driver or Windows changes.
/// </summary>
/// <param name="file">Three lines: the choice, the computer it is valid for, and how many starts in a row ended before a window was seen.</param>
/// <param name="look">True when the window shows something, false when it is one plain area, null when that cannot be seen now.</param>
internal sealed class Display(string file, string computer, Func<Window, bool?> look)
{
    private const string Card = "card", Processor = "processor";
    /// <summary>A window may need a moment, so it counts as white only after this many looks in a row.</summary>
    private const int Patience = 16;
    /// <summary>One lost start can be a power cut or a closed session. Two in a row are taken for a card that hangs.</summary>
    private const int LostStarts = 2;
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(150);
    private string _choice = "";
    private int _lost;

    public static Display ForThisComputer(string folder) => new(Path.Combine(folder, "display.txt"), Describe(), Look);

    /// <summary>False until a window has been seen on this computer.</summary>
    public bool Known => _choice is Card or Processor;

    /// <summary>Call just before the first window, when everything else is loaded.</summary>
    public void Prepare()
    {
        try
        {
            var lines = File.Exists(file) ? File.ReadAllLines(file) : [];
            if (lines.Length == 3 && lines[1] == computer && int.TryParse(lines[2], out var lost))
                (_choice, _lost) = (lines[0], lost);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Then this start looks as if it were the first.
        }
        if (_lost >= LostStarts)
            Keep(Processor, 0);
        if (_choice == Processor)
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        else
            Keep(_choice, _lost + 1);
    }

    /// <summary>The program ends in order, so this start is not a lost one.</summary>
    public void Leave() => Keep(_choice, 0);

    /// <summary>Looks at the window until it shows something, and hands the drawing to the processor when it stays white.</summary>
    /// <param name="finished">Called once, at the latest after a few seconds.</param>
    public void Watch(Window window, Action finished)
    {
        if (_choice == Processor)
        {
            finished();
            return;
        }
        var (white, looks, switched) = (0, 0, false);
        var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = Pause };
        void Stop(string choice)
        {
            timer.Stop();
            window.Closed -= Closed;
            Keep(choice, 0);
            finished();
        }
        // Closed before anything was decided: the next start looks again.
        void Closed(object? sender, EventArgs e) => Stop(_choice);
        window.Closed += Closed;
        timer.Tick += (_, _) =>
        {
            var seen = look(window);
            looks++;
            white = seen == false ? white + 1 : 0;
            if (seen == true)
                Stop(switched ? Processor : Card);
            else if (white == Patience && !switched)
            {
                (switched, white, looks) = (true, 0, 0);
                RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
                foreach (Window open in Application.Current.Windows)
                    if (PresentationSource.FromVisual(open) is HwndSource { CompositionTarget: { } target })
                        target.RenderMode = RenderMode.SoftwareOnly;
                window.InvalidateVisual();
            }
            else if (looks == 2 * Patience)
                Stop(switched ? "" : _choice);
        };
        timer.Start();
    }

    private void Keep(string choice, int lost)
    {
        if ((choice, lost) == (_choice, _lost))
            return;
        (_choice, _lost) = (choice, lost);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllLines(file, [choice, computer, lost.ToString(CultureInfo.InvariantCulture)]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Without the file the program only looks again at the next start.
        }
    }

    private static string Describe()
    {
        var parts = new List<string> { Environment.OSVersion.Version.ToString(), SystemParameters.IsRemoteSession ? "remote" : "local" };
        var device = new Device { Size = Marshal.SizeOf<Device>() };
        for (var i = 0u; EnumDisplayDevices(null, i, ref device, 0); i++)
        {
            const string machine = @"\Registry\Machine\";
            var key = device.Key.StartsWith(machine, StringComparison.OrdinalIgnoreCase) ? device.Key[machine.Length..] : "";
            using var driver = key.Length > 0 ? Registry.LocalMachine.OpenSubKey(key) : null;
            var name = string.Create(CultureInfo.InvariantCulture, $"{device.Name} {driver?.GetValue("DriverVersion")}");
            if (!parts.Contains(name))
                parts.Add(name);
        }
        return string.Join("; ", parts);
    }

    /// <summary>Counts colors on the screen itself, since the program believes it has drawn also when nothing arrives there.</summary>
    internal static bool? Look(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero || !window.IsVisible || window.WindowState == WindowState.Minimized || !GetClientRect(handle, out var size) || size.Right < 100 || size.Bottom < 100)
            return null;
        var corner = new Point();
        ClientToScreen(handle, ref corner);
        var screen = GetDC(IntPtr.Zero);
        var memory = CreateCompatibleDC(screen);
        var header = new Header { Size = Marshal.SizeOf<Header>(), Width = size.Right, Height = -size.Bottom, Planes = 1, Bits = 32 };
        var bitmap = CreateDIBSection(memory, ref header, 0, out var pixels, IntPtr.Zero, 0);
        var before = SelectObject(memory, bitmap);
        try
        {
            if (bitmap == IntPtr.Zero || !BitBlt(memory, 0, 0, size.Right, size.Bottom, screen, corner.X, corner.Y, 0x00CC0020))
                return null;
            GdiFlush();
            // The edge is left out: Windows 11 rounds the corners, and its frame and the desktop show there.
            var margin = (int)(16 * VisualTreeHelper.GetDpi(window).DpiScaleX);
            // Tiles covered by another window say nothing about this one.
            const int columns = 16, rows = 10;
            var (width, height) = ((size.Right - 2 * margin) / columns, (size.Bottom - 2 * margin) / rows);
            var tiles = new List<HashSet<int>>();
            for (var tile = 0; tile < columns * rows; tile++)
            {
                var (left, top) = (margin + tile % columns * width, margin + tile / columns * height);
                if (!Mine(left, top) || !Mine(left + width - 1, top + height - 1) || !Mine(left + width / 2, top + height / 2))
                    continue;
                var colors = new HashSet<int>();
                for (var y = top; y < top + height; y += 3)
                    for (var x = left; x < left + width; x += 3)
                        colors.Add(Marshal.ReadInt32(pixels, (y * size.Right + x) * 4) & 0xFFFFFF);
                tiles.Add(colors);
            }
            return Judge(tiles, columns * rows);
        }
        finally
        {
            SelectObject(memory, before);
            DeleteObject(bitmap);
            DeleteDC(memory);
            _ = ReleaseDC(IntPtr.Zero, screen);
        }

        bool Mine(int x, int y) => GetAncestor(WindowFromPoint(new Point { X = corner.X + x, Y = corner.Y + y }), 2) == handle;
    }

    /// <summary>
    /// A few tiles with another color prove nothing: a frame counter or a mouse pointer may stand over a white window.
    /// Content is there when at least a tenth of the tiles have more than the color that is the most common one.
    /// </summary>
    internal static bool? Judge(IReadOnlyList<HashSet<int>> tiles, int all)
    {
        if (tiles.Count < all / 2)
            return null;
        var common = tiles.SelectMany(t => t).GroupBy(c => c).MaxBy(g => g.Count())!.Key;
        return tiles.Count(t => t.Count > 1 || !t.Contains(common)) >= all / 10;
    }

    private struct Rect { public int Left, Top, Right, Bottom; }
    private struct Point { public int X, Y; }
    private struct Header { public int Size, Width, Height; public short Planes, Bits; public int Compression, ImageSize, XPels, YPels, Used, Important; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Device
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Adapter;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Name;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevices(string? device, uint number, ref Device result, uint flags);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint kind);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr context);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr context);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr context, ref Header header, uint usage, out IntPtr pixels, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr context, IntPtr thing);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr target, int x, int y, int width, int height, IntPtr source, int fromX, int fromY, uint operation);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr thing);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr context);
}
