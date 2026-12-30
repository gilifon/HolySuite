"""Makes the website's pictures from the drawn windows, and a page that shows what changed.

Run by tools/update-website.ps1:  join.py <folder of the scenes> <Website folder> <report page>
A picture replaces the old one only when its scene ended well. "Before" is always the last committed website, so the
report shows everything that is new since then, also after several runs. One that shows the same stays as committed.
"""
import base64, html, io, re, subprocess, sys
from pathlib import Path
from PIL import Image, ImageChops, ImageDraw

SHOTS, SITE, REPORT = Path(sys.argv[1]), Path(sys.argv[2]), Path(sys.argv[3])
IMAGES = SITE / 'images'
PLACES = Path(__file__).parent / 'data' / 'tour-places.txt'   # where the arrows of the tour picture point
MAX_WIDTH = 2600


def said(scene):
    f = SHOTS / scene / 'said.txt'
    return f.read_text(encoding='utf-8-sig', errors='replace').splitlines() if f.exists() else []


def good(*scenes):
    """None when all of them ended well, else what went wrong. Not drawn this time: 'skip'."""
    for s in scenes:
        if not (SHOTS / s).exists():
            return 'skip'
        t = said(s)
        bad = [x[8:] for x in t if x.startswith('PROBLEM ')]
        if bad or 'DONE' not in t:
            return bad[0] if bad else 'The window did not finish'
    return None


def places(scene):
    out = {}
    for line in (SHOTS / scene / 'places.txt').read_text(encoding='utf-8-sig').splitlines():
        name, *n = line.split()
        out.setdefault(name, []).append(tuple(map(int, n)))
    return out


def shot(scene, name):
    return Image.open(SHOTS / scene / (name + '.png')).convert('RGBA')


def main_window(scene):
    """The window with the globe in its place."""
    m = shot(scene, 'main')
    x, y, w, h = places(scene)['map'][0]
    globe = shot(scene, 'map').crop((0, 0, w, h))
    if len(globe.getcolors(1 << 24) or [0] * 99) < 50:
        raise ValueError('The globe was not drawn')
    m.paste(globe, (x, y))
    return m


def front():
    return main_window('front')


def tour():
    m = main_window('tour')
    # The list of callsigns, narrower and a little to the left, so that it does not cover the S meter.
    a = shot('tour', 'list')
    w = 172
    n = Image.new('RGBA', (w, a.height))
    n.paste(a.crop((0, 0, w - 8, a.height)), (0, 0))
    n.paste(a.crop((a.width - 8, 0, a.width, a.height)), (w - 8, 0))
    x, y, bw, bh = places('tour')['TB_DXCallsign'][0]
    m.paste(n, (x + 86, y), n)
    _, top, _, h = places('tour')['map'][0]
    return m.crop((0, 0, m.width, top + h + 2))


def layout():
    m, p, c, k = main_window('layout'), shot('cluster-tall', 'panel'), shot('cluster-tall', 'cluster'), shot('decoder-low', 'decoder')
    edge, gap = 36, 6
    w, h = 2 * edge + p.width + m.width + c.width + 2 * gap, 2 * edge + k.height + gap + m.height
    o = Image.new('RGB', (w, h))
    d = ImageDraw.Draw(o)
    for y in range(h):
        d.line((0, y, w, y), fill=tuple(int(a + (b - a) * y / h) for a, b in zip((52, 84, 140), (24, 44, 92))))
    x, top = edge, edge + k.height + gap
    o.paste(k, (edge + p.width + gap, edge), k)
    for i in (p, m, c):
        o.paste(i, (x, top), i)
        x += i.width + gap
    return o


def on_grey(im):
    """Without the empty edge that the frame of Windows leaves at the right and at the bottom."""
    box = im.getbbox()
    o = Image.new('RGB', im.size, (240, 240, 240))
    o.paste(im, (0, 0), im)
    return o.crop(box)


def short(im):
    """Without the empty part at the bottom."""
    last = ImageChops.difference(im, Image.new('RGB', im.size, im.getpixel((im.width - 6, im.height - 6)))).convert('L').point(lambda v: 255 if v > 24 else 0)
    return im.crop((0, 0, im.width, min(im.height, last.crop((8, 0, im.width - 8, im.height - 8)).getbbox()[3] + 24)))


def fixer():
    p = places('fixer')
    first, last = p['column:Edit'][0], p['column:DX_Locator'][0]
    row = p['row'][1]
    return on_grey(shot('fixer', 'fixer').crop((first[0], first[1], last[0] + last[2], row[1] + row[3])))


# file, scenes it is made of, how, how many pixels of it stand for one on the page
PICTURES = [
    ('main-window', ['front'], front, 2),
    ('factory-layout-cw', ['layout', 'cluster-tall', 'decoder-low'], layout, 2),
    ('layout-menu', ['layout'], lambda: shot('layout', 'menu'), 2),
    ('main-window-tour', ['tour'], tour, 2),
    ('cluster', ['cluster'], lambda: shot('cluster', 'cluster'), 2),
    ('cw-decoder', ['decoder'], lambda: shot('decoder', 'decoder'), 2),
    ('control-panel', ['cluster'], lambda: shot('cluster', 'panel'), 2),
    ('radio-setup', ['radio-setup'], lambda: short(on_grey(shot('radio-setup', 'radio-setup'))), 2),
    ('log-workshop', ['workshop'], lambda: on_grey(shot('workshop', 'workshop')), 2),
    ('log-fixer', ['fixer'], fixer, 2),
]


def flat(im):
    o = Image.new('RGB', im.size, (255, 255, 255))
    o.paste(im.convert('RGBA'), (0, 0), im.convert('RGBA'))
    return o


def places_that_differ(old, new):
    """Boxes round what is not the same. Whole picture when the size is another one."""
    if old.size != new.size:
        return [(0, 0) + new.size]
    d = ImageChops.difference(flat(old), flat(new)).convert('L').point(lambda v: 255 if v > 24 else 0)
    if not d.getbbox():
        return []
    # On a coarse grid, and touching squares together: a few boxes and not a thousand.
    s = 24
    cells = {(x, y) for y in range(0, d.height, s) for x in range(0, d.width, s) if d.crop((x, y, min(x + s, d.width), min(y + s, d.height))).getbbox()}
    boxes = []
    while cells:
        todo = [cells.pop()]
        x0 = y0 = 1 << 30
        x1 = y1 = 0
        while todo:
            x, y = todo.pop()
            x0, y0, x1, y1 = min(x0, x), min(y0, y), max(x1, x + s), max(y1, y + s)
            for dx in (-s, 0, s):
                for dy in (-s, 0, s):
                    c = (x + dx, y + dy)
                    if c in cells:
                        cells.remove(c)
                        todo.append(c)
        boxes.append((x0, y0, min(x1, d.width), min(y1, d.height)))
    return boxes


def still(name, im):
    """For comparing only: without what moves in the CW Decoder. The strip and the waterfall never stop at the same
    dot, and the last line turns from thin to bold letter by letter."""
    where = {'cw-decoder': ('decoder', 0, 0), 'factory-layout-cw': ('decoder-low', None, 36)}.get(name)
    if not where:
        return im
    scene, left, top = where
    p, w, full = places(scene), shot(scene, 'decoder').width, im.width
    if left is None:
        left = 36 + shot('cluster-tall', 'panel').width + 6
        full = 2 * 36 + 2 * 6 + sum(shot(s, n).width for s, n in (('cluster-tall', 'panel'), ('layout', 'main'), ('cluster-tall', 'cluster')))
    k = im.width / full
    (x, y, sw, sh), (tx, ty, tw, th) = p['strip'][0], p['text'][0]
    o = flat(im)
    d = ImageDraw.Draw(o)
    for a, b, c, e in ((x, y, x + sw, y + sh), (x + sw, y - 4, w - 6, ty + th + 20), (tx, ty + th - 104, tx + tw, ty + th)):
        d.rectangle(((left + a) * k, (top + b) * k, (left + c) * k, (top + e) * k), fill=(128, 128, 128))
    return o


def as_page_picture(im):
    b = io.BytesIO()
    im = im.convert('RGB')
    im.thumbnail((1600, 1600))
    im.save(b, 'JPEG', quality=88)
    return 'data:image/jpeg;base64,' + base64.b64encode(b.getvalue()).decode()


changed, same, problems, notes = [], [], [], []
page = SITE / 'index.html'
text = page.read_text(encoding='utf-8')
for name, scenes, make, scale in PICTURES:
    bad = good(*scenes)
    if bad == 'skip':
        continue
    file = IMAGES / (name + '.png')
    try:
        if bad:
            raise ValueError(bad)
        new = make()
    except Exception as e:   # the old picture stays
        problems.append((name, str(e)))
        continue
    w, h = round(new.width / scale), round(new.height / scale)
    if new.width > MAX_WIDTH:
        new = new.resize((MAX_WIDTH, round(new.height * MAX_WIDTH / new.width)), Image.LANCZOS)
        w, h = round(new.width / scale), round(new.height / scale)
    was = subprocess.run(['git', 'show', 'HEAD:Website/images/%s.png' % name], cwd=SITE.parent, capture_output=True).stdout
    old = Image.open(io.BytesIO(was)) if was else Image.new('RGB', (1, 1))
    boxes = places_that_differ(still(name, old), still(name, new))
    if not boxes:
        if file.read_bytes() != was:
            file.write_bytes(was)
        same.append(name)
        continue
    if not file.exists() or places_that_differ(still(name, Image.open(file)), still(name, new)):
        new.save(file, optimize=True)
    text, n = re.subn(r'(src="images/' + re.escape(name) + r'\.png" width=")\d+(" height=")\d+(")', lambda m: f'{m[1]}{w}{m[2]}{h}{m[3]}', text)
    if n != 1:
        problems.append((name, 'It is not on the home page once, but %d times' % n))
    changed.append((name, old, new, boxes))
if text != page.read_text(encoding='utf-8'):
    page.write_text(text, encoding='utf-8', newline='\n')

if good('tour') is None:
    here = {k: v[0] for k, v in places('tour').items()}
    if not PLACES.exists():
        PLACES.write_text(''.join('%s %d %d %d %d\n' % ((k,) + v) for k, v in here.items()), encoding='utf-8', newline='\n')
    was = {a: tuple(map(int, b)) for a, *b in (l.split() for l in PLACES.read_text(encoding='utf-8').splitlines())}
    moved = [k for k in was if k not in here or max(abs(a - b) for a, b in zip(was[k], here[k])) > 6]
    if moved:
        notes.append('The arrows in "A closer look at the main window" must be moved: ' + ', '.join(moved) + ' stand in another place. After that, delete data/tour-places.txt.')

manual = subprocess.run(['git', 'diff', '--quiet', 'HEAD', '--', 'Website/manual.html'], cwd=SITE.parent).returncode
rows = []
for name, old, new, boxes in changed:
    red = flat(new)
    d = ImageDraw.Draw(red)
    if old.size == new.size:
        for x0, y0, x1, y1 in boxes:
            d.rectangle((x0 - 4, y0 - 4, x1 + 4, y1 + 4), outline=(230, 20, 40), width=6)
    rows.append(f'<h2>{name}</h2><div class="two"><figure><figcaption>Before</figcaption><img src="{as_page_picture(flat(old))}"></figure>'
                f'<figure><figcaption>Now{" (red: what is different)" if old.size == new.size else " (another size)"}</figcaption><img src="{as_page_picture(red)}"></figure></div>')
lines = [f'{len(changed)} pictures changed, {len(same)} are the same.', 'The web manual ' + ('has changed.' if manual else 'is the same as before.')]
REPORT.write_text('<!doctype html><html lang="en"><meta charset="utf-8"><title>What changed on the website</title><style>body{font:18px/1.5 "Segoe UI",sans-serif;margin:32px;color:#121a3a}'
                  '.two{display:grid;grid-template-columns:1fr 1fr;gap:24px;align-items:start}figure{margin:0}img{width:100%;border:1px solid #aab}figcaption{font-weight:600}h2{margin:48px 0 8px}.bad{color:#b00020;font-weight:600}</style>'
                  '<h1>What changed on the website</h1>' + ''.join(f'<p>{html.escape(l)}</p>' for l in lines)
                  + ''.join(f'<p class="bad">Not made, the old picture stays: {html.escape(n)}. {html.escape(e)}</p>' for n, e in problems)
                  + ''.join(f'<p class="bad">{html.escape(n)}</p>' for n in notes) + ''.join(rows), encoding='utf-8')

print(' '.join(lines))
print('Changed: ' + (', '.join(c[0] for c in changed) or 'nothing'))
for n, e in problems:
    print('NOT MADE, the old picture stays: %s - %s' % (n, e))
for n in notes:
    print('LOOK: ' + n)
sys.exit(1 if problems else 0)
