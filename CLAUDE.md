# HolySuite / HolyLogger - rules for every session

## Talking to the user
- Short answers: 1-2 plain sentences, yes/no first. No lists or paths unless asked.
- Never guess. Check the code, data or log first; otherwise say "I don't know" and ask.
- Never use the word "distinct" (in replies or app text) - say "different".
- On-screen text: short, simple words. The reasoning goes in code comments.

## Where to work
- Work ONLY in C:\Dev\HolySuite-x64, branch x64-cw-decode (64-bit). 32-bit is on hold.
- Never edit or mention the Dropbox clone (D:\Dropbox\...\HolySuite).
- Other sessions work in this folder too: run `git status` first; commit only your own files.

## Running and building
- Never start or close HolyLogger - the user runs it.
- Tests: `powershell -ExecutionPolicy Bypass -File tools\run-tests.ps1 [-Only Name]`.
  It builds to %TEMP% and is safe while Visual Studio is open. In tests use TestDb.New(), never GetInstance().
- Never kill MSBuild nodes that belong to Visual Studio (devenv).
- Heavy benches run at Idle priority.
- Installer: MSI only (never Inno/NSIS). WhatsNew.txt keeps all history - never trim it.

## Committing
- Propose -> he approves -> fix -> he checks -> commit + push -> next. One thing at a time.
- Commit only after he has checked, unless he says "commit".

## UI rules
- No text below font size 16; make the window bigger instead.
- More rows or bigger font: raise the window's Height AND MinHeight.
- Every new window: WindowBounds.Attach(win, "Key") so it remembers its place.
- Never set a window's Left/Top (two monitors; SystemParameters.WorkArea is the primary only).
  The one exception is View > Reset Window Layout, which he asked for.
- Never set Owner = this from the MainWindow constructor (it can block startup).
- New log / Log Workshop columns go at the far right.
- After changing a message box, check that its text does not clip.
- Never suggest in a message an action the dialog itself cannot do.

## Data rules
- ADIF: official fields only - never APP_HOLYLOGGER_* private fields.
- His live settings: %LOCALAPPDATA%\4Z1KD\HolyLogger\settings.json; the log is holylogger.log in the same folder.
  For a freeze, read the FREEZE lines in holylogger.log first.
- The active profile is applied at every start: a setting he changed but did not save to the
  profile comes back as the profile has it.
