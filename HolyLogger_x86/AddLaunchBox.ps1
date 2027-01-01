# ADD A "LAUNCH HOLYLOGGER" BOX TO THE INSTALLER'S LAST PAGE (his request, 2026-12-10).
#
# Run it on the MSI after every build, before the MSI is copied or published:
#   powershell -ExecutionPolicy Bypass -File HolyLogger_x86\AddLaunchBox.ps1 HolyLogger_x86\Release\HolyLogger_x86.msi
#
# Why a script: the Visual Studio Installer Projects tool has no "launch when done" option, but the MSI
# format has everything needed. An MSI is a small database; this adds to its tables, with Windows' own
# installer engine (WindowsInstaller.Installer):
#   - a ticked box "Launch HolyLogger" on FinishedForm (the "Installation Complete" page),
#     hidden on the "successfully removed" page, the same way that page hides its own install text;
#   - a step that starts the HolyLogger.exe that was just installed, without waiting for it;
#   - the Close button runs that step first when the box is ticked, then closes the installer.
# HolyLogger then starts as the user who ran the installer (the last page runs as that user).
# It also tells Windows not to make a restore point for the install (MSIFASTINSTALL, see below), and to prepare
# HolyLogger for a faster start (PrepareHolyLogger, see below).
# Running the script twice changes nothing the second time.

param([Parameter(Mandatory = $true)][string]$Msi)
$ErrorActionPreference = 'Stop'
$Msi = (Resolve-Path $Msi).Path

$installer = New-Object -ComObject WindowsInstaller.Installer
function Invoke-Com($obj, [string]$name, [string]$kind, $argList) { $obj.GetType().InvokeMember($name, $kind, $null, $obj, $argList) }

$db = Invoke-Com $installer 'OpenDatabase' 'InvokeMethod' @($Msi, 1)   # 1 = open for changes

function Get-Rows([string]$sql) {
    $view = Invoke-Com $db 'OpenView' 'InvokeMethod' @($sql)
    [void](Invoke-Com $view 'Execute' 'InvokeMethod' $null)
    $rows = @()
    while (($r = Invoke-Com $view 'Fetch' 'InvokeMethod' $null) -ne $null) {
        $n = Invoke-Com $r 'FieldCount' 'GetProperty' $null
        $cells = @(); for ($k = 1; $k -le $n; $k++) { $cells += Invoke-Com $r 'StringData' 'GetProperty' @($k) }
        $rows += , $cells
    }
    [void](Invoke-Com $view 'Close' 'InvokeMethod' $null)
    return , $rows
}
function Invoke-Sql([string]$sql) {
    $view = Invoke-Com $db 'OpenView' 'InvokeMethod' @($sql)
    [void](Invoke-Com $view 'Execute' 'InvokeMethod' $null)
    [void](Invoke-Com $view 'Close' 'InvokeMethod' $null)
}

# NO WINDOWS RESTORE POINT (his OK, 2026-12-15). Windows made one before every HolyLogger install: 18 of
# the 31 seconds after Install, with nothing moving on screen. HolyLogger installs only its own files and
# the log has its own daily backup, so it protects nothing here. MSIFASTINSTALL=1 skips just that step;
# Windows still makes restore points for its own updates and other programs.
if ((Get-Rows "SELECT Property FROM Property WHERE Property='MSIFASTINSTALL'").Count -eq 0) {
    Invoke-Sql "INSERT INTO Property (Property, Value) VALUES ('MSIFASTINSTALL', '1')"
    [void](Invoke-Com $db 'Commit' 'InvokeMethod' $null)
    "No restore point: set in $Msi."
}

# The installed program, found by its file name (the key is made by the build and changes).
$exe = Get-Rows "SELECT File FROM File WHERE FileName='HOLYLO~1.EXE|HolyLogger.exe'"
if ($exe.Count -ne 1) { throw "HolyLogger.exe found $($exe.Count) times in the MSI's File table (expected 1)." }
$exeKey = $exe[0][0]

# A FASTER START (his OK, 2027-01-01). A .NET program is turned into machine code again at every start. Windows' own
# ngen.exe does it once and keeps the result: measured on his PC, 4.0 s to the main window became 2.9 s. It
# needs about 20 s, so the installer starts it at the very end and does not wait. If it fails, HolyLogger runs as before.
#   3298 = 34 (run a program by its path) + 64 (ignore its exit code) + 128 (do not wait) + 1024 (in the part of the
#          install that changes the computer) + 2048 (with the installer's rights, not the user's)
#   3170 = the same, but waits: on a removal the result is thrown away before the files go. Not when a new version
#          replaces this one (UPGRADINGPRODUCTCODE) - that one has just asked for its own.
if ((Get-Rows "SELECT Action FROM CustomAction WHERE Action='PrepareHolyLogger'").Count -eq 0) {
    $ngen = '"[WindowsFolder]Microsoft.NET\Framework64\v4.0.30319\ngen.exe"'
    Invoke-Sql "INSERT INTO CustomAction (Action, Type, Source, Target) VALUES ('PrepareHolyLogger', 3298, 'TARGETDIR', '$ngen install ""[#$exeKey]"" /nologo /silent')"
    Invoke-Sql "INSERT INTO CustomAction (Action, Type, Source, Target) VALUES ('ForgetHolyLogger', 3170, 'TARGETDIR', '$ngen uninstall ""[#$exeKey]"" /nologo /silent')"
    Invoke-Sql "INSERT INTO InstallExecuteSequence (Action, Condition, Sequence) VALUES ('PrepareHolyLogger', 'NOT REMOVE', 6590)"
    Invoke-Sql "INSERT INTO InstallExecuteSequence (Action, Condition, Sequence) VALUES ('ForgetHolyLogger', 'REMOVE=""ALL"" AND NOT UPGRADINGPRODUCTCODE', 3490)"
    [void](Invoke-Com $db 'Commit' 'InvokeMethod' $null)
    "Faster start: added to $Msi."
}

$already = Get-Rows "SELECT Control FROM Control WHERE Dialog_='FinishedForm' AND Control='LaunchCheckBox'"
if ($already.Count -gt 0) {
    "Launch box already in $Msi - nothing to do."
    return
}

# Ticked by default: the box's property starts as "1".
Invoke-Sql "INSERT INTO Property (Property, Value) VALUES ('LAUNCHHOLYLOGGER', '1')"
Invoke-Sql "INSERT INTO CheckBox (Property, Value) VALUES ('LAUNCHHOLYLOGGER', '1')"

# The box: below "has been successfully installed" (that text block ends at 201), above the
# Windows Update note (starts at 216). 3 = visible + enabled. Same font as the page's own text.
Invoke-Sql ("INSERT INTO Control (Dialog_, Control, Type, X, Y, Width, Height, Attributes, Property, Text, Control_Next) " +
            "VALUES ('FinishedForm', 'LaunchCheckBox', 'CheckBox', 18, 198, 300, 15, 3, 'LAUNCHHOLYLOGGER', " +
            "'{\VSI_MS_Sans_Serif13.0_0_0}Launch HolyLogger', 'BannerText')")
# Into the Tab order, straight after Close.
Invoke-Sql "UPDATE Control SET Control_Next='LaunchCheckBox' WHERE Dialog_='FinishedForm' AND Control='CloseButton'"
# Shown after an install, hidden after a removal - as the page's own BodyText / BodyTextRemove are.
Invoke-Sql "INSERT INTO ControlCondition (Dialog_, Control_, Action, Condition) VALUES ('FinishedForm', 'LaunchCheckBox', 'Show', 'REMOVE=""""')"
Invoke-Sql "INSERT INTO ControlCondition (Dialog_, Control_, Action, Condition) VALUES ('FinishedForm', 'LaunchCheckBox', 'Hide', 'REMOVE<>""""')"

# The step: type 210 = 18 (run an EXE that this MSI installed) + 64 (ignore its exit code)
# + 128 (start it and do not wait), so the installer closes at once.
Invoke-Sql "INSERT INTO CustomAction (Action, Type, Source, Target) VALUES ('LaunchHolyLogger', 210, '$exeKey', '')"

# Close: start HolyLogger first (only when ticked, only after an install), then close as before.
Invoke-Sql "UPDATE ControlEvent SET Ordering=2 WHERE Dialog_='FinishedForm' AND Control_='CloseButton' AND Event='EndDialog'"
Invoke-Sql ("INSERT INTO ControlEvent (Dialog_, Control_, Event, Argument, Condition, Ordering) " +
            "VALUES ('FinishedForm', 'CloseButton', 'DoAction', 'LaunchHolyLogger', 'LAUNCHHOLYLOGGER=""1"" AND REMOVE=""""', 1)")

[void](Invoke-Com $db 'Commit' 'InvokeMethod' $null)
"Launch box added to $Msi (HolyLogger.exe key $exeKey)."
