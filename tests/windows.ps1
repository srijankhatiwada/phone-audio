# Saves pictures of the app's window in both directions. Never touches Bluetooth; only this PC can reach the test copy.
param([string]$Exe, [string]$OutDir, [string]$Device)
Add-Type -AssemblyName System.Drawing
Add-Type -Namespace W -Name U -MemberDefinition '[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, int f); [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out R r); public struct R { public int l, t, r, b; } [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();'
[void][W.U]::SetProcessDPIAware()
function Shot($p, $name) {
    $p.Refresh(); $r = New-Object W.U+R; [void][W.U]::GetWindowRect($p.MainWindowHandle, [ref]$r)
    $b = New-Object Drawing.Bitmap ($r.r - $r.l), ($r.b - $r.t); $g = [Drawing.Graphics]::FromImage($b); $dc = $g.GetHdc(); [void][W.U]::PrintWindow($p.MainWindowHandle, $dc, 2); $g.ReleaseHdc($dc); $b.Save("$OutDir\$name.png"); $g.Dispose()
}
$work = "$env:TEMP\phoneaudio-shots-$(Get-Random)"; New-Item -ItemType Directory $work | Out-Null
$a = Start-Process $Exe "--test `"$work\n`" --port 47921" -PassThru
$b = Start-Process $Exe "--test `"$work`" --port 47922 --device $Device --reverse" -PassThru
try {
    Start-Sleep 3; Shot $a 'normal'; Shot $b 'scan'
    $url = [IO.File]::ReadAllText("$work\test-url.txt") -split '/p/'
    [void](curl.exe -sk -c "$work\jar" -H 'X-Listen: 1' -d $url[1] "$($url[0])/api/pair")
    $c = Start-Process curl.exe "-sk -m 5 -b `"$work\jar`" -H `"X-Listen: 1`" -o NUL $($url[0])/api/sound" -WindowStyle Hidden -PassThru
    Start-Sleep 2; Shot $b 'playing'
} finally { foreach ($p in $a, $b) { if (-not $p.HasExited) { [void]$p.CloseMainWindow(); if (-not $p.WaitForExit(3000)) { $p.Kill(); "had to be forced to close" } } } }
