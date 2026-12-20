param(
    [Parameter(Mandatory)][string]$OldExe,
    [ValidatePattern('^[a-fA-F0-9]{64}$')][string]$GitHubHash
)
$ErrorActionPreference = 'Stop'
$release = Join-Path $PSScriptRoot '..\Releases'
$expected = if ($GitHubHash) { $GitHubHash } else { (Get-FileHash -LiteralPath (Join-Path $release 'Starter.exe')).Hash }
$trial = Join-Path $PSScriptRoot ('bin\trial-' + [guid]::NewGuid())
$data = New-Item -Path (Join-Path $trial 'Data') -ItemType Directory -Force
$exe = Join-Path $trial 'Starter.exe'
Copy-Item -LiteralPath $OldExe -Destination $exe
$source = if ($GitHubHash) { 'GitHub' } else { (Resolve-Path $release).Path }
[IO.File]::WriteAllText((Join-Path $data.FullName 'updates.txt'),$source)
$state = Join-Path $data.FullName 'list.json'
[IO.File]::WriteAllText($state,'{"Schema":1,"Bases":[{"Name":"Test","Remote":true,"Server":"test","Catalog":"sample","Version":"8.5","Favorite":true}]}')
$before = (Get-FileHash -LiteralPath $state).Hash
function Test-StarterWindow {
    $proc = Start-Process -FilePath $exe -WorkingDirectory $trial -WindowStyle Hidden -PassThru
    $null = $proc.WaitForInputIdle(12000)
    $limit = if ($GitHubHash) { 700 } else { 60 }
    for ($i=0; $i -lt $limit; $i++) {
        $proc.Refresh()
        if ($proc.HasExited) {throw 'Unexpected exit.'}
        if ($proc.MainWindowHandle -ne 0 -and (Test-Path (Join-Path $trial '.update\release.json'))) {
            Start-Sleep -Milliseconds 500
            break
        }
        Start-Sleep -Milliseconds 300
    }
    Write-Output $proc.MainWindowTitle
    if ($proc.MainWindowHandle -eq 0) {throw 'No visible window.'}
    # WM_CLOSE now hides the starter. Invoke the Exit button on this test instance.
    Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
    $window = [System.Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)
    $condition = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'Exit')
    $exitButton = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$condition)
    if (!$exitButton -or $exitButton.Current.ProcessId -ne $proc.Id) {throw 'Test instance Exit button not found.'}
    $exitButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    if (-not $proc.WaitForExit(10000)) {throw 'Exit timed out.'}
}
Test-StarterWindow
for ($i=0; $i -lt 30; $i++) {
    if (Test-Path -LiteralPath ($exe+'.previous')) {break}
    Start-Sleep -Milliseconds 300
}
if ((Get-FileHash -LiteralPath $exe).Hash -ne $expected) {throw 'Upgrade failed.'}
Test-StarterWindow
if ((Get-FileHash -LiteralPath $state).Hash -ne $before) {throw 'Test profile changed.'}
Write-Output 'PASS: signed upgrade and restart with intact test profile.'
Write-Output $exe
