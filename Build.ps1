param([version]$Version)
$ErrorActionPreference = "Stop"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
$env:DOTNET_CLI_HOME = Join-Path $PSScriptRoot '.sdk'
$env:NUGET_PACKAGES = Join-Path $PSScriptRoot '.packages'
$project = Join-Path $PSScriptRoot 'src/Starter.csproj'
$output = Join-Path $PSScriptRoot 'Portable'
$properties = @()
if ($Version) { $properties += "-p:Version=$Version" }
dotnet publish $project -c Release -r win-x64 --self-contained true --disable-build-servers -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:NuGetAudit=true -p:NuGetAuditMode=all -o $output @properties
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
if (Test-Path (Join-Path $PSScriptRoot '.keys/release.pk8')) { & (Join-Path $PSScriptRoot 'Sign.ps1') }
