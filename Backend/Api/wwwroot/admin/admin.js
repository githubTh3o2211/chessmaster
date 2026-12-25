'use strict';
const $ = id => document.getElementById(id);
const reasons = { checkmate: 'Matt', stalemate: 'Patt', repetition: 'Stellungswiederholung', fiftyMoves: '50-Züge-Regel', insufficientMaterial: 'Zu wenig Material', resign: 'Aufgabe',
  timeout: 'Zeit', timeoutInsufficient: 'Zeit ohne Mattmaterial', drawAgreed: 'Remis vereinbart', abandoned: 'Verbindung verloren', aborted: 'Abbruch' };
const categories = { bullet: 'Bullet', blitz: 'Blitz', rapid: 'Schnellschach', classical: 'Klassisch', unlimited: 'Ohne Uhr' };
const when = d => new Date(d).toLocaleString('de-DE', { dateStyle: 'short', timeStyle: 'short' });
// Das Token lebt nur in diesem Tab.
let token = sessionStorage.getItem('token'), timer;

async function call(path, options = {}) {
  const r = await fetch('/api/' + path, { ...options, headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: 'Bearer ' + token } : {}) } });
  if (r.status === 204) return null;
  const body = await r.json().catch(() => ({}));
  if (!r.ok) throw Object.assign(new Error(r.status === 429 ? 'Zu viele Versuche. Bitte eine Minute warten.' : body.detail || 'Fehler ' + r.status), { status: r.status });
  return body;
}
function row(cells) {
  const tr = document.createElement('tr');
  for (const [value, cls] of cells) {
    const td = document.createElement('td');
    if (value instanceof Node) td.append(value); else td.textContent = value;
    if (cls) td.className = cls;
    tr.append(td);
  }
  return tr;
}
async function numbers() {
  const o = await call('admin/overview');
  const list = [['Online', o.hub ? o.hub.online : '–'], ['Laufende Partien', o.hub ? o.hub.games : '–'], ['In der Warteschlange', o.waiting], ['Konten', o.users], ['Neu in 24 Stunden', o.newUsers],
    ['Partien gesamt', o.games], ['Partien in 24 Stunden', o.gamesToday]];
  $('numbers').replaceChildren(...list.map(([k, v]) => { const d = document.createElement('div'), t = document.createElement('dt'), n = document.createElement('dd'); t.textContent = k; n.textContent = v; d.append(t, n); return d; }));
}
async function users() {
  const list = await call('admin/users?q=' + encodeURIComponent($('query').value.trim()));
  $('users').replaceChildren(...list.map(u => {
    let actions = '';
    if (!u.isAdmin) {
      const ban = document.createElement('button'), reset = document.createElement('button');
      ban.textContent = u.isBanned ? 'Entsperren' : 'Sperren';
      ban.onclick = async () => {
        if (!u.isBanned && !confirm(u.username + ' sperren? Eine laufende Partie wird getrennt.')) return;
        await call('admin/users/' + u.id + (u.isBanned ? '/unban' : '/ban'), { method: 'POST' });
        users();
      };
      reset.textContent = 'Passwort zurücksetzen';
      reset.onclick = () => resetPassword(u);
      actions = document.createElement('div');
      actions.className = 'actions';
      actions.append(ban, reset);
    }
    return row([[u.username + (u.isAdmin ? ' (Verwaltung)' : u.isBanned ? ' (gesperrt)' : ''), u.isBanned ? 'banned' : ''], [u.games, 'n'], [when(u.createdAt)], [when(u.lastSeenAt)], [actions]]);
  }));
}
async function resetPassword(u) {
  if (!confirm('Passwort von ' + u.username + ' zurücksetzen? Das alte Passwort gilt dann sofort nicht mehr, und das Konto wird überall abgemeldet. Eine laufende Partie wird getrennt.')) return;
  try {
    const { password } = await call('admin/users/' + u.id + '/reset-password', { method: 'POST' });
    $('password-title').textContent = 'Neues Passwort für ' + u.username;
    $('password').querySelector('input').value = password;
    $('password').showModal();
  } catch (e) { alert('Das Zurücksetzen ist fehlgeschlagen: ' + e.message); }
}
async function games() {
  const list = await call('admin/games');
  $('games').replaceChildren(...list.map(g => row([[g.whiteName], [g.blackName], [g.result.replaceAll('1/2', '½')], [reasons[g.reason] || g.reason], [(categories[g.category] || g.category) + (g.rated ? ', gewertet' : '')], [g.plies, 'n'], [when(g.endedAt)]])));
}
function signOut(message) {
  token = null; sessionStorage.removeItem('token'); clearInterval(timer);
  $('content').hidden = $('logout').hidden = true; $('login').hidden = false;
  document.querySelector('.error').textContent = message || '';
}
async function open() {
  try {
    await Promise.all([numbers(), users(), games()]);
    $('content').hidden = $('logout').hidden = false; $('login').hidden = true;
    timer = setInterval(() => numbers().catch(() => {}), 5000);
  } catch (e) { signOut(e.status === 403 ? 'Dieses Konto hat keine Verwaltungsrechte.' : e.status === 401 ? 'Die Anmeldung ist abgelaufen.' : e.message); }
}
$('login').onsubmit = async e => {
  e.preventDefault();
  const f = new FormData(e.target);
  try {
    token = null;
    token = (await call('auth/login', { method: 'POST', body: JSON.stringify(Object.fromEntries(f)) })).token;
    sessionStorage.setItem('token', token);
    e.target.reset();
    document.querySelector('.error').textContent = '';
    open();
  } catch (x) { signOut(x.message); }
};
$('logout').onclick = () => signOut();
$('copy').onclick = async () => {
  const field = $('password').querySelector('input');
  field.select();
  // Die Zwischenablage gibt es nur auf https und localhost; im Heimnetz ueber http hilft der alte Befehl.
  const ok = navigator.clipboard ? await navigator.clipboard.writeText(field.value).then(() => true, () => false) : document.execCommand('copy');
  $('password').querySelector('[role=status]').textContent = ok ? 'Kopiert.' : 'Bitte mit Strg+C kopieren.';
};
$('close').onclick = () => $('password').close();
$('password').onclose = () => { $('password').querySelector('input').value = $('password').querySelector('[role=status]').textContent = ''; };
let typing;
$('query').oninput = () => { clearTimeout(typing); typing = setTimeout(users, 250); };
if (token) open();
