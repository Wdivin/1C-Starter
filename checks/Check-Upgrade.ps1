param(
    [Parameter(Mandatory)][string]$OldExe,
    [ValidatePattern('^[a-fA-F0-9]{64}$')][string]$GitHubHash,
    [string]$ExampleData,
    [string]$Columns,
    [switch]$Preview
)
$ErrorActionPreference = 'Stop'
if ($Preview -and (!$GitHubHash -or [version](Get-Item -LiteralPath $OldExe).VersionInfo.FileVersion -lt [version]'0.9.1.0')) {
    throw 'The GitHub preview channel requires a starter with channel support and an expected SHA-256.'
}
$release = Join-Path $PSScriptRoot '..\Releases'
$expected = if ($GitHubHash) { $GitHubHash } else { (Get-FileHash -LiteralPath (Join-Path $release 'Starter.exe')).Hash }
$trial = Join-Path $PSScriptRoot ('bin\trial-' + [guid]::NewGuid())
$data = New-Item -Path (Join-Path $trial 'Data') -ItemType Directory -Force
$exe = Join-Path $trial 'Starter.exe'
Copy-Item -LiteralPath $OldExe -Destination $exe
$source = if ($Preview) { 'GitHub:preview' } elseif ($GitHubHash) { 'GitHub' } else { (Resolve-Path $release).Path }
[IO.File]::WriteAllText((Join-Path $data.FullName 'updates.txt'),$source)
$state = Join-Path $data.FullName 'list.json'
[IO.File]::WriteAllText($state,'{"Schema":1,"Bases":[{"Name":"Test","Remote":true,"Server":"test","Catalog":"sample","Version":"8.5","Favorite":true}]}')
if ($ExampleData) {
    $list = Get-Content -Raw -LiteralPath (Join-Path $ExampleData 'list.json') | ConvertFrom-Json
    if (!$list.Check -or !$list.Groups.Count -or !($list.Bases | Where-Object { $_.Favorite -and $_.Cipher })) {
        throw 'Use the synthetic profile from --profile-example.'
    }
    if ([version](Get-Item -LiteralPath $exe).VersionInfo.FileVersion -ge [version]'0.8.0.0') {
        $list.CollapsedGroups = @($list.Groups[0])
        $list.FavoritesCollapsed = $true
        $list.TreeOrder = @($list.Bases | ForEach-Object { 'B:' + $_.Id })
        [array]::Reverse($list.TreeOrder)
        [IO.File]::WriteAllText((Join-Path $data.FullName 'minimize-after-launch.txt'),'on')
    } else {
        $list.PSObject.Properties.Remove('CollapsedGroups')
        $list.PSObject.Properties.Remove('FavoritesCollapsed')
    }
    [IO.File]::WriteAllText($state,($list | ConvertTo-Json -Depth 40))
    $snapshots = New-Item -ItemType Directory -Path (Join-Path $data.FullName 'Lists')
    Copy-Item -LiteralPath (Join-Path $ExampleData 'Lists\Проверка изменений.json') -Destination $snapshots.FullName
}
if ($Columns) { Copy-Item -LiteralPath $Columns -Destination (Join-Path $data.FullName 'columns.json') }
$before = Get-ChildItem -LiteralPath $data.FullName -Recurse -File | Get-FileHash
$previous = (Get-FileHash -LiteralPath $exe).Hash
function Test-StarterWindow {
    param([switch]$WaitForDownload)
    $fileVersion=[version](Get-Item -LiteralPath $exe).VersionInfo.FileVersion
    $version=$fileVersion.ToString(3)
    if ($fileVersion.Revision -gt 0) { $version += "-rc.$($fileVersion.Revision)" }
    $proc = Start-Process -FilePath $exe -WorkingDirectory $trial -WindowStyle Hidden -PassThru
    $null = $proc.WaitForInputIdle(12000)
    $limit = if ($GitHubHash) { 700 } else { 60 }
    for ($i=0; $i -lt $limit; $i++) {
        $proc.Refresh()
        if ($proc.HasExited) {throw 'Unexpected exit.'}
        if ($proc.MainWindowHandle -ne 0 -and (!$WaitForDownload -or (Test-Path (Join-Path $trial '.update\release.json')))) {
            Start-Sleep -Milliseconds 500
            break
        }
        Start-Sleep -Milliseconds 300
    }
    Write-Output $proc.MainWindowTitle
    if ($proc.MainWindowHandle -eq 0) {throw 'No visible window.'}
    if (!$proc.MainWindowTitle.EndsWith($version)) {throw 'Unexpected version in the main window.'}
    # WM_CLOSE now hides the starter. Invoke the Exit button on this test instance.
    Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
    $window = [System.Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)
    $condition = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'Exit')
    $exitButton = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$condition)
    if (!$exitButton -or $exitButton.Current.ProcessId -ne $proc.Id) {throw 'Test instance Exit button not found.'}
    $exitButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    if (-not $proc.WaitForExit(10000)) {throw 'Exit timed out.'}
}
Test-StarterWindow -WaitForDownload
for ($i=0; $i -lt 30; $i++) {
    if (Test-Path -LiteralPath ($exe+'.previous')) {break}
    Start-Sleep -Milliseconds 300
}
if ((Get-FileHash -LiteralPath $exe).Hash -ne $expected) {throw 'Upgrade failed.'}
if ((Get-FileHash -LiteralPath ($exe+'.previous')).Hash -ne $previous) {throw 'Wrong rollback executable.'}
if ([version](Get-Item $exe).VersionInfo.FileVersion -ge [version]'0.9.5.0') {
    for ($i=0; $i -lt 50 -and (Test-Path (Join-Path $trial '.update')); $i++) {Start-Sleep -Milliseconds 200}
    if(Test-Path (Join-Path $trial '.update')){throw 'Staged files remain after exit.'}
    Write-Output 'PASS: stage cleaned before next launch.'
}
Test-StarterWindow
foreach ($item in $before) {
    if ((Get-FileHash -LiteralPath $item.Path).Hash -ne $item.Hash) {throw "Test profile changed: $($item.Path)"}
    Write-Output "Intact: $([IO.Path]::GetRelativePath($data.FullName,$item.Path))"
}
Write-Output 'PASS: signed upgrade and restart with intact test profile.'
Write-Output $exe
