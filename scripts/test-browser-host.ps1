#Requires -Version 5.1
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path $PSScriptRoot -Parent
$origin = 'chrome-extension://iedbmkchlbjjabmopniipnffmdjdpmmn/'
$profileId = [Guid]::NewGuid().ToString('D')
$tempRoot = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }
$work = Join-Path $tempRoot "ClipDrop host $profileId"
$windowsHost = [Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT
if ($windowsHost) {
    $executable = Join-Path $root 'artifacts/publish/ClipDrop.BrowserHost.exe'
    $dataRoot = [Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)
} else {
    # Exercise the same framing on Linux with the Release apphost and a private catalog.
    $executable = Join-Path $root 'src/ClipDrop.BrowserHost/bin/Release/net10.0-windows/ClipDrop.BrowserHost'
    $dataRoot = $work
}
if (![IO.File]::Exists($executable)) { throw "Build the native host first: $executable" }
$catalog = Join-Path $dataRoot "NasaatR/ClipDrop/browser-downloads/$profileId.json"
$fixture = Join-Path $work 'Пример — browser host.txt'
$wirePath = if ($windowsHost) { $fixture } else { 'C:' + $fixture }
$utf8 = [Text.UTF8Encoding]::new($false, $true)

function Send-Native([string]$caller, [byte[]]$bytes) {
    # .NET Framework has Arguments and the three-argument Stream.Write overload.
    # This protocol test passes exactly one fixed, whitespace-free Chrome origin.
    if ($caller -cnotmatch '^chrome-extension://[a-p]{32}/$') { throw 'Unexpected test origin' }
    $info = [Diagnostics.ProcessStartInfo]::new($executable)
    $info.UseShellExecute = $false
    $info.Arguments = $caller
    if (!$windowsHost) { $info.EnvironmentVariables['XDG_DATA_HOME'] = $dataRoot }
    $info.RedirectStandardInput = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $output = [IO.MemoryStream]::new()
    # .NET Framework 4.x creates StandardInput with AutoFlush=true using Console.InputEncoding.
    # On a UTF-8 (CP 65001) console, Encoding.UTF8 emits a 3-byte BOM before our binary length header.
    $restoreInputEncoding = $null
    if ($windowsHost -and [Console]::InputEncoding.GetPreamble().Length -gt 0) {
        $restoreInputEncoding = [Console]::InputEncoding
        [Console]::InputEncoding = $utf8
    }
    try {
        $process = [Diagnostics.Process]::Start($info)
    } finally {
        if ($null -ne $restoreInputEncoding) { [Console]::InputEncoding = $restoreInputEncoding }
    }
    try {
        $stdoutTask = $process.StandardOutput.BaseStream.CopyToAsync($output)
        $stderrTask = $process.StandardError.ReadToEndAsync()
        $pipe = $process.StandardInput.BaseStream
        if ($bytes.Length -gt 0) {
            $prefix = [BitConverter]::GetBytes([uint32]$bytes.Length)
            $pipe.Write($prefix, 0, $prefix.Length)
            $pipe.Write($bytes, 0, $bytes.Length)
            $pipe.Flush()
        }
        $pipe.Close()
        if (!$process.WaitForExit(20000)) { throw 'Native host did not exit' }
        if (!$stdoutTask.Wait(5000) -or !$stderrTask.Wait(5000)) { throw 'Native host pipes did not close' }
        return @{ Code = $process.ExitCode; Bytes = $output.ToArray(); Error = $stderrTask.Result }
    } finally {
        if (!$process.HasExited) { $process.Kill() }
        $process.Dispose()
        $output.Dispose()
    }
}

function Read-Reply($reply, [int]$expectedCode) {
    if ($reply.Code -ne $expectedCode -or $reply.Bytes.Length -lt 5 -or $reply.Error) {
        throw "Native host pipe failed: $($reply.Code), $($reply.Error)"
    }
    $length = [BitConverter]::ToUInt32($reply.Bytes, 0)
    if ($length -ne $reply.Bytes.Length - 4) { throw 'Native response has an incorrect byte frame' }
    $result = $utf8.GetString($reply.Bytes, 4, [int]$length) | ConvertFrom-Json
    if ($result.ok -ne ($expectedCode -eq 0)) { throw 'Unexpected native response status' }
    return $result
}

[void][IO.Directory]::CreateDirectory($work)
try {
    [IO.File]::WriteAllText($fixture, 'Original bytes retained')
    $now = [DateTimeOffset]::UtcNow.ToString('o')
    $payload = @{ version = 1; type = 'downloads'; profileId = $profileId; revision = 1; capturedUtc = $now; files = @(@{ path = $wirePath; completedUtc = $now }) }
    $message = $payload | ConvertTo-Json -Depth 5 -Compress
    $result = Read-Reply (Send-Native $origin ($utf8.GetBytes($message))) 0
    if (!$result.changed -or ![IO.File]::Exists($catalog)) { throw 'Native host did not persist the new profile' }
    $saved = [IO.File]::ReadAllText($catalog, $utf8)
    if (($saved | ConvertFrom-Json).files[0].path -cne $wirePath) { throw 'Unicode path changed in transit' }
    $reply = Send-Native 'chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/' ([byte[]]::new(0))
    if ($reply.Code -ne 2 -or $reply.Bytes.Length -ne 0 -or [IO.File]::ReadAllText($catalog) -cne $saved) {
        throw 'Native host accepted an unlisted extension origin'
    }
    $payload.revision = '7'
    $stringRevision = $payload | ConvertTo-Json -Depth 5 -Compress
    $payload.revision = 7
    $payload.files[0].path = 'C:/bad:stream'
    $badPath = $payload | ConvertTo-Json -Depth 5 -Compress
    foreach ($bad in @(
        '{broken',
        ('{"revision":7,' + $message.Substring(1)),
        ('{"url":"https://example.invalid/",' + $message.Substring(1)),
        $stringRevision,
        $badPath
    )) {
        $null = Read-Reply (Send-Native $origin ($utf8.GetBytes($bad))) 1
        if ([IO.File]::ReadAllText($catalog) -cne $saved) { throw 'Malformed native input changed a usable snapshot' }
    }
    $null = Read-Reply (Send-Native $origin ([byte[]](0x7B, 0x22, 0xFF, 0x22, 0x7D))) 1
    if ([IO.File]::ReadAllText($catalog) -cne $saved) { throw 'Malformed UTF-8 changed the catalog' }
    $replay = Read-Reply (Send-Native $origin ($utf8.GetBytes($message))) 0
    if ($replay.changed -or [IO.File]::ReadAllText($catalog) -cne $saved) { throw 'Replayed revision was not idempotent' }
    $payload.revision = 2
    $payload.files = @()
    $paused = Read-Reply (Send-Native $origin ($utf8.GetBytes(($payload | ConvertTo-Json -Depth 5 -Compress)))) 0
    if (!$paused.changed -or ([IO.File]::ReadAllText($catalog) | ConvertFrom-Json).files.Count -ne 0) { throw 'Pause failed to clear the profile' }
    if ([IO.File]::ReadAllText($fixture) -cne 'Original bytes retained') { throw 'Original fixture changed' }
    Write-Output "PASS PowerShell $($PSVersionTable.PSVersion) native host UTF-8 framing, origin, validation, replay and pause."
} finally {
    Remove-Item -LiteralPath $catalog, $fixture -Force -ErrorAction SilentlyContinue
    if (!$windowsHost) {
        foreach ($folder in @('NasaatR/ClipDrop/browser-downloads', 'NasaatR/ClipDrop', 'NasaatR')) {
            $path = Join-Path $work $folder
            if ([IO.Directory]::Exists($path)) { [IO.Directory]::Delete($path) }
        }
    }
    [IO.Directory]::Delete($work)
}
