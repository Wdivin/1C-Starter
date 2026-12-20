param([guid]$MountSession = [guid]::Empty)
$ErrorActionPreference = 'Stop'
$mount = $MountSession -ne [guid]::Empty
if (!$mount) { $MountSession = [guid]::NewGuid() }
$test = Join-Path $PSScriptRoot ('bin\disk-' + $MountSession.ToString('N'))
$label = 'Starter-' + $MountSession.ToString('N').Substring(0,12)
$image = Join-Path $test 'empty.vhdx'
$ready = Join-Path $test 'ready.txt'
$done = Join-Path $test 'done.txt'
$log = Join-Path $test 'mount.log'
if ($mount) {
    # Only create and mount an unused, bounded image. Never select a physical disk number.
    try {
        if (Test-Path -LiteralPath $image) { throw 'Image already exists.' }
        if ($image -match '[^\x20-\x7e]') { throw 'DiskPart fixture requires an ASCII test path.' }
        $commands = Join-Path $test 'create.txt'
        [IO.File]::WriteAllText($commands, ('create vdisk file="' + $image + '" maximum=64 type=expandable'), [Text.Encoding]::ASCII)
        & "$env:SystemRoot\System32\diskpart.exe" /s $commands | Out-File -LiteralPath $log
        if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $image)) {throw 'VHD creation failed.'}
        $mounted = Mount-DiskImage -ImagePath $image -PassThru
        $disk = $mounted | Get-Disk
        if (@($disk).Count -ne 1 -or $disk.IsBoot -or $disk.IsSystem -or $disk.Size -ne 64MB -or
            $disk.PartitionStyle -ne 'RAW' -or $disk.BusType -ne 'File Backed Virtual' -or
            $mounted.ImagePath -ne $image) { throw "Unexpected image properties: $($disk.BusType), $($disk.PartitionStyle), $($disk.Size)" }
        $initialized = $disk | Initialize-Disk -PartitionStyle MBR -PassThru
        $part = $initialized | New-Partition -UseMaximumSize -AssignDriveLetter
        if (!$part.DriveLetter -or $part.Size -gt 64MB -or $part.DiskNumber -ne ($mounted | Get-Disk).Number) {throw 'Wrong partition.'}
        $vol = Format-Volume -Partition $part -FileSystem NTFS -NewFileSystemLabel $label -Confirm:$false
        if ($vol.FileSystemLabel -ne $label -or $vol.Size -gt 64MB) {throw 'Unexpected volume.'}
        [IO.File]::WriteAllText($ready, [string]$vol.DriveLetter)
        for ($i=0; $i -lt 600 -and !(Test-Path -LiteralPath $done); $i++) { Start-Sleep -Milliseconds 250 }
    } catch {
        $_ | Out-String | Add-Content -LiteralPath $log -Encoding Unicode
        exit 1
    } finally {
        if ($mounted) {
            Dismount-DiskImage -ImagePath $image
            if ((Get-DiskImage -ImagePath $image).Attached) {throw 'Image still attached.'}
            [IO.File]::WriteAllText((Join-Path $test 'detached.txt'),'yes')
        }
    }
    exit 0
}
$runner = Join-Path $PSScriptRoot 'bin\Release\net10.0-windows\Checks.exe'
if (!(Test-Path -LiteralPath $runner)) {throw 'Build checks in Release first.'}
New-Item -ItemType Directory -Path $test | Out-Null
$test
$argsForMount = @('-NoProfile','-NonInteractive','-File',('"' + $PSCommandPath + '"'),'-MountSession',$MountSession.ToString())
$admin = Start-Process -FilePath "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -ArgumentList $argsForMount -Verb RunAs -WindowStyle Hidden -PassThru
try {
    for ($i=0; $i -lt 360 -and !$admin.HasExited -and !(Test-Path -LiteralPath $ready); $i++) { Start-Sleep -Milliseconds 250 }
    if (!(Test-Path -LiteralPath $ready)) {
        if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log -Tail 15 }
        throw 'The test volume did not mount.'
    }
    $letter = [IO.File]::ReadAllText($ready)
    if ($letter -notmatch '^[A-Z]$') { throw 'Invalid test drive.' }
    & $runner --full-disk ($letter + ':\') $label
    if ($LASTEXITCODE -ne 0) {throw 'Disk test failed.'}
} finally {
    [IO.File]::WriteAllText($done,'done')
    if (!$admin.WaitForExit(30000)) {throw 'VHD cleanup still pending.'}
    if (Test-Path -LiteralPath (Join-Path $test 'detached.txt')) {
        'OK  isolated VHD detached'
        if ($admin.ExitCode -eq 0) {Remove-Item -LiteralPath $image}
    } else {Write-Warning "Check mount log in $test"}
}
if ($admin.ExitCode -ne 0) {throw 'The VHD helper did not finish successfully.'}
