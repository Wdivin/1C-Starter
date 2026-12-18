param([switch]$Init,[string]$ExePath)
$ErrorActionPreference = 'Stop'
$keyDir = Join-Path $PSScriptRoot '.keys'
$privateFile = Join-Path $keyDir 'release.pk8'
$publicFile = Join-Path $PSScriptRoot 'src/PublicKey.cs'
$signer = [Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve+NamedCurves]::nistP256)
try {
    if ($Init) {
        if ((Test-Path $privateFile) -or (Test-Path $publicFile)) { throw 'Keys already exist.' }
        [IO.Directory]::CreateDirectory($keyDir) | Out-Null
        [IO.File]::WriteAllBytes($privateFile,$signer.ExportPkcs8PrivateKey())
        $pub = [Convert]::ToBase64String($signer.ExportSubjectPublicKeyInfo())
        [IO.File]::WriteAllText($publicFile,('namespace Starter; static class PublicKey { public const string Value = "' + $pub + '"; }'))
        return
    }
    $read = 0
    if ($env:STARTER_RELEASE_KEY) {
        $signer.ImportPkcs8PrivateKey([Convert]::FromBase64String($env:STARTER_RELEASE_KEY), [ref]$read)
        $env:STARTER_RELEASE_KEY = $null
        $pub = [Convert]::ToBase64String($signer.ExportSubjectPublicKeyInfo())
        if (-not [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'src/GitHubKey.cs')).Contains($pub)) { throw 'Unexpected signing key.' }
    } else {
        $signer.ImportPkcs8PrivateKey([IO.File]::ReadAllBytes($privateFile), [ref]$read)
    }
    $exe = if ($ExePath) { (Resolve-Path -LiteralPath $ExePath).Path } else { Join-Path $PSScriptRoot 'Portable/Starter.exe' }
    $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileVersion
    $hash = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash
    $sig = $signer.SignData([Text.Encoding]::UTF8.GetBytes("$version|$hash"),[Security.Cryptography.HashAlgorithmName]::SHA256)
    $manifest = @{ Version=$version; Hash=$hash; Signature=[Convert]::ToBase64String($sig) } | ConvertTo-Json
    $dest = Join-Path $PSScriptRoot 'Releases'
    [IO.Directory]::CreateDirectory($dest) | Out-Null
    Copy-Item -LiteralPath $exe -Destination $dest -Force
    [IO.File]::WriteAllText((Join-Path $dest 'release.json'),$manifest)
} finally { $signer.Dispose() }
