[CmdletBinding()]
param(
    [switch]$Tests,
    [string]$Output
)
$ErrorActionPreference = "Stop"
Set-Location -LiteralPath $PSScriptRoot
$fx = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319"
$csc = Join-Path $fx "csc.exe"
if (!(Test-Path -LiteralPath $csc)) { throw "The Windows .NET Framework 4 compiler wasn't found." }
if (!$Output) { $Output = if ($Tests) {"work\Proofsheet.Tests.exe"} else {"dist\Proofsheet.exe"} }
$null = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $Output)
$arguments = @("/nologo","/langversion:5","/platform:x64","/optimize+","/codepage:65001","/out:$Output","/win32icon:assets\Proofsheet.ico","/win32manifest:assets\Proofsheet.manifest")
foreach ($name in @("WindowsBase", "PresentationCore", "PresentationFramework", "System.Printing", "ReachFramework")) {
    $arguments += "/r:$fx\WPF\$name.dll"
}
foreach ($name in @("System", "System.Core", "System.Xaml", "System.Xml", "System.Drawing", "System.Runtime.Serialization", "System.Windows.Forms","System.IO.Compression","System.IO.Compression.FileSystem")) {
    $arguments += "/r:$fx\$name.dll"
}
$arguments += "/resource:assets\Amalfi.png,Proofsheet.Amalfi.png","/resource:assets\Proofsheet.ico,Proofsheet.Proofsheet.ico"
foreach ($xaml in Get-ChildItem -LiteralPath src -Filter *.xaml) {
    $arguments += "/resource:$($xaml.FullName),Proofsheet.$($xaml.Name)"
}
if ($Tests) {
    $arguments += "/target:exe", "/main:Proofsheet.TestRunner", "/define:TESTS"
    $arguments += (Get-ChildItem -LiteralPath tests -Filter *.cs).FullName
} else {
    $arguments += "/target:winexe", "/main:Proofsheet.Program"
}
$arguments += (Get-ChildItem -LiteralPath src -Filter *.cs).FullName
& $csc @arguments
if ($LASTEXITCODE -ne 0) { throw "Proofsheet compilation failed ($LASTEXITCODE)." }
Get-Item -LiteralPath $Output | Select-Object Name,Length,FullName
