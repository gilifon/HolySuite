# STARTS A PRIVATE TEST COPY OF HOLYLOGGER'S MAIN WINDOW IN A SANDBOX AND ACTS AS AN OPERATOR.
#
# NOT part of tools/run-tests.ps1, on purpose: this one opens the real main window on screen.
# Run tools/run-tests.ps1 first - this uses the HolyLogger it built in %TEMP%\HolyLoggerTestBuild.
#
# The copy gets a fake user folder (USERPROFILE / LOCALAPPDATA / APPDATA), so its log database, its
# settings and its holylogger.log are all throwaway files. Radio control, updates, the cluster and
# the UDP listeners are switched off before the window is built. Sim.cs refuses to go on if any of
# the three (database, settings, log file) would land outside the fake folder.
#
# It opens another log, reloads with a callsign typed, deletes QSOs and presses Undo, removes
# duplicates and imports an ADIF file, and after each one checks the table against the database.
# Exit code 0 = every check passed. The report is printed and kept in the fake folder.
if (Get-Process -Name devenv,HolyLogger -ErrorAction SilentlyContinue) { "HolyLogger or Visual Studio is running - not starting"; exit 9 }
$bin = "$env:TEMP\HolyLoggerTestBuild\bin"; $sim = $PSScriptRoot
& "C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" "$sim\HolyLogger.Sim.csproj" /p:Configuration=Debug /p:Platform=x64 "/p:HolyBin=$bin" "/p:IntermediateOutputPath=$env:TEMP\HolyLoggerTestBuild\sobj\\" /nodeReuse:false /m:1 /v:quiet /nologo /clp:ErrorsOnly
if ($LASTEXITCODE -ne 0) { "BUILD FAILED"; exit 8 }
Copy-Item "$bin\HolyLogger.exe.config" "$bin\HolyLogger.Sim.exe.config" -Force
$stamp = Get-Date -Format "HHmmss"; $fake = Join-Path $env:TEMP "HolyLoggerSim\profile-$stamp"
foreach ($d in "AppData\Local","AppData\Roaming","Desktop","Documents") { New-Item -ItemType Directory -Force "$fake\$d" | Out-Null }
$report = "$fake\report.txt"
$psi = New-Object System.Diagnostics.ProcessStartInfo; $psi.FileName = "$bin\HolyLogger.Sim.exe"; $psi.Arguments = "`"$fake`" `"$report`""; $psi.UseShellExecute = $false; $psi.WorkingDirectory = $bin; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
$psi.EnvironmentVariables["USERPROFILE"] = $fake; $psi.EnvironmentVariables["LOCALAPPDATA"] = "$fake\AppData\Local"; $psi.EnvironmentVariables["APPDATA"] = "$fake\AppData\Roaming"
$p = [System.Diagnostics.Process]::Start($psi); $errTask = $p.StandardError.ReadToEndAsync(); $outTask = $p.StandardOutput.ReadToEndAsync()
if (-not $p.WaitForExit(280000)) { try { $p.Kill() } catch {}; "KILLED after 280 s" }
"EXIT=" + $p.ExitCode; "REPORT=$report"
if (Test-Path $report) { Get-Content $report | ForEach-Object { if ($_.Length -gt 420) { $_.Substring(0,420) } else { $_ } } } else { $outTask.Result }
$e = $errTask.Result; if ($e) { "STDERR: " + $e.Substring(0, [Math]::Min(1500, $e.Length)) }
