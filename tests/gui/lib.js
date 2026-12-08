// Shared pieces for the tests that drive the real app.
const { spawn, spawnSync } = require('child_process');
const fs = require('fs');
const path = require('path');
const readline = require('readline');
const os = require('os');

/** A folder for one suite's demo files and data, outside the repo. */
const work = (name) => path.join(os.tmpdir(), 'pluck-gui', name);

const exe = process.env.PLUCK_EXE || path.resolve(__dirname, '../../src/Pluck/bin/Debug/net10.0-windows/Pluck.exe');
// Shows a modern Select Folder picker, which Windows PowerShell cannot.
const folderPicker = path.resolve(__dirname, '../Pluck.DialogTests/bin/Release/net10.0-windows/Pluck.DialogTests.exe');
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

async function until(what, check, ms = 20000) {
  const end = Date.now() + ms;
  while (Date.now() < end) {
    const value = await check();
    if (value) return value;
    await sleep(100);
  }
  throw new Error(`Timed out waiting for ${what}`);
}

function helper() {
  const child = spawn('powershell.exe', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', path.join(__dirname, 'helper.ps1')]);
  const answers = [];
  readline.createInterface({ input: child.stdout }).on('line', (line) => answers.shift()?.(JSON.parse(line)));
  child.stderr.on('data', (d) => process.stderr.write(d));
  const ask = (cmd, extra = {}) => new Promise((resolve) => {
    answers.push(resolve);
    child.stdin.write(`${JSON.stringify({ cmd, ...extra })}\n`);
  });
  ask.kill = () => child.kill();
  return ask;
}

async function page(port, name) {
  const target = await until(`page ${name}`, async () => {
    try {
      return (await (await fetch(`http://127.0.0.1:${port}/json`)).json()).find((t) => t.url.includes(name));
    } catch { return null; }
  }, 40000);
  const socket = new WebSocket(target.webSocketDebuggerUrl);
  await new Promise((resolve, reject) => { socket.onopen = resolve; socket.onerror = reject; });
  let id = 0;
  const waiting = new Map();
  const problems = [];
  socket.onmessage = (event) => {
    const m = JSON.parse(event.data);
    if (m.id) waiting.get(m.id)?.(m);
    if (m.method === 'Runtime.exceptionThrown') problems.push(m.params.exceptionDetails.exception?.description);
    if (m.method === 'Log.entryAdded' && m.params.entry.level === 'error') problems.push(m.params.entry.text);
  };
  const call = (method, params = {}) => new Promise((resolve) => {
    waiting.set(++id, (m) => resolve(m.result));
    socket.send(JSON.stringify({ id, method, params }));
  });
  await call('Runtime.enable');
  await call('Log.enable');
  const evaluate = async (expression) => (await call('Runtime.evaluate', { expression, returnByValue: true, awaitPromise: true })).result.value;
  const codes = { Enter: 13, ArrowDown: 40, ArrowUp: 38, ArrowRight: 39, ArrowLeft: 37, Tab: 9, Escape: 27, Backspace: 8, PageDown: 34, PageUp: 33 };
  return {
    problems, evaluate, call,
    async key(key, modifiers = 0) {
      const code = codes[key] ?? key.toUpperCase().charCodeAt(0);
      const base = { key, code: codes[key] ? key : `Key${key.toUpperCase()}`, windowsVirtualKeyCode: code, modifiers };
      await call('Input.dispatchKeyEvent', { type: 'rawKeyDown', ...base });
      await call('Input.dispatchKeyEvent', { type: 'keyUp', ...base });
      await sleep(350);
    },
    async type(text) {
      for (const ch of text) await call('Input.insertText', { text: ch });
      await sleep(500);
    },
    async click(selector, count = 1) {
      const [x, y] = await evaluate(`(() => { const e = document.querySelector(${JSON.stringify(selector)}); e.scrollIntoView({ block: 'center' }); const r = e.getBoundingClientRect(); return [r.left + r.width / 2, r.top + r.height / 2]; })()`);
      for (const type of ['mousePressed', 'mouseReleased']) await call('Input.dispatchMouseEvent', { type, x, y, button: 'left', clickCount: count });
      await sleep(400);
    },
    async shot(file) {
      const result = await call('Page.captureScreenshot', { format: 'png' });
      fs.writeFileSync(file, Buffer.from(result.data, 'base64'));
    },
    text: () => evaluate('document.body.innerText'),
    close: () => socket.close(),
  };
}

function dialog(folder, type, setup = '', left = 80) {
  const script = `
    [Console]::OutputEncoding = [Text.Encoding]::UTF8
    Add-Type -AssemblyName System.Windows.Forms
    $d = New-Object System.Windows.Forms.${type}
    $d.InitialDirectory = '${folder}'
    ${setup}
    $owner = New-Object System.Windows.Forms.Form -Property @{ TopMost = $true; StartPosition = 'Manual'; Left = ${left}; Top = 80 }
    if ($d.ShowDialog($owner) -eq 'OK') { 'OK:' + ($d.FileNames -join '|') } else { 'CANCEL' }`;
  const child = spawn('powershell.exe', ['-NoProfile', '-Sta', '-EncodedCommand', Buffer.from(script, 'utf16le').toString('base64')]);
  let out = '';
  child.stdout.on('data', (d) => { out += d; });
  child.stderr.on('data', () => {});
  child.result = new Promise((resolve) => child.on('close', () => resolve(out.trim())));
  child.answer = (ms = 8000) => Promise.race([child.result, sleep(ms).then(() => 'no result')]);
  return child;
}

const checks = [];
function check(name, ok, detail = '') {
  checks.push(ok);
  console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${ok ? '' : `  -> ${detail}`}`);
}

// The Setup build, made with -p:Installer=true, and the version it carries.
const setupBuild = path.resolve(__dirname, '../../dist/setup-build/Pluck.exe');
const version = /<Version>(.+)<\/Version>/.exec(fs.readFileSync(path.resolve(__dirname, '../../Directory.Build.props'), 'utf8'))[1];

module.exports = { exe, folderPicker, setupBuild, version, work, sleep, until, helper, page, dialog, check, checks, spawn, spawnSync, fs, path };
