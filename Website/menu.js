// The menu button of a telephone screen: opens and closes the list of links. Used by every page.
{
  const header = document.querySelector('header');
  const button = header.querySelector('.menu');
  const show = on => {
    header.classList.toggle('open', on);
    button.setAttribute('aria-expanded', String(on));
  };
  button.addEventListener('click', () => show(!header.classList.contains('open')));
  document.addEventListener('click', e => { if (!header.contains(e.target) || e.target.closest('a')) show(false); });
  document.addEventListener('keydown', e => {
    if (e.key === 'Escape' && header.classList.contains('open')) { show(false); button.focus(); }
  });
}

// On the home page the menu word of the part on the screen gets the background while the reader scrolls.
// A part with no word of its own belongs to the one above it; the front page and Download have none.
const parts = [...document.querySelectorAll('main > section')];
if (document.getElementById('features')) {
  const words = [...document.querySelectorAll('#links a[href^="#"]')];
  const own = ['top', 'download', ...words.map(a => a.hash.slice(1))];
  let waiting = false;
  const mark = () => {
    waiting = false;
    const end = innerHeight + scrollY >= document.documentElement.scrollHeight - 4;
    let open = 'top';
    for (const s of parts)
      if (own.includes(s.id) && (end || s.getBoundingClientRect().top < innerHeight * 0.4)) open = s.id;
    words.forEach(a => a.hash === '#' + open ? a.setAttribute('aria-current', 'true') : a.removeAttribute('aria-current'));
  };
  const later = () => { if (!waiting) { waiting = true; requestAnimationFrame(mark); } };
  addEventListener('scroll', later, { passive: true });
  addEventListener('resize', later);
  mark();
}
