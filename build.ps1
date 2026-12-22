param([switch] $TestOnly, [switch] $SetupOnly)
$ErrorActionPreference = "Stop"
Set-Location -LiteralPath $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$flags = @('/nologo', '/optimize+', '/platform:x64', '/codepage:65001', '/r:System.Web.Extensions.dll', '/r:Microsoft.CSharp.dll', '/r:System.ServiceProcess.dll')
$metadata = Join-Path $env:WINDIR 'System32\WinMetadata'
$flags += @("/lib:$metadata", '/r:Windows.Foundation.winmd', '/r:Windows.Networking.winmd', '/r:System.Runtime.dll',
    '/r:System.Runtime.WindowsRuntime.dll', '/r:System.Runtime.InteropServices.WindowsRuntime.dll')
$common = @('src\InternetBlock.cs','src\Updates.cs','src\AppAlerts.cs','src\WindowsUsage.cs','src\Models.cs','src\Networks.cs','src\Capture.cs','src\Storage.cs','src\Ledger.cs')
$expected = @{
    'WinDivert-source-2.2.2.zip' = '65EC79C9E6AFA99F648A3F4D1F6DB794640B40D0B65BD438770EA503EE14ECB7'
    'WinDivert.dll' = 'C1E060EE19444A259B2162F8AF0F3FE8C4428A1C6F694DCE20DE194AC8D7D9A2'
    'WinDivert64.sys' = '8DA085332782708D8767BCACE5327A6EC7283C17CFB85E40B03CD2323A90DDC2'
}
foreach ($name in $expected.Keys) {
    if ((Get-FileHash "vendor\$name").Hash -ne $expected[$name]) { throw "Unexpected binary: $name" }
}
New-Item -ItemType Directory -Path work,dist -Force | Out-Null
Copy-Item vendor\WinDivert.dll work
& $compiler @flags /out:work\Checks.exe @common tests\Checks.cs
if ($LASTEXITCODE) { throw 'Compile failed' }
& .\work\Checks.exe
if ($LASTEXITCODE) { throw 'Checks failed' }
if ($TestOnly) { return }

$flags += @('/target:winexe', '/win32icon:src\NetScope.ico', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Xaml.dll',
    "/r:$framework\WPF\PresentationCore.dll", "/r:$framework\WPF\PresentationFramework.dll", "/r:$framework\WPF\WindowsBase.dll",
    '/resource:src\Dashboard.xaml,Dashboard.xaml', '/resource:vendor\WinDivert.dll,WinDivert.dll',
    '/resource:vendor\WinDivert64.sys,WinDivert64.sys', '/resource:vendor\LICENSE,WinDivert-LICENSE.txt', '/resource:LICENSE,LICENSE.txt', '/resource:NOTICE.txt,NOTICE.txt')
& $compiler @flags /out:dist\NetScope-Setup.exe @common src\Language.cs src\Theme.cs src\AlertDialog.cs src\Setup.cs src\Service.cs src\Program.cs src\Dashboard.cs src\SmoothScroll.cs src\RuleDialog.cs
if ($LASTEXITCODE) { throw 'Application compilation failed' }
if (!$SetupOnly) { Copy-Item dist\NetScope-Setup.exe dist\NetScope.exe -Force }
Get-Item dist\NetScope-Setup.exe | Select-Object FullName,Length
