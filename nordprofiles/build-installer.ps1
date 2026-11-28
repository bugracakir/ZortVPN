param(
    [Parameter(Mandatory)][string]$WixBin,
    [Parameter(Mandatory)][string]$StageDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$OpenVpnMsi,
    [string]$VerifiedProfilesZip,
    [switch]$SkipIceValidation
)
$ErrorActionPreference = 'Stop'
$project = $PSScriptRoot
$wix = (Resolve-Path -LiteralPath $WixBin).Path
$stage = (New-Item -ItemType Directory -Path $StageDirectory -Force).FullName
$output = (New-Item -ItemType Directory -Path $OutputDirectory -Force).FullName
$installer = Join-Path $project 'installer'
& (Join-Path $project 'build.ps1')

$license = Join-Path $project 'COPYRIGHT.GPL'
if (-not (Test-Path -LiteralPath $license -PathType Leaf)) { $license = Join-Path (Split-Path $project) 'COPYRIGHT.GPL' }
$license = (Resolve-Path -LiteralPath $license).Path
$rtf = [IO.File]::ReadAllText($license).Replace('\', '\\').Replace('{','\{').Replace('}','\}') -replace '\r?\n', ('\par' + [Environment]::NewLine)
[IO.File]::WriteAllText((Join-Path $stage 'License.rtf'), ('{\rtf1\ansi{\fonttbl{\f0 Consolas;}}\f0\fs17 ' + $rtf + '}'))

$source = @(Get-ChildItem -LiteralPath (Join-Path $project 'src') -Filter '*.cs' | ForEach-Object FullName)
$helper = Join-Path $stage 'UserCleanup.exe'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$references = @('/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Web.Extensions.dll',
    '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll', '/r:Microsoft.CSharp.dll')
& $compiler /nologo /platform:x64 /target:winexe /optimize+ /codepage:65001 /main:NordProfiles.UserCleanup "/out:$helper" @references @source (Join-Path $installer 'UserCleanup.cs')
if ($LASTEXITCODE -ne 0) { throw 'User cleanup build failed.' }

$profiles = @()
if ($VerifiedProfilesZip) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $profileStage = (New-Item -ItemType Directory -Path (Join-Path $stage ('verified-' + [Guid]::NewGuid().ToString('N')))).FullName
    $archive = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $VerifiedProfilesZip).Path)
    try {
        $metadata = @($archive.Entries | Where-Object FullName -ceq 'verified-profiles.json')
        if ($metadata.Count -ne 1 -or $metadata[0].Length -gt 1048576) { throw 'Verified profile report is missing or invalid.' }
        $reader = [IO.StreamReader]::new($metadata[0].Open())
        try { $records = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
        $success = 'Ba' + [char]0x015f + 'ar' + [char]0x0131 + 'l' + [char]0x0131
        $warning = 'HTTPS eri' + [char]0x015f + 'ilemedi'
        $seen = @{}
        foreach ($record in @($records)) {
            if ($record.Name -cnotmatch '^[a-z]{2}[0-9]+\.nordvpn\.com\.(tcp|udp)\.ovpn$' -or
                $record.Status -cnotin @($success, $warning) -or $record.Sha256 -cnotmatch '^[A-F0-9]{64}$' -or
                -not $record.VerifiedUtc -or $seen.ContainsKey($record.Name)) { throw 'Invalid verified profile record.' }
            $seen.Add($record.Name, $true)
            $entries = @($archive.Entries | Where-Object FullName -ceq $record.Name)
            if ($entries.Count -ne 1 -or $entries[0].Length -le 0 -or $entries[0].Length -gt 65536) {
                throw "Missing or invalid profile: $($record.Name)"
            }
            $target = Join-Path $profileStage $record.Name
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entries[0], $target)
            if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -cne $record.Sha256) {
                throw "Profile hash mismatch: $($record.Name)"
            }
            $profiles += Get-Item -LiteralPath $target
        }
    } finally { $archive.Dispose() }
}
$profileXml = @('<?xml version="1.0" encoding="utf-8"?>',
    '<Wix xmlns="http://schemas.microsoft.com/wix/2006/wi">', '  <Fragment>',
    '    <ComponentGroup Id="BundledProfiles" Directory="PROFILEFOLDER">')
foreach ($profile in $profiles) {
    if ($profile.Name -notmatch '^[a-z]{2}[0-9]+\.nordvpn\.com\.(tcp|udp)\.ovpn$') {
        throw "Unexpected profile filename: $($profile.Name)"
    }
    $id = 'Profile_' + $profile.BaseName.Replace('.', '_')
    $path = [Security.SecurityElement]::Escape($profile.FullName)
    $profileXml += '      <Component Id="' + $id + '" Guid="*" Win64="yes"><File Source="' + $path + '" KeyPath="yes" /></Component>'
}
$profileXml += @('    </ComponentGroup>', '  </Fragment>', '</Wix>')
$generated = Join-Path $stage 'Profiles.wxs'
[IO.File]::WriteAllLines($generated, $profileXml, [Text.UTF8Encoding]::new($false))

$msi = Join-Path $output 'ZortVPN-Windows-x64.msi'
$productObject = Join-Path $stage 'Product.wixobj'
$profilesObject = Join-Path $stage 'Profiles.wixobj'
$candle = Join-Path $wix 'candle.exe'
$light = Join-Path $wix 'light.exe'
$hasProfiles = [int]($profiles.Count -gt 0)
& $candle -nologo -arch x64 "-dProjectDir=$project" "-dStageDir=$stage" "-dLicensePath=$license" "-dHasProfiles=$hasProfiles" -out $productObject (Join-Path $installer 'Product.wxs')
if ($LASTEXITCODE -ne 0) { throw 'WiX product compilation failed.' }
$objects = @($productObject)
if ($hasProfiles) {
    & $candle -nologo -arch x64 -out $profilesObject $generated
    if ($LASTEXITCODE -ne 0) { throw 'WiX profile compilation failed.' }
    $objects += $profilesObject
}
$validation = @()
if ($SkipIceValidation) { $validation += '-sval' }
& $light -nologo -ext WixUIExtension -cultures:en-us @validation -pdbout (Join-Path $stage 'Product.wixpdb') -out $msi @objects
if ($LASTEXITCODE -ne 0) { throw 'MSI linking failed.' }

if ($OpenVpnMsi) {
    $engine = (Resolve-Path -LiteralPath $OpenVpnMsi).Path
    $signature = Get-AuthenticodeSignature -LiteralPath $engine
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch '(^|,\s*)CN=OpenVPN Inc\.(,|$)') {
        throw 'The OpenVPN dependency must be a valid signed OpenVPN MSI.'
    }
    if ((Get-FileHash -LiteralPath $engine -Algorithm SHA256).Hash -ne 'D050EFADC6CABC4E304EB810DD7FEDFC54B859D34730AB9CDCB22D61EB86AB7A') {
        throw 'The OpenVPN MSI must match the exact version used by the bundle download URL.'
    }
    $bundleObject = Join-Path $stage 'Bundle.wixobj'
    $setup = Join-Path $stage 'ZortVPN-Setup-x64.exe'
    & $candle -nologo -ext WixBalExtension -ext WixUtilExtension "-dOpenVpnMsi=$engine" "-dPackageMsi=$msi" "-dStageDir=$stage" "-dProjectDir=$project" -out $bundleObject (Join-Path $installer 'Bundle.wxs')
    if ($LASTEXITCODE -ne 0) { throw 'WiX bundle compilation failed.' }
    & $light -nologo -ext WixBalExtension -ext WixUtilExtension -pdbout (Join-Path $stage 'Bundle.wixpdb') -out $setup $bundleObject
    if ($LASTEXITCODE -ne 0) { throw 'Bundle linking failed.' }
    Copy-Item -LiteralPath $setup -Destination $output -Force
}
