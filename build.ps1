# Builds dist\DropReel.exe with the C# compiler that ships with Windows (.NET Framework 4.8).
# No Visual Studio or .NET SDK needed.  Usage:  powershell -ExecutionPolicy Bypass -File build.ps1
param([string]$Out)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$csc = Join-Path $fw 'csc.exe'
if (-not (Test-Path $csc)) { throw ".NET Framework 4.x compiler not found at $csc" }

$src = Join-Path $root 'src'
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force -Path $dist | Out-Null
if (-not (Test-Path (Join-Path $src 'app.ico'))) { & (Join-Path $root 'tools\make-icon.ps1') | Out-Null }

$refs = @(
    "$fw\WPF\PresentationFramework.dll", "$fw\WPF\PresentationCore.dll", "$fw\WPF\WindowsBase.dll",
    "$fw\System.Xaml.dll", "$fw\System.Xml.dll", "$fw\System.IO.Compression.dll",
    "$fw\System.IO.Compression.FileSystem.dll", "$fw\System.Core.dll"
) | ForEach-Object { "/r:$_" }

$cscArgs = @('/nologo', '/target:winexe', '/optimize+', '/platform:anycpu',
    "/out:$(if ($Out) { $Out } else { "$dist\DropReel.exe" })",
    "/win32icon:$src\app.ico",
    "/win32manifest:$src\app.manifest",
    "/resource:$src\MainWindow.xaml,DropReel.MainWindow.xaml") + $refs + @("$src\Program.cs")

& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
Get-Item $(if ($Out) { $Out } else { "$dist\DropReel.exe" }) | Select-Object FullName, @{ n = 'KB'; e = { [math]::Round($_.Length / 1KB) } }
