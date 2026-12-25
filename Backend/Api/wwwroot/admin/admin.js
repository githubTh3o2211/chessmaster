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
    let action = '';
    if (!u.isAdmin) {
      action = document.createElement('button');
      action.textContent = u.isBanned ? 'Entsperren' : 'Sperren';
      action.onclick = async () => {
        if (!u.isBanned && !confirm(u.username + ' sperren? Eine laufende Partie wird getrennt.')) return;
        await call('admin/users/' + u.id + (u.isBanned ? '/unban' : '/ban'), { method: 'POST' });
        users();
      };
    }
    return row([[u.username + (u.isAdmin ? ' (Verwaltung)' : u.isBanned ? ' (gesperrt)' : ''), u.isBanned ? 'banned' : ''], [u.games, 'n'], [when(u.createdAt)], [when(u.lastSeenAt)], [action]]);
  }));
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
let typing;
$('query').oninput = () => { clearTimeout(typing); typing = setTimeout(users, 250); };
if (token) open();
