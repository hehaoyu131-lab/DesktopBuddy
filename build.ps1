param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'bin\Release'))
$ErrorActionPreference = 'Stop'
$projectDir = $PSScriptRoot
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (!(Test-Path -LiteralPath $compiler)) { throw 'Install .NET Framework 4.8 Developer Pack, then run this script again.' }
$sources = @(Get-ChildItem -LiteralPath (Join-Path $projectDir 'src') -Filter '*.cs' | ForEach-Object FullName)
$refs = @('/r:System.dll','/r:System.Core.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Net.Http.dll','/r:System.Web.Extensions.dll')
$resources = @()
foreach ($kind in @('cat','dog','rabbit','bear','boy','girl')) {
    $modelFile = Join-Path $projectDir ('assets\models\' + $kind + '.png')
    if (!(Test-Path -LiteralPath $modelFile)) { throw ('Required character model is missing: ' + $modelFile) }
    $resources += ('/resource:' + $modelFile + ',DesktopBuddy.Models.' + $kind + '.png')
}
& $compiler /nologo /target:winexe /platform:anycpu /optimize+ /utf8output ("/win32manifest:" + (Join-Path $projectDir 'app.manifest')) ("/out:" + (Join-Path $OutputDirectory 'DesktopBuddy.exe')) $refs $resources $sources
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
if ([IO.Path]::GetFullPath($OutputDirectory).TrimEnd('\') -ne [IO.Path]::GetFullPath($projectDir).TrimEnd('\')) {
    Copy-Item -LiteralPath (Join-Path $projectDir 'DesktopBuddy.exe.config') -Destination (Join-Path $OutputDirectory 'DesktopBuddy.exe.config') -Force
    Copy-Item -LiteralPath (Join-Path $projectDir 'LICENSE') -Destination $OutputDirectory -Force
}
Write-Output ('Built ' + (Join-Path $OutputDirectory 'DesktopBuddy.exe'))
