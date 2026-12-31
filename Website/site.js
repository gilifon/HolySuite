// The version and its date come from the newest release on GitHub, so the page never goes out of date.
// If GitHub does not answer, the text written in the page stays.
fetch('https://api.github.com/repos/4Z1KD/HolyLogger/releases/latest')
  .then(r => r.ok ? r.json() : Promise.reject(r.status))
  .then(rel => {
    const version = String(rel.tag_name || '').replace(/^v/, '');
    const date = new Date(rel.published_at);
    if (!/^\d+(\.\d+)+$/.test(version) || isNaN(date)) return;
    document.querySelectorAll('[data-version]').forEach(e => e.textContent = version);
    document.querySelectorAll('[data-date]').forEach(e => e.textContent = ', ' +
      date.toLocaleDateString('en-GB', { day: 'numeric', month: 'long', year: 'numeric' }));
  })
  .catch(() => {});
