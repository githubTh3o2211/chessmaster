// Plattformuebergreifende Tests mit den echten Builds.
//   node run.mjs [input|engine|online|lan|tour] ...      Vorbereitung: Tools/test-e2e.ps1
// E2E_ONLY=<regulaerer Ausdruck> beschraenkt auf einzelne Tests.
// Jeder Teilnehmer spielt per AutoPilot ueber die normale Spiellogik; verglichen werden die Endstellungen.
import { spawn, execFileSync } from 'node:child_process';
import { mkdirSync, readFileSync, existsSync, rmSync } from 'node:fs';
import { resolve } from 'node:path';
import os from 'node:os';
import { chromium } from 'playwright-core';

const root = resolve(import.meta.dirname, '../..');
const port = process.env.HTTP_PORT || '8080';
const server = `http://localhost:${port}`;
const work = resolve(root, '.cache/e2e');
const lanPort = 47624;
const began = Date.now();
let counter = 0, browser;
const sleep = ms => new Promise(r => setTimeout(r, ms));

class Participant {
  constructor(name) { this.name = name; this.lines = []; }
  add(text) { for (const l of text.split(/\r?\n/)) if (l.includes('AUTOPILOT')) { this.lines.push(l.slice(l.indexOf('AUTOPILOT') + 10).trim()); this.changed = Date.now(); if (process.env.E2E_VERBOSE) console.log(`${((Date.now() - began) / 1000).toFixed(1)} ${this.name} ${this.lines.at(-1).slice(0, 90)}`); } }
  async until(test, seconds, what) {
    const end = Date.now() + seconds * 1000;
    while (Date.now() < end) {
      this.poll?.();
      const hit = this.lines.find(test);
      if (hit) return hit;
      await sleep(200);
    }
    throw new Error(`${this.name}: Zeitlimit "${what}". Protokoll:\n  ${this.lines.join('\n  ') || '(leer)'}`);
  }
  line(prefix, seconds) { return this.until(l => l.startsWith(prefix), seconds, prefix); }
}

function windows(scenario, ...extra) {
  const p = new Participant('Windows'), id = `win${++counter}`, log = resolve(work, id + '.log');
  const child = spawn(resolve(root, 'Builds/Windows/ChessMaster.exe'),
    [`--autopilot=${scenario}`, `--server=${server}`, `--userdata=${resolve(work, id)}`, '-logFile', log, '-screen-width', '960', '-screen-height', '640', '-screen-fullscreen', '0', ...extra]);
  let seen = 0;
  p.poll = () => { if (!existsSync(log)) return; const t = readFileSync(log, 'utf8'); const end = t.lastIndexOf('\n') + 1; if (end > seen) { p.add(t.slice(seen, end)); seen = end; } };
  p.stop = () => child.exitCode === null && child.kill();
  return p;
}

function linux(scenario, ...extra) {
  const p = new Participant('Linux'), name = `chessmaster-e2e-linux-${++counter}`;
  const child = spawn('docker', ['run', '--rm', '--init', '--name', name, '-v', `${resolve(root, 'Builds/Linux')}:/build:ro`, 'chessmaster/e2e-linux', 'sh', '-c',
    'cp -r /build /game && cd /game && chmod +x ChessMaster.x86_64 && exec xvfb-run -a -s "-screen 0 960x640x24" ./ChessMaster.x86_64 "$@"', 'game',
    `--autopilot=${scenario}`, `--server=http://host.docker.internal:${port}`, '--userdata=/tmp/userdata', '--quality=0', '-logFile', '-', '-force-glcore', '-screen-width', '640', '-screen-height', '420', ...extra]);
  let rest = '';
  const read = d => { rest += d; const end = rest.lastIndexOf('\n') + 1; p.add(rest.slice(0, end)); rest = rest.slice(end); };
  child.stdout.on('data', read); child.stderr.on('data', read);
  p.stop = () => { try { execFileSync('docker', ['rm', '-f', name], { stdio: 'ignore' }); } catch { } };
  return p;
}

async function web(scenario, contextOptions = {}) {
  const p = new Participant('Browser');
  browser ??= await chromium.launch({ channel: 'chrome', headless: true, args: ['--use-angle=d3d11', '--enable-gpu', '--ignore-gpu-blocklist'] });
  const context = await browser.newContext({ viewport: { width: 960, height: 640 }, ...contextOptions });
  const page = await context.newPage();
  p.page = page;
  page.on('console', m => { p.add(m.text()); if (m.type() === 'error') p.lines.push('KONSOLE ' + m.text().slice(0, 300)); });
  page.on('pageerror', e => p.lines.push('KONSOLE ' + e.message));
  const start = Date.now();
  await page.goto(`${server}/?autopilot=${encodeURIComponent(scenario)}`);
  p.ready = p.line('start', 90).then(() => Date.now() - start);
  p.ready.catch(() => { });
  p.stop = () => context.close();
  return p;
}

const ip = () => Object.values(os.networkInterfaces()).flat().find(a => a.family === 'IPv4' && !a.internal && /^(192\.168|10\.)/.test(a.address))?.address ?? '127.0.0.1';
const results = [];
async function test(name, run) {
  if (process.env.E2E_ONLY && !new RegExp(process.env.E2E_ONLY).test(name)) return;
  const people = [], t = Date.now();
  try { const info = await run(async p => { p = await p; people.push(p); return p; }); results.push(true); console.log(`OK      ${name} (${((Date.now() - t) / 1000).toFixed(0)} s)${info ? '\n        ' + info : ''}`); }
  catch (e) {
    results.push(false); console.log(`FEHLER  ${name}\n        ${e.message.replaceAll('\n', '\n        ')}`);
    for (const p of people) console.log(`        Letzte Zeilen ${p.name}: ${p.lines.slice(-5).map(l => l.slice(0, 160)).join(' | ') || '(leer)'}`);
  }
  for (const p of people) { const bad = p.lines.filter(l => /FEHLER|KONSOLE|ILLEGAL/.test(l)); if (bad.length) console.log(`        Hinweis ${p.name}: ${bad.slice(0, 4).join(' | ')}`); await p.stop(); }
}

/** Beide Teilnehmer muessen dasselbe Ergebnis und dieselbe Endstellung melden. */
async function same(a, b) {
  const [x, y] = await Promise.all([a.line('ende', 150), b.line('ende', 150)]);
  const strip = l => l.replace(/^ende /, '');
  if (strip(x) !== strip(y)) throw new Error(`Unterschiedlicher Ausgang:\n${a.name}: ${x}\n${b.name}: ${y}`);
  if (!/^(1-0|0-1|1\/2-1\/2) /.test(strip(x))) throw new Error('Kein gueltiges Ergebnis: ' + x);
  return strip(x);
}

const suites = {
  async engine() {
    // Nacheinander, damit sich die Messungen nicht gegenseitig verfaelschen.
    for (const [name, make] of [['Windows', windows], ['Browser', web], ['Linux', linux]])
      await test(`Engine auf ${name}: sieben Stufen`, async join => {
        const p = await join(make('engine'));
        await p.line('fertig', 150);
        const levels = p.lines.filter(l => / legal /.test(l));
        if (levels.length !== 7) throw new Error('Nur ' + levels.length + ' Stufen:\n' + p.lines.join('\n'));
        return levels.map(l => l.replace('engine ', '')).join('\n        ') + (p.ready ? `\n        Ladezeit ${await p.ready} ms` : '');
      });
  },
  async online() {
    await Promise.all([['61+1', windows, web], ['62+1', windows, linux], ['63+1', web, linux]].map(([tc, a, b]) => {
      const title = { windows: "Windows", linux: "Linux", web: "Browser" };
      return test(`Internetpartie ${title[a.name]} gegen ${title[b.name]} (${tc})`, async join => { // Der Linux-Container kopiert erst den Build; der Gegner soll nicht waehrenddessen in der Warteschlange ablaufen.
        const y = await join(b('queue:' + tc)); if (b === linux) await y.line('start', 180);
        return same(await join(a('queue:' + tc)), y); });
    }));
  },
  async lan() {
    const join = (name, guest) => test(name, async add => { const host = await add(windows('lanhost')); await host.line('lanhost', 60); return same(host, await add(guest())); });
    await join('LAN: Windows findet Windows per mDNS', () => windows('lanjoin'));
    await join('LAN: Linux tritt Windows per Adresse bei', () => linux(`lanjoin:host.docker.internal:${lanPort}`));
    await join('LAN: Browser tritt Windows per Adresse bei', () => web(`lanjoin:${ip()}:${lanPort}`));
  },
  async input() {
    // Echte Zeiger-Eingaben im Browser, quer mit Maus und hochkant mit Touch.
    const board = async p => {
      for (let i = 0; i < 60 && Date.now() - p.changed < 2000; i++) await sleep(200); // warten, bis die Kamera ruht
      const { width, height } = p.page.viewportSize();
      // Immer die zuletzt gemeldete Lage verwenden, nicht die vom Partiebeginn.
      return new Proxy({}, { get: (_, square) => {
        if (!/^[a-h][1-8]$/.test(square)) return undefined; // etwa "then" bei await
        const [x, y] = p.lines.findLast(l => l.startsWith('felder')).match(new RegExp(` ${square}:(\\d+),(\\d+)`)).slice(1).map(Number);
        return [x * width / 1000, y * height / 1000];
      } });
    };
    const shots = resolve(root, 'Logs/screenshots');
    mkdirSync(shots, { recursive: true });
    await test('Eingabe mit der Maus: Klicken, Ziehen, Umwandlung, Kamera', async join => {
      const p = await join(web('input')); await p.line('felder', 60);
      const f = await board(p), m = p.page.mouse;
      const click = async s => { await m.click(...f[s]); await sleep(250); };
      const drag = async (a, b) => { await m.move(...f[a]); await m.down(); await m.move(...f[b], { steps: 12 }); await sleep(120); await m.up(); };
      await click('e2'); await p.page.screenshot({ path: resolve(shots, '10-auswahl.png') }); await click('e4'); await p.line('zug e2e4', 5);
      await drag('d7', 'd5'); await p.line('zug d7d5', 5);
      await drag('e4', 'e5'); await p.line('zug e4e5', 5);
      await click('d5'); await click('d3'); await sleep(500); // nicht erlaubt
      if (p.lines.some(l => l.startsWith('zug d5d3'))) throw new Error('Unerlaubter Zug angenommen');
      await click('f7'); await click('f5'); await p.line('zug f7f5', 5);
      await click('e5'); await click('f6'); await p.line('zug e5f6', 5); // en passant
      for (const [a, b] of [['g8', 'h6'], ['f6', 'g7'], ['h6', 'g4']]) { await sleep(500); await click(a); await click(b); await p.line('zug ' + a + b, 5); }
      await sleep(500); await click('g7'); await click('h8'); await sleep(400);
      await p.page.screenshot({ path: resolve(shots, '11-umwandlung.png') });
      const before = p.lines.findLast(l => l.startsWith('felder'));
      await p.page.keyboard.press('Escape'); await sleep(300);
      await click('g7'); await click('h8'); await sleep(400);
      await m.click(585, 338); await p.line('zug g7h8n', 5); // Unterverwandlung in einen Springer
      await sleep(800);
      await m.move(...f.e4); await m.down({ button: 'right' }); await m.move(f.e4[0] + 160, f.e4[1], { steps: 8 }); await m.up({ button: 'right' }); await m.wheel(0, -300);
      await sleep(1200);
      if (p.lines.findLast(l => l.startsWith('felder')) === before) throw new Error('Kamera reagiert nicht');
      await p.page.screenshot({ path: resolve(shots, '12-kamera.png') });
      return p.lines.filter(l => l.startsWith('zug')).join(', ');
    });
    await test('Eingabe per Touch im Hochformat', async join => {
      const p = await join(web('input', { viewport: { width: 412, height: 860 }, hasTouch: true, isMobile: true, deviceScaleFactor: 2 })); await p.line('felder', 60);
      const f = await board(p);
      for (const s of ['g1', 'f3', 'g8', 'f6']) { await p.page.touchscreen.tap(...f[s]); await sleep(600); }
      await p.line('zug g1f3', 5); await p.line('zug g8f6', 5);
      await p.page.screenshot({ path: resolve(shots, '13-hochformat.png') });
    });
  },
  async tour() {
    const shots = resolve(root, 'Logs/screenshots');
    mkdirSync(shots, { recursive: true });
    await test('Rundgang mit Bildschirmfotos', async join => { const p = await join(windows('tour', `--shots=${shots}`, '-screen-width', '1280', '-screen-height', '800')); await p.line('fertig', 110); return shots; });
  }
};

rmSync(work, { recursive: true, force: true });
mkdirSync(work, { recursive: true });
for (const s of process.argv.slice(2).length ? process.argv.slice(2) : ['input', 'engine', 'online', 'lan']) await suites[s]();
await browser?.close();
console.log(`${results.filter(Boolean).length} von ${results.length} bestanden`);
process.exit(results.every(Boolean) ? 0 : 1);
