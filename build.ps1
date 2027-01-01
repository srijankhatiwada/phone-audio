# Builds PhoneAudio.exe with the C# compiler included in Windows.
$ErrorActionPreference = 'Stop'
$fw   = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$meta = "$env:WINDIR\System32\WinMetadata"
$gac  = "$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL"

$refs = @(
    "$meta\Windows.Foundation.winmd", "$meta\Windows.Devices.winmd", "$meta\Windows.Media.winmd",
    'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll'
)
# Facade assemblies that the WinRT metadata refers to.
foreach ($name in 'System.Runtime', 'System.Threading.Tasks', 'System.Runtime.InteropServices.WindowsRuntime') {
    $refs += (Get-ChildItem "$gac\$name" -Recurse -Filter "$name.dll" | Select-Object -First 1).FullName
}

$cscArgs = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', "/out:$PSScriptRoot\PhoneAudio.exe",
             "/win32manifest:$PSScriptRoot\app.manifest") + ($refs | ForEach-Object { "/r:$_" }) + "$PSScriptRoot\PhoneAudio.cs"
& "$fw\csc.exe" $cscArgs
if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)" }
"Built $PSScriptRoot\PhoneAudio.exe"
