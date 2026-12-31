# Builds Coldfront.exe with the C# compiler included in Windows.
# -Preview <folder> also tests the window there, saves screenshots and the icon. It never touches the fans.
param([string]$Preview)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
function Invoke-Csc { & "$fw\csc.exe" /nologo /utf8output /codepage:65001 /optimize+ /nowarn:0649 @args; if ($LASTEXITCODE) { throw 'Build failed' } }

Invoke-Csc /out:LogicTest.exe Policy.cs Settings.cs Log.cs LogicTest.cs
.\LogicTest.exe
if ($LASTEXITCODE) { throw 'Logic tests failed' }

$common = '/target:winexe', "/lib:$fw,$fw\WPF", '/r:WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll,UIAutomationProvider.dll,UIAutomationTypes.dll,System.Xaml.dll,System.Management.dll,System.Windows.Forms.dll,System.Drawing.dll',
  '/resource:MainWindow.xaml,MainWindow.xaml', 'Policy.cs', 'Settings.cs', 'Log.cs', 'Hardware.cs', 'Controller.cs', 'Visuals.cs', 'App.cs'
if ($Preview) {
  Invoke-Csc /out:Preview.exe /define:PREVIEW @common Preview.cs
  $p = Start-Process .\Preview.exe -ArgumentList "`"$Preview`"" -Wait -PassThru
  Get-Content "$Preview\window-test.txt" -Encoding UTF8
  if ($p.ExitCode) { throw 'Window tests failed' }
  $p = Start-Process .\Preview.exe -ArgumentList "`"$Preview`"", 'memory' -Wait -PassThru
  Get-Content "$Preview\memory-test.txt"
  if ($p.ExitCode) { throw 'Memory test failed' }
  if (-not (Test-Path Coldfront.ico)) { Copy-Item "$Preview\Coldfront.ico" . }
}
# A running exe cannot be overwritten, but it can be renamed.
Remove-Item Coldfront.old-*.exe -ErrorAction SilentlyContinue
if (Test-Path Coldfront.exe) { Move-Item Coldfront.exe "Coldfront.old-$(Get-Date -Format HHmmss).exe" }
Invoke-Csc /out:Coldfront.exe /win32manifest:app.manifest /win32icon:Coldfront.ico '/resource:Coldfront.ico,Coldfront.ico' @common
'Built Coldfront.exe'
