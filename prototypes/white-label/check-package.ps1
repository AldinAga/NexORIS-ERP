<#
  Packs the prototype as it is sent to people, starts it from the unpacked ZIP the way they do, and looks at its window.
  The user interface tests never do this: they create the windows themselves, without the splash screen and the start file.
  Fails when the window stays blank. Leaves the ZIP and a picture of each start in -Output, and prints how long each start took.
#>
param([string]$Output = "$env:TEMP\nexoris-package", [int]$Starts = 4, [int]$Limit = 60)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
Remove-Item $Output -Recurse -Force -ErrorAction SilentlyContinue
$folder = "$Output\build\NexORIS-ERP-prototip"
New-Item -ItemType Directory $folder | Out-Null
dotnet publish "$here\NexORIS.Desktop" -c Release -r win-x64 --self-contained -o "$folder\program" -v q
if ($LASTEXITCODE) { throw 'The program was not built.' }
Remove-Item "$folder\program\*.pdb"
Copy-Item "$here\Pokreni NexORIS.cmd" $folder
Compress-Archive $folder "$Output\NexORIS-ERP-prototip.zip"
Expand-Archive "$Output\NexORIS-ERP-prototip.zip" "$Output\unpacked"

Add-Type -AssemblyName System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Native {
  public struct Rect { public int Left, Top, Right, Bottom; }
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr w, out Rect r);
  [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr w, ref Rect p);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
'@
[void][Native]::SetProcessDPIAware()

# What is on the screen is counted, not what the program believes it has drawn.
function Get-Look([IntPtr]$window, [string]$file) {
    $size = New-Object Native+Rect; [void][Native]::GetClientRect($window, [ref]$size)
    $corner = New-Object Native+Rect; [void][Native]::ClientToScreen($window, [ref]$corner)
    if ($size.Right -lt 900) { return 0 }  # The splash screen, or nothing yet.
    $picture = New-Object Drawing.Bitmap $size.Right, $size.Bottom
    $pen = [Drawing.Graphics]::FromImage($picture)
    $pen.CopyFromScreen($corner.Left, $corner.Top, 0, 0, $picture.Size)
    $seen = @{}
    for ($x = 4; $x -lt $picture.Width; $x += 37) { for ($y = 4; $y -lt $picture.Height; $y += 5) { $seen[$picture.GetPixel($x, $y).ToArgb()] = 1 } }
    if ($file) { $picture.Save($file) }
    $pen.Dispose(); $picture.Dispose()
    $seen.Count
}

"Processors: $env:NUMBER_OF_PROCESSORS; graphics: $((Get-CimInstance Win32_VideoController).Name -join ', ')"
$choice = "$env:LOCALAPPDATA\NexORIS.Prototype\display.txt"
Remove-Item $choice -ErrorAction SilentlyContinue  # The first start is the first one on this computer.
for ($n = 1; $n -le $Starts; $n++) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    & "$Output\unpacked\NexORIS-ERP-prototip\Pokreni NexORIS.cmd"
    $opened = 0; $colors = 0; $front = $false
    try {
        while ($colors -lt 10) {
            if ($clock.Elapsed.TotalSeconds -gt $Limit) { throw "The window is blank after $Limit seconds." }
            Start-Sleep -Milliseconds 40
            $program = Get-Process NexORIS.Desktop -ErrorAction SilentlyContinue | Select-Object -First 1
            if (-not $program -or $program.MainWindowHandle -eq [IntPtr]::Zero) { continue }
            if (-not $front -and $program.MainWindowTitle -like '*|*') {
                $opened = $clock.ElapsedMilliseconds; $front = $true
                [void][Native]::SetWindowPos($program.MainWindowHandle, [IntPtr](-1), 0, 0, 0, 0, 0x43)  # In front, same place and size, not activated.
            }
            $colors = Get-Look $program.MainWindowHandle
        }
        $visible = $clock.ElapsedMilliseconds
        Start-Sleep -Seconds 3
        $program.Refresh()
        $colors = Get-Look $program.MainWindowHandle "$Output\window-$n.png"
        "Start ${n}: window after $opened ms, content after $visible ms, then $colors colors, responding $($program.Responding)"
        if ($colors -lt 10) { throw 'The content disappeared again.' }
        $kept = Get-Content $choice
        "  drawn by the $($kept[0]) on: $($kept[1])"
        if ($kept[0] -ne 'card' -or $kept[2] -ne '0') { throw 'The window is seen here, so the choice should be the card and no start should count as lost.' }
    }
    finally { Get-Process NexORIS.Desktop -ErrorAction SilentlyContinue | Where-Object Path -like "$Output\*" | Stop-Process; Start-Sleep -Milliseconds 500 }
}
'The content of the window is visible.'
