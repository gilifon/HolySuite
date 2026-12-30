"""Makes Website/manual.html from the program's own manual, HolyLogger/Help/UserManual.md.

Run it again after every change of the manual, so the web page and the program say the same:
    python tools/build-web-manual.py
The text is never edited here. Only the ORDER of the chapters is for the web: a new user reads from the top.
A chapter that is not in GROUPS is not lost: it goes under "More".
"""
import html, re, shutil, struct
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
HELP = ROOT / 'HolyLogger' / 'Help'
SITE = ROOT / 'Website'

GROUPS = [
    ('First steps', ['Connecting your radio', 'Radio Setup', 'Date, Time and Frequency: Auto or Manual',
                     'The View menu', "Choosing the log table's columns", 'S Meter', 'Screen size']),
    ('On the air', ['Cluster alerts', 'CW Decoder', 'Repeating a message', 'Record QSO and PLAY',
                    'Antenna Rotator', 'Satellite Mode', 'A sound when a QSO is saved', 'The sound browser']),
    ('Your log', ['Importing an ADIF file', 'Exporting an ADIF file', 'Log Fixer',
                  'Searching by country in the Log Workshop', 'LoTW and a callsign with a /', 'Paper QSL cards']),
    ('Your computers', ['Google Drive Sync', 'Backups and Restore', 'Profile', 'UDP Ports Manager']),
    ('Contact', ['HolyLogger On The Air', 'Writing to the developers']),
]


def slug(text):
    return re.sub(r'[^a-z0-9]+', '-', text.lower().replace("'", '')).strip('-')


def inline(text):
    text = html.escape(text, quote=False)
    text = re.sub(r'\*\*(.+?)\*\*', r'<strong>\1</strong>', text)
    return re.sub(r'https?://[^\s<]*[^\s<.,;:)]', lambda m: f'<a href="{m[0]}">{m[0]}</a>', text)


def picture(alt, name):
    source = HELP / 'Images' / name
    width, height = struct.unpack('>II', source.read_bytes()[16:24])
    shutil.copyfile(source, SITE / 'images' / name)
    alt = html.escape(alt)
    return (f'<figure><img src="images/{name}" width="{width}" height="{height}" loading="lazy" alt="{alt}">'
            f'<figcaption>{alt}</figcaption></figure>')


def body(lines):
    out, kind, paragraph = [], None, []

    def flush():
        if paragraph:
            out.append('<p>' + inline(' '.join(paragraph)) + '</p>')
            paragraph.clear()

    def close():
        nonlocal kind
        if kind:
            out.append(f'</{kind}>')
            kind = None

    for line in lines:
        image = re.fullmatch(r'!\[(.*)\]\((.+)\)', line)
        item = re.match(r'(?:(-)|(\d+)\.) (.+)', line)
        if not line:
            flush()                     # a list goes on over an empty line: a picture may stand between its steps
        elif item:
            flush()
            want = 'ul' if item[1] else 'ol'
            if kind != want:
                close()
                kind = want
                # the steps after a picture keep their numbers
                out.append('<ul>' if want == 'ul' else '<ol>' if item[2] == '1' else f'<ol start="{item[2]}">')
            elif item[2] == '1':
                out.append('</ol><ol>')
            out.append('<li>' + inline(item[3]) + '</li>')
        else:
            close()
            if image:
                flush()
                out.append(picture(image[1], image[2]))
            elif line.startswith('### '):
                flush()
                out.append('<h4>' + inline(line[4:]) + '</h4>')
            else:
                paragraph.append(line)
    flush()
    close()
    return '\n'.join(out)


def read():
    chapters = {}
    for line in (HELP / 'UserManual.md').read_text(encoding='utf-8-sig').splitlines():
        line = line.strip()
        if line.startswith('# '):
            sections = chapters[line[2:]] = [(None, [])]
        elif line.startswith('## '):
            sections.append((line[3:], []))
        else:
            sections[-1][1].append(line)
    return chapters


def chapter(title, sections):
    top = slug(title)
    out = [f'<article id="{top}">', f'<h2>{inline(title)}</h2>']
    names = [name for name, _ in sections if name]
    if len(names) > 2:
        out.append('<ul class="inside">' + ''.join(
            f'<li><a href="#{top}--{slug(n)}">{inline(n)}</a></li>' for n in names) + '</ul>')
    for name, lines in sections:
        if name:
            out.append(f'<section id="{top}--{slug(name)}"><h3>{inline(name)}</h3>\n{body(lines)}</section>')
        elif any(lines):
            out.append(f'<section>{body(lines)}</section>')
    return '\n'.join(out + ['</article>'])


chapters = read()
known = [t for _, titles in GROUPS for t in titles]
for title in known:
    if title not in chapters:
        raise SystemExit(f'No chapter "{title}" in the manual. Correct GROUPS.')
extra = [t for t in chapters if t not in known]
groups = GROUPS + ([('More', extra)] if extra else [])

menu = ''.join(f'<h2>{g}</h2><ul>' + ''.join(f'<li><a href="#{slug(t)}">{inline(t)}</a></li>' for t in titles)
               + '</ul>' for g, titles in groups)
text = '\n'.join(chapter(t, chapters[t]) for _, titles in groups for t in titles)

ids = re.findall(r' id="([^"]+)"', text)
if len(ids) != len(set(ids)):
    raise SystemExit('Two headings have the same address.')

page = f'''<!DOCTYPE html>
<!-- Made by tools/build-web-manual.py from the program's own manual. Do not edit this file by hand. -->
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>HolyLogger User Manual</title>
<meta name="description" content="The User Manual of HolyLogger: connecting your radio, the Cluster, the CW Decoder, your log, Google Drive Sync and more.">
<link rel="icon" href="images/crown.png">
<link rel="stylesheet" href="style.css">
<link rel="stylesheet" href="manual.css">
</head>
<body class="manual">
<a class="skip" href="#text">Skip to the manual</a>
<header>
  <a class="brand" href="index.html"><img src="images/crown.png" alt="" width="40" height="40">HolyLogger</a>
  <nav aria-label="Main">
    <div id="links">
      <a href="index.html#features">Features</a>
      <a href="index.html#start">Get started</a>
      <a href="manual.html" aria-current="page">Manual</a>
      <a href="index.html#questions">Questions</a>
      <a href="index.html#contact">Contact</a>
    </div>
    <a class="button small" href="index.html#download">Download</a>
    <button class="menu" type="button" aria-label="Menu" aria-expanded="false" aria-controls="links"><svg viewBox="0 0 24 24" width="28" height="28" aria-hidden="true"><path d="M3 6h18M3 12h18M3 18h18" stroke="currentColor" stroke-width="2.5" stroke-linecap="round"/></svg></button>
  </nav>
</header>
<div class="title"><div class="wrap">
  <h1>User Manual</h1>
  <form id="find" role="search"><label for="words">Search the manual</label>
  <input id="words" type="search" autocomplete="off" placeholder="For example: backup"></form>
</div></div>
<div class="wrap book">
  <details id="chapters" open><summary>Chapters</summary><nav aria-label="Chapters">{menu}</nav></details>
  <main id="text">
  <div id="found" hidden><span role="status"></span>
    <button type="button" id="prev">&#9650; Previous</button><button type="button" id="next">&#9660; Next</button>
    <button type="button" id="clear" aria-label="Close the search" title="Close the search">&#10005;</button></div>
{text}
  </main>
</div>
<footer><div class="wrap">
  <p><strong>HolyLogger</strong><br>Design and code: Dan <a href="https://www.qrz.com/db/4z5sl">4Z5SL</a> and Gil <a href="https://www.qrz.com/db/4z1kd">4Z1KD</a></p>
  <p>Did you not find it here?<br><a href="index.html#contact">Write to us</a></p>
</div></footer>
<script src="menu.js"></script>
<script src="manual.js"></script>
</body>
</html>
'''
(SITE / 'manual.html').write_text(page, encoding='utf-8', newline='\n')
print(f'{len(chapters)} chapters, {len(ids)} headings' + (f'; under More: {extra}' if extra else ''))
