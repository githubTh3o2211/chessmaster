// Nimmt die Bilder fuer README.md auf: spielt die Unsterbliche Partie (Anderssen - Kieseritzky, London 1851) per Maus nach.
//   node readme-images.mjs       Rohbilder nach .cache/shots; danach  python Tools/readme-images.py
import { mkdirSync, rmSync, writeFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { chromium } from 'playwright-core';

const server = `http://localhost:${process.env.HTTP_PORT || '8080'}`;
const out = resolve(import.meta.dirname, '../../.cache/shots');
rmSync(resolve(out, 'film'), { recursive: true, force: true }); mkdirSync(resolve(out, 'film'), { recursive: true });
const sleep = ms => new Promise(r => setTimeout(r, ms));
const moves = ('e2e4 e7e5 f2f4 e5f4 f1c4 d8h4 e1f1 b7b5 c4b5 g8f6 g1f3 h4h6 d2d3 f6h5 f3h4 h6g5 h4f5 c7c6 g2g4 h5f6 h1g1 c6b5 h2h4 g5g6 h4h5 g6g5 d1f3 f6g8 '
  + 'c1f4 g5f6 b1c3 f8c5 c3d5 f6b2 f4d6 c5g1 e4e5 b2a1 f1e2 b8a6 f5g7 e8d8 f3f6 g8f6 d6e7').split(' ');
const browser = await chromium.launch({ channel: 'chrome', headless: true, args: ['--use-angle=d3d11', '--enable-gpu', '--ignore-gpu-blocklist'] });

async function open(options, theme) {
  const context = await browser.newContext({ viewport: { width: 960, height: 640 }, deviceScaleFactor: 2, ...options });
  const page = await context.newPage(), lines = [];
  page.on('console', m => { const t = m.text(), i = t.indexOf('AUTOPILOT '); if (i >= 0) lines.push(t.slice(i + 10).trim()); });
  const line = async (test, seconds = 60) => { for (let i = 0; i < seconds * 20; i++) { const l = lines.findLast(test); if (l) return l; await sleep(50); } throw new Error('Zeitlimit: ' + lines.slice(-3).join(' | ').slice(0, 300)); };
  const shot = (name, clip) => page.screenshot({ path: resolve(out, name + '.png'), clip });
  if (theme) { // Brettdesign in den Einstellungen waehlen; es bleibt im Browserprofil gespeichert
    await page.goto(server); await sleep(12000);
    await page.mouse.click(80, 368); await sleep(900);
    await page.mouse.click(...theme); await sleep(1500);
  }
  return { page, lines, line, shot, context };
}

// lift: Pixel ueber dem Feld, um bei flacher Kamera den Kopf der Figur statt ihres verdeckten Fusses zu treffen
async function play(p, list, pause = 0, lift = 0) {
  const { width, height } = p.page.viewportSize();
  for (const m of list) {
    const n = p.lines.length, at = async s => {
      const [x, y] = (await p.line(l => l.startsWith('felder'))).match(new RegExp(` ${s}:(-?\\d+),(-?\\d+)`)).slice(1).map(Number);
      return [x * width / 1000, y * height / 1000];
    };
    for (let tries = 0; ; tries++) {
      const [x, y] = await at(m.slice(0, 2)); await p.page.mouse.click(x, y - lift); await sleep(120);
      await p.page.mouse.click(...await at(m.slice(2, 4)));
      let ok = false; for (let i = 0; i < 30 && !ok; i++) { ok = p.lines.slice(n).some(l => l === 'zug ' + m); if (!ok) await sleep(50); }
      if (ok) break;
      if (tries > 4) throw new Error('Zug nicht angenommen: ' + m);
    }
    await sleep(420 + pause);
  }
}

async function camera(p, dx, dy, zoom = 0) {
  const { width, height } = p.page.viewportSize(), x = width * .4, y = height * .5;
  await p.page.mouse.move(x, y); await p.page.mouse.down({ button: 'right' });
  await p.page.mouse.move(x + dx, y + dy, { steps: 10 }); await p.page.mouse.up({ button: 'right' });
  for (let i = 0; i < Math.abs(zoom); i++) { await p.page.mouse.wheel(0, zoom < 0 ? -120 : 120); await sleep(40); }
  await sleep(1300);
}

const start = async (p, query = 'autopilot=input&quality=2') => { await p.page.goto(`${server}/?${query}`); await p.line(l => l.startsWith('felder'), 90); await sleep(1500); };
const above = p => camera(p, 0, -250); // steil von oben: Figuren verdecken keine Felder

const jobs = {
  async titel() {
    const p = await open({ viewport: { width: 1500, height: 760 } }); await start(p); await above(p);
    await play(p, moves.slice(0, 36));
    const look = [[90, 270, -1], [0, 0, -1], [40, 0, 0]];
    for (let i = 0; i < look.length; i++) { await camera(p, ...look[i]); await p.shot('titel' + i); }
  },
  async partie() {
    const p = await open({}); await p.page.goto(server); await sleep(13000); await p.shot('menue');
    await start(p); await above(p); await play(p, moves.slice(0, 40)); await camera(p, 0, 170);
    await p.shot('partie');
    await above(p); await play(p, moves.slice(40)); await sleep(3000); await p.shot('matt');
    await p.page.mouse.click(480, 328); await sleep(45000); // Partie analysieren
    await p.page.mouse.click(830, 610); await sleep(2500); await p.shot('analyse'); // zur Schlussstellung
  },
  async modern() { const p = await open({}, [168, 130]); await start(p); await above(p); await play(p, moves.slice(0, 36)); await camera(p, 60, 180); await p.shot('modern'); },
  async minimal() { const p = await open({}, [223, 130]); await start(p); await above(p); await play(p, moves.slice(0, 36)); await camera(p, -60, 180); await p.shot('minimal'); },
  async handy() {
    const p = await open({ viewport: { width: 412, height: 860 }, deviceScaleFactor: 2 }); await start(p); await play(p, moves.slice(0, 12)); await sleep(600); await p.shot('handy');
  },
  async film() {
    const p = await open({ viewport: { width: 1040, height: 600 }, deviceScaleFactor: 1 }); await start(p); await above(p); await play(p, moves.slice(0, 38)); await camera(p, 50, 150);
    const cdp = await p.context.newCDPSession(p.page), frames = [];
    cdp.on('Page.screencastFrame', f => { frames.push([f.metadata.timestamp, f.data]); cdp.send('Page.screencastFrameAck', { sessionId: f.sessionId }).catch(() => { }); });
    await cdp.send('Page.startScreencast', { format: 'jpeg', quality: 92, everyNthFrame: 1 });
    await sleep(500); await play(p, moves.slice(38, -1), 450, 20); await play(p, moves.slice(-1), 0, 20); await sleep(900);
    await cdp.send('Page.stopScreencast');
    frames.forEach(([t, d], i) => writeFileSync(resolve(out, 'film', `${String(i).padStart(4, '0')}_${Math.round((t - frames[0][0]) * 1000)}.jpg`), Buffer.from(d, 'base64')));
    console.log('Filmbilder: ' + frames.length);
  }
};
const chosen = process.argv.slice(2).length ? process.argv.slice(2) : Object.keys(jobs);
for (let i = 0; i < chosen.length; i += 3) await Promise.all(chosen.slice(i, i + 3).map(n => jobs[n]().then(() => console.log('fertig ' + n), e => { console.log('FEHLER ' + n + ': ' + e.message); process.exitCode = 1; })));
await browser.close();
