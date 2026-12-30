{
  const articles = [...document.querySelectorAll('article')];
  const links = new Map([...document.querySelectorAll('#chapters a')].map(a => [a.hash.slice(1), a]));
  const box = document.getElementById('chapters');
  const words = document.getElementById('words');
  const found = document.getElementById('found');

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
    found.textContent = count === 0 ? 'Nothing found. Try another word.' : count === 1 ? 'Found in 1 chapter' : 'Found in ' + count + ' chapters';

    if (window.Highlight && CSS.highlights) {
      const ranges = [];
      if (wanted.length) {
        const walk = document.createTreeWalker(document.getElementById('text'), NodeFilter.SHOW_TEXT);
        for (let n; (n = walk.nextNode());) {
          if (n.parentElement.closest('[hidden],#found')) continue;
          const t = n.data.toLowerCase();
          for (const w of wanted) for (let i = t.indexOf(w); i >= 0; i = t.indexOf(w, i + w.length)) {
            const r = new Range();
            r.setStart(n, i);
            r.setEnd(n, i + w.length);
            ranges.push(r);
          }
        }
      }
      CSS.highlights.set('found', new Highlight(...ranges));
    }
    mark();
  };
  words.addEventListener('input', () => { search(); scrollTo(0, 0); });
  document.getElementById('find').addEventListener('submit', e => {
    e.preventDefault();
    found.scrollIntoView({ block: 'center' });
  });
  search();
}
