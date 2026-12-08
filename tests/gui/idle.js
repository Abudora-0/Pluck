// The panel lets its browser go after a quiet spell, and comes back when the next dialog opens.
const { work, exe, sleep, until, page, dialog, check, checks, spawn, spawnSync, fs, path } = require('./lib');

const run = work('idle');
const data = path.join(run, 'data');
const demo = path.join(run, 'Demo');
const port = 9341;
fs.rmSync(run, { recursive: true, force: true, maxRetries: 20, retryDelay: 250 });
fs.mkdirSync(path.join(demo, 'Docs'), { recursive: true });
fs.mkdirSync(data, { recursive: true });
fs.writeFileSync(path.join(demo, 'Docs', 'idle_report.txt'), 'x');
fs.writeFileSync(path.join(data, 'settings.json'), JSON.stringify({ Folders: [path.join(demo, 'Docs')], Hotkey: 'Ctrl+Space', ExcludedApps: [] }));
const log = () => { try { return fs.readFileSync(path.join(data, 'pluck.log'), 'utf8'); } catch { return ''; } };

/** The WebView2 processes started for this run's data folder, and their memory in MB. */
function browsers() {
  const script = `Get-CimInstance Win32_Process -Filter "Name='msedgewebview2.exe'" | Where-Object { $_.CommandLine -like '*${data.replace(/'/g, "''")}*' } | ForEach-Object { $_.WorkingSetSize }`;
  const out = spawnSync('powershell.exe', ['-NoProfile', '-Command', script], { encoding: 'utf8' }).stdout.trim();
  const sizes = out ? out.split(/\s+/).map(Number) : [];
  return { count: sizes.length, mb: Math.round(sizes.reduce((a, b) => a + b, 0) / 1048576) };
}

(async () => {
  const env = { ...process.env, PLUCK_DATA: data, PLUCK_IDLE_SECONDS: '6', WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS: `--remote-debugging-port=${port}` };
  const app = spawn(exe, [], { env, stdio: 'ignore' });
  const kids = [app];
  try {
    await until('startup', () => log().includes('Index ready'), 60000);
    const loaded = browsers();
    console.log(`      loaded: ${loaded.count} browser processes, ${loaded.mb} MB`);
    check('the panel is loaded at start', loaded.count > 0);

    const count = (what) => log().split(what).length - 1;
    // The panel has had no use since start, so it unloads once before any dialog.
    await until('first unload', () => count('Panel unloaded') === 1, 20000);
    let d = dialog(demo, 'OpenFileDialog');
    kids.push(d);
    await until('reload', () => count('Panel loaded again') === 1, 30000);
    let panel = await page(port, 'panel.html');
    await sleep(1500);
    d.kill();
    await until('unload', () => count('Panel unloaded') === 2, 20000);
    await sleep(3000);
    const resting = browsers();
    console.log(`      resting: ${resting.count} browser processes, ${resting.mb} MB`);
    check('after the quiet spell the browser is gone', resting.count === 0, JSON.stringify(resting));

    const started = Date.now();
    d = dialog(demo, 'OpenFileDialog');
    kids.push(d);
    await until('reload', () => count('Panel loaded again') === 2, 30000);
    panel = await page(port, 'panel.html');
    await until('panel ready', async () => (await panel.text()).includes('Find a file') || (await panel.text()).includes('FIND A FILE'), 15000);
    console.log(`      back in ${Date.now() - started} ms after the dialog opened`);
    await panel.type('idle_rep');
    await until('result', async () => (await panel.text()).includes('idle_report.txt'), 10000);
    await panel.key('Enter');
    const got = await d.answer();
    if (!got.startsWith('OK:')) console.log(await panel.text(), log().split(String.fromCharCode(10)).slice(-5).join(' | '));
    check('the next dialog gets a working panel', got.startsWith('OK:') && got.endsWith('idle_report.txt'), got);
    check('no page errors', panel.problems.length === 0, panel.problems.join('; '));
  } catch (error) {
    check('run completed', false, `${error.stack}\n${log().split('\n').slice(-8).join('\n')}`);
  } finally {
    const errors = log().split('\n').filter((l) => /failed|Unhandled|Fatal|Exception/i.test(l));
    console.log(errors.length ? `--- log problems\n${errors.join('\n')}` : '--- no errors in the log');
    for (const kid of kids) kid.kill();
    console.log(`${checks.filter(Boolean).length}/${checks.length} checks passed`);
    process.exit(checks.every(Boolean) ? 0 : 1);
  }
})();
