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

// A plain web page cannot send mail by itself, so the form opens the visitor's own mail program.
document.getElementById('mail').addEventListener('submit', e => {
  e.preventDefault();
  const v = id => document.getElementById(id).value.trim();
  const from = [v('m-name'), v('m-call').toUpperCase()].filter(Boolean).join(', ') +
    (v('m-email') ? '\nEmail: ' + v('m-email') : '') +
    (v('m-phone') ? '\nTelephone: ' + v('m-phone') : '');
  location.href = 'mailto:holylogger@iarc.org?subject=' + encodeURIComponent(v('m-subject')) +
    '&body=' + encodeURIComponent(v('m-text') + '\n\n' + from);
  document.getElementById('m-note').textContent =
    'If no mail program opened, write to holylogger@iarc.org.';
});
