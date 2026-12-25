$ErrorActionPreference = 'Stop'
$out = Join-Path $PSScriptRoot 'test-results\app'
& (Join-Path $PSScriptRoot 'build.ps1') -OutputDirectory $out
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
$refs = @('/r:System.dll','/r:System.Core.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Web.Extensions.dll','/r:System.Net.Http.dll')
$files = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'tests') -Filter '*Tests.cs' | Sort-Object Name)
if (!$files.Count) { throw 'No test suites found.' }
foreach ($file in $files) {
    $exe = Join-Path $out ($file.BaseName + '.exe')
    & $compiler /nologo /target:exe /optimize+ /utf8output $refs ('/r:' + (Join-Path $out 'DesktopBuddy.exe')) ('/out:' + $exe) $file.FullName
    if ($LASTEXITCODE -ne 0) { throw ('Test build failed: ' + $file.BaseName) }
    Write-Output ('Running ' + $file.BaseName)
    & $exe $PSScriptRoot
    if ($LASTEXITCODE -ne 0) { throw ('Tests failed: ' + $file.BaseName) }
}
Write-Output ('PASS: ' + $files.Count + ' suites.')
