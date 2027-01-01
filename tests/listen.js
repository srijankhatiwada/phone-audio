// Checks "Play PC sound on iPhone" from end to end, without Bluetooth and without using the audio output in use:
// tone on a spare output -> Windows capture -> HTTPS -> the real page in a muted, temporary Edge window -> measured.
// node listen.js <PhoneAudio.exe> <tone.exe> <part of a spare output's name> [folder for a screenshot]
const fs = require('fs'), path = require('path'), os = require('os'), https = require('https'), { spawn, execFileSync } = require('child_process');
const [exe, tone, want, shots] = process.argv.slice(2), sleep = ms => new Promise(r => setTimeout(r, ms));
const work = fs.mkdtempSync(path.join(os.tmpdir(), 'phoneaudio-test-')), port = 47930 + Math.floor(Math.random() * 50);
let bad = 0, total = 0, app, browser;
const check = (name, ok, info = '') => { total++; if (!ok) bad++; console.log((ok ? 'ok    ' : 'FAIL  ') + name + (ok ? '' : '  ' + JSON.stringify(info))); };
const finish = () => { for (const p of [browser, app]) if (p) p.kill(); console.log(`${total - bad} passed, ${bad} failed`); process.exit(bad ? 1 : 0); };
setTimeout(() => { check('finished in time', false); finish(); }, 75000);
const ask = (method, url, headers = {}, body) => new Promise((ok, no) => {
  const r = https.request({ host: '127.0.0.1', port, path: url, method, headers: { ...(body ? { 'Content-Length': Buffer.byteLength(body) } : {}), ...headers }, rejectUnauthorized: false, agent: false }, res => {
    if (url === '/api/sound' && res.statusCode === 200) return ok({ status: 200, res, rate: res.headers['x-rate'] });
    let t = ''; res.on('data', d => t += d); res.on('end', () => ok({ status: res.statusCode, text: t, headers: res.headers }));
  }); r.on('error', no); r.end(body);
});
(async () => {
  const device = execFileSync(tone, ['list'], { encoding: 'utf8' }).split(/\r?\n/).map(l => l.split('\t')).find(d => d[1] && d[1].includes(want));
  if (!device) throw new Error('no output named ' + want);
  const play = seconds => new Promise(ok => { const p = spawn(tone, [device[0], seconds]); p.stdout.on('data', d => ok(+String(d).split(' ')[1])); });
  app = spawn(exe, ['--test', work, '--port', port, '--device', device[0], '--reverse']);
  const urlFile = path.join(work, 'test-url.txt'), link = () => fs.readFileSync(urlFile, 'utf8');
  for (let i = 0; i < 100 && !fs.existsSync(urlFile); i++) await sleep(100);
  await sleep(200);
  const X = { 'X-Listen': '1' }, first = link(), code = first.split('/p/')[1];

  // Getting in without permission
  check('sound needs pairing', (await ask('GET', '/api/sound', X)).status === 401);
  check('a made-up pairing is refused', (await ask('GET', '/api/sound', { ...X, Cookie: 'listen=' + 'A'.repeat(43) })).status === 401);
  check('a wrong code is refused', (await ask('POST', '/api/pair', X, 'A'.repeat(22))).status === 403);
  check('other websites cannot use it', (await ask('POST', '/api/pair', {}, code)).status === 403);
  const paired = await ask('POST', '/api/pair', X, code), cookie = (paired.headers['set-cookie'] || [''])[0];
  check('the right code pairs', paired.status === 200, paired.text);
  check('the pairing cookie is protected', /HttpOnly/.test(cookie) && /Secure/.test(cookie) && /SameSite=Strict/.test(cookie), cookie);
  check('a code works once', (await ask('POST', '/api/pair', X, code)).status === 403);
  check('unknown addresses give nothing', (await ask('GET', '/../settings.dat', { ...X, Cookie: cookie.split(';')[0] })).status === 404);
  const four = []; for (let i = 0; i < 4; i++) four.push(await ask('GET', '/api/sound', { ...X, Cookie: cookie.split(';')[0] }));
  check('four phones can listen', four.every(f => f.status === 200), four.map(f => f.status));
  check('a fifth is refused', (await ask('GET', '/api/sound', { ...X, Cookie: cookie.split(';')[0] })).status === 503);
  four.forEach(f => f.res.destroy());

  // The page
  const profile = fs.mkdtempSync(path.join(os.tmpdir(), 'phoneaudio-edge-'));
  const edge = ['C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', 'C:/Program Files/Microsoft/Edge/Application/msedge.exe'].find(f => fs.existsSync(f));
  browser = spawn(edge, ['--user-data-dir=' + profile, '--remote-debugging-port=0', '--no-first-run', '--no-default-browser-check', '--disable-sync', '--mute-audio', '--ignore-certificate-errors',
    '--disable-background-timer-throttling', '--disable-backgrounding-occluded-windows', '--disable-renderer-backgrounding', '--window-size=420,800', 'about:blank'], { stdio: 'ignore' });
  const portFile = path.join(profile, 'DevToolsActivePort');
  for (let i = 0; i < 150 && !fs.existsSync(portFile); i++) await sleep(100);
  await sleep(300);
  const tab = (await (await fetch(`http://127.0.0.1:${fs.readFileSync(portFile, 'utf8').split('\n')[0]}/json`)).json()).find(t => t.type === 'page');
  const ws = new WebSocket(tab.webSocketDebuggerUrl); await new Promise(r => ws.onopen = r);
  let id = 0, loads = 0; const waiting = {}; ws.onmessage = m => { const d = JSON.parse(m.data); if (/frameNavigated|targetCrashed|exceptionThrown/.test(d.method)) { loads++; console.log('      page event: ' + d.method + ' ' + (d.params.frame?.url.replace(/p\/.*/, 'p/...') || JSON.stringify(d.params).slice(0, 300))); } if (waiting[d.id]) waiting[d.id](d); };
  const cdp = (method, params = {}) => new Promise((ok, no) => { waiting[++id] = d => d.error ? no(new Error(method + ': ' + d.error.message)) : ok(d.result); ws.send(JSON.stringify({ id, method, params })); });
  const js = async e => { const r = await cdp('Runtime.evaluate', { expression: e, awaitPromise: true, returnByValue: true, replMode: true }); if (r.exceptionDetails) throw new Error(r.exceptionDetails.exception?.description || r.exceptionDetails.text); return r.result.value; };
  const until = async (e, ms = 8000) => { for (const end = Date.now() + ms; Date.now() < end; await sleep(50)) if (await js(e).catch(() => false)) return true; return false; };
  const tap = async () => { const p = await js(`(()=>{const r=$('go').getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2}})()`); for (const type of ['mousePressed', 'mouseReleased']) await cdp('Input.dispatchMouseEvent', { type, ...p, button: 'left', clickCount: 1 }); };
  const title = () => js(`$('title').textContent`).catch(String);
  for (let i = 0; i < 40 && link() === first; i++) await sleep(100);          // the PC shows a fresh code after each use
  await cdp('Page.enable'); await cdp('Inspector.enable'); await cdp('Page.setBypassCSP', { enabled: true }); await cdp('Emulation.setFocusEmulationEnabled', { enabled: true });
  await cdp('Page.navigate', { url: link() });
  check('the page pairs by QR link', await until(`$('title').textContent==='Ready'`), await js('document.body.innerText').catch(String));
  check('the code leaves the address bar', await js('location.pathname') === '/');
  await tap();
  check('one tap starts it', await until(`$('title').textContent==='Playing' && stats.playing`), [await title(), await js('stats')]);

  // Delay, then quality. Collected after the player, so this is exactly what the phone would play.
  // The recorder runs on the audio thread too, because one on the page itself drops pieces when the page is busy.
  await js(`window.L=[];window.R=[];window.heard=0;await ctx.audioWorklet.addModule(URL.createObjectURL(new Blob(["registerProcessor('recorder',class extends AudioWorkletProcessor{constructor(){super();this.l=new Float32Array(4096);this.r=new Float32Array(4096);this.n=0;this.h=false}process(i,o){const a=i[0][0],b=i[0][1]||a;if(!a)return true;if(!this.h&&a.some(v=>Math.abs(v)>0.01)){this.h=true;this.port.postMessage(0)}this.l.set(a,this.n);this.r.set(b,this.n);if((this.n+=128)===4096){this.port.postMessage([this.l.slice(),this.r.slice()]);this.n=0}return true}})"],{type:'text/javascript'})));
    window.rec=new AudioWorkletNode(ctx,'recorder');rec.port.onmessage=e=>{if(!e.data)heard=performance.timeOrigin+performance.now();else if(window.keepIt){L.push(e.data[0]);R.push(e.data[1])}};node.connect(rec);rec.connect(ctx.destination);0`);
  await sleep(500);
  const began = await play(14);
  check('the tone arrives', await until('heard>0', 5000), await js('stats'));
  console.log('      delay from PC to page: ' + Math.round(await js('heard') - began) + ' ms, held in reserve: ' + Math.round(1000 * await js('stats.held')) + ' ms');
  await sleep(1000); const before = await js('stats'); await js('keepIt=true'); await sleep(8000); await js('keepIt=false'); const after = await js('stats');
  const q = await js(`(()=>{const join=a=>{const o=new Float32Array(a.length*4096);a.forEach((b,i)=>o.set(b,i*4096));return o};
    const fit=(x,at,n,hz)=>{let ss=0,cc=0,sc=0,xs=0,xc=0,xx=0;for(let i=0;i<n;i++){const a=2*Math.PI*hz*i/ctx.sampleRate,s=Math.sin(a),c=Math.cos(a),v=x[at+i];ss+=s*s;cc+=c*c;sc+=s*c;xs+=v*s;xc+=v*c;xx+=v*v}const d=ss*cc-sc*sc,a=(xs*cc-xc*sc)/d,b=(xc*ss-xs*sc)/d;return [(xx-a*xs-b*xc)/xx,Math.hypot(a,b)]};
    const test=(x,hz)=>{let worst=0,low=9,high=0,off=0;for(let at=0;at+1024<=x.length;at+=1024){let best=[9,0],f=hz;for(const step of [1e-3,1e-4,1e-5]){const mid=f;for(let k=-10;k<=10;k++){const h=mid+hz*k*step,r=fit(x,at,1024,h);if(r[0]<best[0]){best=r;f=h}}}worst=Math.max(worst,best[0]);low=Math.min(low,best[1]);high=Math.max(high,best[1]);off=Math.max(off,Math.abs(f/hz-1))}return {noise:Math.round(10*Math.log10(worst)),low,high,off}};
    const l=join(L),r=join(R);return {l:test(l,1000),r:test(r,10000),seconds:l.length/ctx.sampleRate}})()`);
  console.log('      measured ' + q.seconds.toFixed(1) + ' s: worst noise ' + q.l.noise + ' dB low tone, ' + q.r.noise + ' dB high tone, level ' + q.l.low.toFixed(4) + ' to ' + q.l.high.toFixed(4) + ' (sent 0.0488)');
  check('clean sound, left and right in place', q.l.noise < -50 && q.r.noise < -50 && q.seconds > 7, q);
  check('no gaps or jumps', after.gaps === before.gaps && after.skips === before.skips, [before, after]);
  // Some outputs, such as a TV, apply their own volume before Windows hands the sound over. So compare it with itself.
  const levels = [q.l.low, q.l.high, q.r.low, q.r.high];
  check('steady loudness, equal on both sides', Math.max(...levels) / Math.min(...levels) < 1.03 && Math.max(...levels) < 0.0518, q);
  const cpu = pid => +execFileSync('powershell.exe', ['-NoProfile', '-Command', `$p=Get-Process -Id ${pid};$a=$p.CPU;Start-Sleep 4;$p.Refresh();[math]::Round(($p.CPU-$a)/4*100,1);`], { encoding: 'utf8' }).trim();
  console.log('      app while streaming: ' + cpu(app.pid) + '% of one processor core');
  await sleep(3000);
  check('stays connected while the PC is silent', await title() === 'Playing' && await js('stats.playing'), await js('stats'));
  await js(`$('smooth').click()`);
  check('smoother mode keeps more in reserve', await until('stats.playing && stats.held > 0.35'), await js('stats'));
  if (shots) { await js(`pc='My PC';say('Playing','You\\'re hearing My PC.')`); await cdp('Emulation.setDeviceMetricsOverride', { width: 390, height: 640, deviceScaleFactor: 2, mobile: true }); await sleep(300); fs.writeFileSync(path.join(shots, 'page.png'), Buffer.from((await cdp('Page.captureScreenshot')).data, 'base64')); }

  // The PC app closes and comes back
  const gone = new Promise(r => app.on('exit', r)); app.kill(); await gone;
  check('it notices when the PC goes away', await until(`$('title').textContent==='Reconnecting'`), await title());
  app = spawn(exe, ['--test', work, '--port', port, '--device', device[0], '--reverse']);
  check('and comes back by itself, still paired', await until(`$('title').textContent==='Playing' && stats.playing`, 12000), await title());
  await tap();
  check('Stop stops', await until(`$('title').textContent==='Stopped' && !on`), await title());
  await sleep(1500);
  check('the page never reloaded by itself', loads === 1, loads); const log = fs.existsSync(path.join(path.dirname(exe), 'PhoneAudio.log')) ? fs.readFileSync(path.join(path.dirname(exe), 'PhoneAudio.log'), 'utf8') : '';
  check('no errors in the log', !/error|failed|PC sound:/i.test(log), log);
  finish();
})().catch(e => { check('test ran', false, e.stack); finish(); });
