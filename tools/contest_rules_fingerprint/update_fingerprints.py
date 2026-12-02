# MAINTAINER TOOL - builds and runs the fingerprint tool, then writes each contest's
# "rules_fingerprint" into HolyLogger/contests.json right after its "rules_url" line.
# Edits only those lines: the rest of the file keeps its exact layout. Run it after checking the
# list by hand against the sponsors' rules pages, and set metadata.last_updated to that day.
import os, re, subprocess, sys, glob
here = os.path.dirname(os.path.abspath(__file__))
repo = os.path.abspath(os.path.join(here, '..', '..'))
cj = os.path.join(repo, 'HolyLogger', 'contests.json')
src = os.path.join(repo, 'HolyLogger', 'Contests', 'RulesCheck.cs')
exe = os.path.join(os.environ.get('TEMP', here), 'contest_rules_fingerprint.exe')
cands = glob.glob(r'C:\Program Files\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\Roslyn\csc.exe') + \
        glob.glob(r'C:\Program Files (x86)\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\Roslyn\csc.exe')
if not cands: sys.exit('Visual Studio C# compiler (Roslyn csc.exe) not found')
subprocess.check_call([cands[0], '-nologo', '-out:' + exe, '-r:System.Net.Http.dll',
                       os.path.join(here, 'Program.cs'), src])
out = subprocess.run([exe, cj], capture_output=True, text=True, encoding='utf-8').stdout
fp = {}
for line in out.splitlines():
    parts = line.split('\t')
    if len(parts) == 3:
        print('%-28s %-18s %s' % tuple(parts))
        fp[parts[0]] = parts[1]
raw = open(cj, 'rb').read().decode('utf-8')
nl = '\r\n' if '\r\n' in raw else '\n'
def fix(block):
    m = re.search(r'"id":\s*"([^"]+)"', block)
    if not m or m.group(1) not in fp: return block
    block = re.sub(r',\r?\n[ \t]*"rules_fingerprint":\s*"[^"]*"', '', block)
    return re.sub(r'(\r?\n([ \t]*)"rules_url":\s*(?:null|"[^"]*"))',
                  lambda r: r.group(1) + ',' + nl + r.group(2) + '"rules_fingerprint": "' + fp[m.group(1)] + '"',
                  block, count=1)
# One contest object at a time: split on the "id" lines.
parts = re.split(r'(?=\{\s*\r?\n\s*"id":)', raw)
new = ''.join(fix(p) for p in parts)
open(cj, 'wb').write(new.encode('utf-8'))
print('contests.json updated')
