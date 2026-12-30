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
