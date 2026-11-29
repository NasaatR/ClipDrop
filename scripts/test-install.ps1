$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$target = Join-Path $env:RUNNER_TEMP 'ClipDrop-install-test'
$previous = Join-Path $env:RUNNER_TEMP 'ClipDrop-previous-setup.exe'
Invoke-WebRequest 'https://github.com/NasaatR/ClipDrop/releases/download/v0.3.1/ClipDrop_0.3.1_windows-x64_setup.exe' -OutFile $previous
$process = Start-Process $previous -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/DIR=`"$target`"") -Wait -PassThru
if ($process.ExitCode -ne 0) { throw 'Previous release installation failed' }
$data = Join-Path $env:LOCALAPPDATA 'NasaatR/ClipDrop'
New-Item -ItemType Directory -Force $data | Out-Null
$fixture = @{ SchemaVersion = 1; Items = @(@{ Id = [Guid]::NewGuid().ToString('N'); Kind = 'Text'; Title = 'Upgrade reference'; Content = 'Привет — upgrade preserved'; IsPinned = $true }); Settings = @{ DockOpacity = 0; DockSpacing = 0; Theme = 'Light' } } | ConvertTo-Json -Depth 8
[IO.File]::WriteAllText((Join-Path $data 'shelf.json'), $fixture)
$installer = (Get-ChildItem artifacts/release/*_setup.exe).FullName
# No /D: the permanent AppId must reuse the previous installation directory.
$process = Start-Process $installer -ArgumentList '/S' -Wait -PassThru
if ($process.ExitCode -ne 0) { throw "Upgrade failed: $($process.ExitCode)" }
[xml]$props = Get-Content Directory.Build.props
$expected = $props.Project.PropertyGroup.VersionPrefix
if (!(Test-Path "$target/ClipDrop.exe") -or !(Get-Item "$target/ClipDrop.exe").VersionInfo.FileVersion.StartsWith($expected)) { throw 'Previous directory was not updated to the expected version' }
$browserRegistry = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::CurrentUser, [Microsoft.Win32.RegistryView]::Registry32)
$browserSubkey = 'Software\Google\Chrome\NativeMessagingHosts\com.nasaat.clipdrop.downloads'
$browserKey = $browserRegistry.OpenSubKey($browserSubkey)
if ($null -eq $browserKey -or $browserKey.GetValue('') -ne "$target\com.nasaat.clipdrop.downloads.json" -or !(Test-Path "$target/ClipDrop.BrowserHost.exe")) { throw 'Chrome native host was not registered in the installed location' }
$browserKey.Dispose()
$registrations = @(Get-ChildItem 'HKCU:/Software/Microsoft/Windows/CurrentVersion/Uninstall' | Get-ItemProperty | Where-Object { $_.PSChildName -eq '{657DCFD1-3CCB-46E7-9BB1-534F69B57C36}_is1' })
if ($registrations.Count -ne 1) { throw "Expected one installed app, found $($registrations.Count)" }
if ([IO.File]::ReadAllText((Join-Path $data 'shelf.json')) -ne $fixture) { throw 'Installer changed saved user data' }
$app = Start-Process "$target/ClipDrop.exe" -ArgumentList '--background', '--check-startup' -PassThru
try {
    Start-Sleep -Seconds 2
    if ($app.HasExited) { throw 'Updated executable could not load previous data' }
    $show = Start-Process "$target/ClipDrop.exe" -ArgumentList '--show' -Wait -PassThru
    if ($show.ExitCode -ne 0 -or $app.HasExited) { throw 'The installed shortcut failed to wake the existing session' }
    $quit = Start-Process "$target/ClipDrop.exe" -ArgumentList '--quit' -Wait -PassThru
    if ($quit.ExitCode -ne 0 -or !$app.WaitForExit(10000) -or $app.ExitCode -ne 0) { throw 'Updated executable did not exit cleanly' }
} finally { if (!$app.HasExited) { Stop-Process -Id $app.Id -Force } }
$kept = Get-Content (Join-Path $data 'shelf.json') -Raw | ConvertFrom-Json
if ($kept.Items[0].Content -ne 'Привет — upgrade preserved' -or $kept.Settings.DockOpacity -ne 0) { throw 'Upgrade lost contents or zero preferences' }
$recoveryFile = Join-Path $data ('shelf.json.schema-1-before-v' + $kept.SchemaVersion + '.bak')
if ($kept.SchemaVersion -ne 15 -or !(Test-Path $recoveryFile)) { throw 'Schema migration backup was not preserved' }
if ([IO.File]::ReadAllText($recoveryFile) -ne $fixture) { throw 'Migration backup changed the original legacy data' }
function Remove-CheckedInstallation([string]$programFolder) {
    $uninstaller = Join-Path $programFolder 'unins000.exe'
    $process = Start-Process $uninstaller -ArgumentList '/S' -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "Uninstallation failed: $($process.ExitCode)" }
    for ($attempt = 0; $attempt -lt 40 -and (Test-Path $uninstaller); $attempt++) {
        Start-Sleep -Milliseconds 250
    }
    if ((Test-Path "$programFolder/ClipDrop.exe") -or (Test-Path $uninstaller)) { throw 'Uninstall cleanup did not complete' }
    if (!(Test-Path (Join-Path $data 'shelf.json'))) { throw 'Uninstaller removed user data' }
    $key = $browserRegistry.OpenSubKey($browserSubkey)
    if ($null -ne $key) { $key.Dispose(); throw 'Uninstall retained its obsolete native host registration' }
    if (Test-Path ('HKCU:/Software/Microsoft/Windows/CurrentVersion/Uninstall/{657DCFD1-3CCB-46E7-9BB1-534F69B57C36}_is1')) { throw 'Uninstall retained its app registration' }
}

Remove-CheckedInstallation $target
Write-Output 'PASS Historical Inno upgrade preserves the old path and schema-1 data; NSIS uninstall keeps the library.'

# Start a separate Inno installation to test migration, never a downgrade over NSIS.
$recent = Join-Path $env:RUNNER_TEMP 'ClipDrop-1.7-setup.exe'
$recentTarget = Join-Path $env:RUNNER_TEMP 'ClipDrop-recent-install-test'
Invoke-WebRequest 'https://github.com/NasaatR/ClipDrop/releases/download/v1.7/ClipDrop_v1.7_windows-x64_setup.exe' -OutFile $recent
$recentFixture = $fixture | ConvertFrom-Json -AsHashtable
$recentFixture.SchemaVersion = 8
$recentFixture.Items[0].InHistory = $true
$recentFixture.Items[0].HistoryOnly = $false
$recentFixture.Items[0].LastSavedUtc = [DateTimeOffset]::UtcNow.ToString('o')
$recentFixture.Trash = @()
$recentData = $recentFixture | ConvertTo-Json -Depth 8
[IO.File]::WriteAllText((Join-Path $data 'shelf.json'), $recentData)
$process = Start-Process $recent -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/DIR=`"$recentTarget`"") -Wait -PassThru
if ($process.ExitCode -ne 0 -or !(Get-Item "$recentTarget/ClipDrop.exe").VersionInfo.FileVersion.StartsWith('1.7.0')) { throw 'Recent-version upgrade fixture failed' }
$process = Start-Process $installer -ArgumentList '/S' -Wait -PassThru
if ($process.ExitCode -ne 0 -or !(Get-Item "$recentTarget/ClipDrop.exe").VersionInfo.FileVersion.StartsWith($expected)) { throw '1.7 to current version upgrade failed' }
if ([IO.File]::ReadAllText((Join-Path $data 'shelf.json')) -ne $recentData) { throw 'Recent upgrade changed user data' }
$registrations = @(Get-ChildItem 'HKCU:/Software/Microsoft/Windows/CurrentVersion/Uninstall' | Get-ItemProperty | Where-Object { $_.PSChildName -eq '{657DCFD1-3CCB-46E7-9BB1-534F69B57C36}_is1' })
if ($registrations.Count -ne 1 -or $registrations[0].InstallLocation -ne $recentTarget -or $registrations[0].ClipDropInstaller -ne 'NSIS') { throw 'Recent upgrade did not retain one app registration in the existing directory' }
Remove-CheckedInstallation $recentTarget
$browserRegistry.Dispose()
Write-Output 'PASS Recent 1.7 → NSIS upgrade retains one installation, data and the previous install path.'
