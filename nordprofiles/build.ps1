param([switch]$Test, [switch]$EngineTest, [string]$Preview)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'Windows .NET Framework 4.8 compiler is required.' }
$source = Join-Path $PSScriptRoot 'src'
$files = @(Get-ChildItem -LiteralPath $source -Filter '*.cs' | ForEach-Object FullName)
$references = @('/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Web.Extensions.dll',
    '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll', '/r:Microsoft.CSharp.dll')
$assets = Join-Path $PSScriptRoot 'assets'
$resources = @('ZortVPN.ico', 'TrayOffline.ico', 'TrayOnline.ico' | ForEach-Object {
    '/resource:' + (Join-Path $assets $_) + ',' + $_
})
$app = Join-Path $PSScriptRoot 'ZortVPN.exe'
& $compiler /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 "/out:$app" "/win32manifest:$source\app.manifest" "/win32icon:$assets\ZortVPN.ico" @references @resources @files
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
if ($Test -or $EngineTest -or $Preview) {
    $testPath = Join-Path $PSScriptRoot 'ZortVPN.Tests.exe'
    & $compiler /nologo /target:exe /platform:x64 /codepage:65001 "/out:$testPath" @references @resources @files
    if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
    try {
        $flags = @('--self-test')
        if ($EngineTest) { $flags += '--engine' }
        if ($Preview) { $flags += "--preview=$Preview" }
        & $testPath @flags
        if ($LASTEXITCODE -ne 0) { throw 'Self-test failed.' }
    } finally {
        Remove-Item -LiteralPath $testPath
    }
}
