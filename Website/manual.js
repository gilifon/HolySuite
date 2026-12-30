{
  const articles = [...document.querySelectorAll('article')];
  const links = new Map([...document.querySelectorAll('#chapters a')].map(a => [a.hash.slice(1), a]));
  const box = document.getElementById('chapters');
  const words = document.getElementById('words');
  const found = document.getElementById('found');
  const status = found.querySelector('span');
  const [prev, next, clear] = found.querySelectorAll('button');
  let hits = [];  // every finding, in reading order
  let now = -1;   // the one the reader has jumped to

  // On a narrow screen the list of chapters starts closed, and closes after a choice.
  const narrow = matchMedia('(max-width:900px)');
  const fold = () => { box.open = !narrow.matches; };
  narrow.addEventListener('change', fold);
  fold();
  box.addEventListener('click', e => { if (narrow.matches && e.target.closest('a')) box.open = false; });

  // Marks the chapter that is being read.
  const mark = () => {
    const shown = articles.filter(a => !a.hidden);
    const now = shown.filter(a => a.getBoundingClientRect().top < 160).pop() || shown[0];
    links.forEach((a, id) => {
      const on = !!now && id === now.id;
      if (on === a.hasAttribute('aria-current')) return;
      if (!on) { a.removeAttribute('aria-current'); return; }
      a.setAttribute('aria-current', 'true');
      if (!narrow.matches) {
        const r = a.getBoundingClientRect(), b = box.getBoundingClientRect();
        if (r.top < b.top || r.bottom > b.bottom) box.scrollTop += r.top - b.top - b.height / 2;
      }
    });
  };
  addEventListener('scroll', mark, { passive: true });

  // The search keeps only the parts that hold every word. A chapter whose name holds them stays whole.
  const search = () => {
    const wanted = words.value.toLowerCase().split(/\s+/).filter(Boolean);
    const has = text => wanted.every(w => text.toLowerCase().includes(w));
    let count = 0;
    for (const a of articles) {
      const whole = has(a.querySelector('h2').textContent);
      let any = whole;
      for (const s of a.querySelectorAll('section')) {
        const ok = whole || has(s.textContent);
        s.hidden = !ok;
        any = any || ok;
      }
      const inside = a.querySelector('.inside');
      if (inside) inside.hidden = wanted.length > 0;
      a.hidden = !any;
      links.get(a.id).parentElement.hidden = !any;
      if (any) count++;
    }
    for (const h of box.querySelectorAll('h2')) h.hidden = !h.nextElementSibling.querySelector('li:not([hidden])');
    found.hidden = !wanted.length;
    hits = [];
    now = -1;
    if (wanted.length) {
      const walk = document.createTreeWalker(document.getElementById('text'), NodeFilter.SHOW_TEXT);
      for (let n; (n = walk.nextNode());) {
        if (n.parentElement.closest('[hidden],#found')) continue;
        const t = n.data.toLowerCase();
        const spans = [];
        for (const w of wanted) for (let i = t.indexOf(w); i >= 0; i = t.indexOf(w, i + w.length)) spans.push([i, i + w.length]);
        // In reading order; words that lie over each other ("log" in "logger") are one finding.
        spans.sort((a, b) => a[0] - b[0] || b[1] - a[1]);
        let end = 0;
        for (const [from, to] of spans) {
          if (from < end) continue;
          const r = new Range();
          r.setStart(n, from);
          r.setEnd(n, end = to);
          hits.push(r);
        }
      }
    }
    status.textContent = !count ? 'Nothing found. Try another word.' :
      (hits.length ? hits.length + ' found in ' : 'Found in ') + (count === 1 ? '1 chapter' : count + ' chapters');
    prev.hidden = next.hidden = !hits.length;
    paint();
    mark();
  };

  const paint = () => {
    if (!window.Highlight || !CSS.highlights) return;
    CSS.highlights.set('found', new Highlight(...hits));
    const one = new Highlight(...(now < 0 ? [] : [hits[now]]));
    one.priority = 1;
    CSS.highlights.set('now', one);
  };

  // At once and not smoothly: a second quick press must start from where the first one arrived.
  const show = r => scrollBy({ top: r.getBoundingClientRect().top - innerHeight * 0.35, behavior: 'instant' });

  // To the finding after or before this one. If the reader has moved away, from the place on the screen.
  const jump = step => {
    if (!hits.length) return;
    const top = found.getBoundingClientRect().bottom;
    const place = r => r.getBoundingClientRect().top;
    if (now >= 0 && place(hits[now]) >= top - 4 && place(hits[now]) < innerHeight) now += step;
    else if (step > 0) now = hits.findIndex(r => place(r) >= top);
    else now = hits.filter(r => place(r) < top).length - 1;
    // After the last comes the first, and the other way round.
    if (now >= hits.length || (now < 0 && step > 0)) now = 0;
    if (now < 0) now = hits.length - 1;
    status.textContent = (now + 1) + ' of ' + hits.length;
    paint();
    show(hits[now]);
  };
  next.addEventListener('click', () => jump(1));
  prev.addEventListener('click', () => jump(-1));

  // Closing the search brings the whole manual back, and the reader stays at the finding.
  clear.addEventListener('click', () => {
    const here = hits[now];
    words.value = '';
    search();
    if (here) show(here); else scrollTo({ top: 0, behavior: 'instant' });
    words.focus({ preventScroll: true });
  });

  words.addEventListener('input', () => { search(); scrollTo(0, 0); });
  document.getElementById('find').addEventListener('submit', e => {
    e.preventDefault();
    if (narrow.matches) words.blur();  // puts the telephone's keyboard away
    jump(1);
  });
  // Enter is the next finding, Shift+Enter the one before.
  words.addEventListener('keydown', e => { if (e.key === 'Enter' && e.shiftKey) { e.preventDefault(); jump(-1); } });
  search();
}
