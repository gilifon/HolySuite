@echo off
REM Maintainer tool -- after checking contests.json by hand, records each contest's rules-page
REM fingerprint, so HolyLogger can warn when a rules page has changed since. Needs Python 3,
REM Visual Studio and an internet connection. Changes only the rules_fingerprint lines.
python "%~dp0update_fingerprints.py" %*
echo.
pause
