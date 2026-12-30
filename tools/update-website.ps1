# RENEWS THE WEBSITE FROM THE PROGRAM AS IT IS NOW.
#
#   powershell -ExecutionPolicy Bypass -File tools\update-website.ps1
#
# Run it for every new version, before the website goes online:
#   1. Takes HolyLogger as it was last COMMITTED - so nothing half done gets on the website - and builds it in a
#      temporary folder (safe while Visual Studio is open).
#   2. Opens each window that is on the website, with invented contacts, and draws it.
#   3. Puts the pictures into Website\images and makes the web manual from the program's own manual.
#   4. Writes a page that shows every picture that changed, the old one beside the new one.
# Nothing goes online: that is a separate step, after somebody has looked at the page.
#
# The operator's log, settings and radio are never touched: every window works in a folder of its own, without
# a network, on a desktop that is not seen. The HolyLogger that he runs is not started or closed.
# A picture that cannot be made is kept as it was, and the report says why. Exit code 0 = everything was made.
param(
    [string]$Only = "",          # only the scenes whose name contains this
    [switch]$SkipBuild,          # reuse the last build of HolyLogger
    [switch]$Uncommitted         # the program as it is in this folder now, with changes that are not committed
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$here = Join-Path $PSScriptRoot "website-pictures"
$work = Join-Path $env:TEMP "HolyLoggerWebsite"
$bin = Join-Path $work "fast\bin"; $obj = Join-Path $work "fast\obj"; $pobj = Join-Path $work "fast\pobj"
$run = Join-Path $work ("run-" + (Get-Date -Format "yyyyMMdd-HHmmss"))
$shots = Join-Path $run "pictures"
New-Item -ItemType Directory -Force $bin, $obj, $pobj, $shots | Out-Null

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$msbuild = & $vswhere -latest -prerelease -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
if (-not $msbuild) { Write-Host "MSBuild was not found."; exit 2 }
$edge = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $edge) { Write-Host "Microsoft Edge was not found: it draws the globe."; exit 2 }

# Optimize: as fast as the program of the users. Without it the AI of the CW Decoder falls behind and skips Morse.
$common = @("/p:Configuration=Debug", "/p:Optimize=true", "/p:Platform=x64", "/nodeReuse:false", "/m:1", "/v:quiet", "/nologo", "/clp:ErrorsOnly")
if (-not $SkipBuild -or -not (Test-Path (Join-Path $bin "HolyLogger.exe"))) {
    $source = $root
    if (-not $Uncommitted) {
        $commit = (& git -C $root rev-parse --short HEAD); $source = Join-Path $work "source-$commit"
        if (-not (Test-Path "$source\ready.txt")) {
            Write-Host "Taking the committed version $commit..."
            New-Item -ItemType Directory -Force $source | Out-Null
            & git -C $root archive --format=zip -o "$source.zip" HEAD -- . ":!Research" ":!Website"
            if ($LASTEXITCODE -ne 0) { Write-Host "Git could not give the committed version."; exit 2 }
            Expand-Archive "$source.zip" $source -Force; Remove-Item "$source.zip"
            # Not in git: the libraries, and the two files of the CW Decoder's AI.
            New-Item -ItemType Junction -Path "$source\packages" -Target (Join-Path $root "packages") -Force | Out-Null
            Copy-Item (Join-Path $root "HolyLogger\Data\CwDeep*.bin") "$source\HolyLogger\Data"
            Set-Content "$source\ready.txt" $commit
        }
    }
    Write-Host "Building HolyLogger..."
    & $msbuild (Join-Path $source "HolyLogger\HolyLogger.csproj") @common "/p:OutputPath=$bin\\" "/p:IntermediateOutputPath=$obj\\"
    if ($LASTEXITCODE -ne 0) { Write-Host "HolyLogger did not build."; exit 2 }
}
Write-Host "Building the picture tool..."
& $msbuild (Join-Path $here "Pictures.csproj") @common "/p:HolyBin=$bin" "/p:IntermediateOutputPath=$pobj\\"
if ($LASTEXITCODE -ne 0) { Write-Host "The picture tool did not build."; exit 2 }
Copy-Item (Join-Path $bin "HolyLogger.exe.config") (Join-Path $bin "HolyLogger.Tests.exe.config") -Force

# A desktop of its own: no window comes up in front of the operator, and none takes his keys.
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class HiddenDesktop {
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Start { public int cb; public string r, desk, t; public int x, y, w, h, cx, cy, fa, fl; public short sw, cb2; public IntPtr r2, i, o, e; }
  [StructLayout(LayoutKind.Sequential)] struct Info { public IntPtr p, t; public int pid, tid; }
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateDesktop(string n, IntPtr a, IntPtr b, int f, uint acc, IntPtr s);
  [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr d);
  [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcess(string a, string c, IntPtr p, IntPtr t, bool i, int f, IntPtr e, string d, ref Start s, out Info pi);
  [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
  [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr h, uint c);
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
  public static bool Run(string command, string folder, uint ms) {
    string name = "HolyWebsite" + DateTime.Now.Ticks; IntPtr d = CreateDesktop(name, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
    if (d == IntPtr.Zero) return false;
    var s = new Start { desk = name }; s.cb = Marshal.SizeOf(typeof(Start)); Info p;
    if (!CreateProcess(null, command, IntPtr.Zero, IntPtr.Zero, false, 0x08000000, IntPtr.Zero, folder, ref s, out p)) { CloseDesktop(d); return false; }
    bool ended = WaitForSingleObject(p.p, ms) == 0; if (!ended) TerminateProcess(p.p, 9);
    CloseHandle(p.p); CloseHandle(p.t); CloseDesktop(d); return ended;
  }
}
'@

$real = @{ USERPROFILE = $env:USERPROFILE; LOCALAPPDATA = $env:LOCALAPPDATA; APPDATA = $env:APPDATA }
$scenes = "front", "tour", "layout", "cluster", "cluster-tall", "decoder", "decoder-low", "workshop", "fixer", "radio-setup" | Where-Object { $_ -like "*$Only*" }
foreach ($scene in $scenes) { foreach ($try in 1..5) {
    Write-Host "Drawing: $scene"
    $out = Join-Path $shots $scene; $box = Join-Path $run "box-$scene-$try"
    New-Item -ItemType Directory -Force $out, "$box\AppData\Local\4Z1KD\HolyLogger", "$box\AppData\Roaming", "$box\Desktop", "$box\Documents" | Out-Null
    # The list of countries, so that nothing has to be downloaded.
    Get-ChildItem "$($real.LOCALAPPDATA)\4Z1KD\HolyLogger" -Filter "cty.dat*" -ErrorAction SilentlyContinue | Copy-Item -Destination "$box\AppData\Local\4Z1KD\HolyLogger"
    try {
        $env:USERPROFILE = $box; $env:LOCALAPPDATA = "$box\AppData\Local"; $env:APPDATA = "$box\AppData\Roaming"
        $ended = [HiddenDesktop]::Run("`"$bin\HolyLogger.Tests.exe`" `"$box`" `"$out`" `"$here\data`" $scene", $bin, 240000)
        if (-not $ended) { Add-Content "$out\said.txt" "PROBLEM It did not end by itself" }
    }
    finally { foreach ($k in $real.Keys) { Set-Item "env:$k" $real[$k] } }

    # Only the CW Decoder may try again: it really reads the Morse, and not every time without a mistake.
    if ($scene -like "decoder*" -and $try -lt 5 -and (Select-String -Path "$out\said.txt" -Pattern "read the demo Morse cleanly" -Quiet)) {
        Copy-Item "$out\said.txt" "$run\$scene-try$try.txt"; Remove-Item "$out\*.txt", "$out\*.png"; Write-Host "  once more"; continue
    }

    if (Test-Path "$out\map.html") {
        # The globe, exactly as big as its place in the window.
        $m = (Get-Content "$out\places.txt" | Where-Object { $_ -like "map *" }) -split " "
        $w = [math]::Ceiling([int]$m[3] / 2); $h = [math]::Ceiling([int]$m[4] / 2)
        Set-Content "$out\frame.html" "<body style=`"margin:0`"><iframe src=`"map.html`" width=`"$w`" height=`"$h`" style=`"border:0;display:block`"></iframe>" -Encoding ASCII
        $url = "file:///" + ("$out\frame.html" -replace "\\", "/")
        $draw = @("--headless=new", "--disable-gpu", "--no-first-run", "--user-data-dir=`"$run\edge`"", "--force-device-scale-factor=2", "--window-size=$($w + 200),$($h + 200)", "--hide-scrollbars", "--virtual-time-budget=4000", "--screenshot=`"$out\map.png`"", "`"$url`"")
        Start-Process $edge -ArgumentList $draw -Wait -WindowStyle Hidden
    }
    break
} }

Write-Host "Making the web manual..."
& python (Join-Path $PSScriptRoot "build-web-manual.py"); $manual = $LASTEXITCODE
Write-Host "Joining and comparing the pictures..."
& python (Join-Path $here "join.py") $shots (Join-Path $root "Website") (Join-Path $run "what-changed.html")
$code = $LASTEXITCODE
Write-Host ""; Write-Host "What changed: $run\what-changed.html"
if ($manual -ne 0) { Write-Host "The web manual was NOT made."; exit 1 }
exit $code
