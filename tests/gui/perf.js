// What the running app costs: startup, panel latency, keystroke latency, memory and idle CPU.
const { work, exe, sleep, until, helper, page, dialog, spawn, spawnSync, fs, path } = require('./lib');

const run = work('perf');
const data = path.join(run, 'data');
const port = 9338;
const roots = process.argv.slice(2).length ? process.argv.slice(2) : ['D:\\Code\\Personal Projects', 'C:\\Users\\Deuspeu\\Downloads'];
fs.rmSync(run, { recursive: true, force: true, maxRetries: 20, retryDelay: 250 });
fs.mkdirSync(data, { recursive: true });
fs.writeFileSync(path.join(data, 'settings.json'), JSON.stringify({ Folders: roots, Hotkey: 'Ctrl+Space', ExcludedApps: [] }));
const log = () => { try { return fs.readFileSync(path.join(data, 'pluck.log'), 'utf8'); } catch { return ''; } };
const median = (a) => [...a].sort((x, y) => x - y)[Math.floor(a.length / 2)];
const ps = (command) => spawnSync('powershell.exe', ['-NoProfile', '-Command', command], { encoding: 'utf8' }).stdout.trim();

function usage(appPid) {
  // The app and the browser processes it started: those whose command line names its data folder.
  const json = ps(`$ids = @(${appPid}) + @((Get-CimInstance Win32_Process -Filter "Name='msedgewebview2.exe'" | Where-Object { $_.CommandLine -like '*${data.replace(/\\/g, '\\\\')}*' }).ProcessId); ` +
    `$p = Get-Process -Id $ids -ErrorAction SilentlyContinue; ConvertTo-Json -Compress @{ count = @($p).Count; ws = ($p | Measure-Object WorkingSet64 -Sum).Sum; priv = ($p | Measure-Object PrivateMemorySize64 -Sum).Sum; cpu = ($p | Measure-Object TotalProcessorTime.TotalSeconds -Sum).Sum }`);
  return JSON.parse(json);
}

(async () => {
  const win = helper();
  const env = { ...process.env, PLUCK_DATA: data, WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS: `--remote-debugging-port=${port}` };
  const started = Date.now();
  const app = spawn(exe, [], { env, stdio: 'ignore' });
  try {
    await until('started', () => log().includes('Pluck started'), 60000);
    console.log(`startup to ready: ${((Date.now() - started) / 1000).toFixed(2)} s`);
    await until('index', () => log().includes('Index ready'), 300000);
    console.log(`first full index: ${((Date.now() - started) / 1000).toFixed(2)} s  (${/Index ready: (\d+)/.exec(log())[1]} entries)`);
    const panel = await page(port, 'panel.html');
    await sleep(3000);

    // Dialog to panel latency, polled every few milliseconds.
    const latencies = [];
    for (let round = 0; round < 5; round++) {
      const before = (log().match(/ Dialog \w+ class=/g) ?? []).length;
      const t0 = Date.now();
      const d = dialog(roots[0], 'OpenFileDialog');
      let seen = null;
      while (Date.now() - t0 < 20000 && !seen) {
        const windows = await win('windows', { pid: app.pid });
        if (windows.some((w) => w.title === 'Pluck' && w.right - w.left < 590)) seen = Date.now() - t0;
      }
      latencies.push(seen);
      await sleep(500);
      if (round === 0) await panel.shot(path.join(run, 'panel.png'));
      d.kill();
      await sleep(1000);
      void before;
    }
    console.log(`dialog launched to panel visible (includes starting PowerShell and the dialog itself): ${latencies.join(', ')} ms`);

    // Keystroke to rendered results, inside the page.
    const d = dialog(roots[0], 'OpenFileDialog');
    await until('panel', async () => (await win('windows', { pid: app.pid })).some((w) => w.title === 'Pluck'), 20000);
    await sleep(1500);
    const queries = [['r', 're', 'rep', 'repo', 'repor', 'report'], ['i', 'in', 'inv', 'invo', 'invoi', 'invoic'], ['p', 'pa', 'pac', 'pack', 'packa', 'package'], ['s', 'sr', 'src', 'src c', 'src co', 'src com']];
    const all = [];
    for (const words of queries) {
      const times = await panel.evaluate(`(async () => {
        const q = document.getElementById('query');
        const times = [];
        for (const text of ${JSON.stringify(words)}) {
          const t0 = performance.now();
          await new Promise((resolve) => {
            const onMessage = ({ data }) => {
              if (data.type === 'results' && data.seq === state.seq) { chrome.webview.removeEventListener('message', onMessage); resolve(); }
            };
            chrome.webview.addEventListener('message', onMessage);
            q.value = text;
            q.dispatchEvent(new Event('input'));
          });
          await new Promise((r) => requestAnimationFrame(() => r()));
          times.push(performance.now() - t0);
        }
        q.value = ''; q.dispatchEvent(new Event('input'));
        return times;
      })()`);
      all.push(...times);
      console.log(`typing ${words.at(-1)}: ${times.map((t) => t.toFixed(0)).join(' ')} ms`);
      await sleep(500);
    }
    console.log(`keystroke to painted results: median ${median(all).toFixed(0)} ms, worst ${Math.max(...all).toFixed(0)} ms (${all.length} keystrokes)`);
    d.kill();
    await sleep(1500);

    const busy = usage(app.pid);
    console.log(`memory with ${busy.count} processes: working set ${(busy.ws / 1048576).toFixed(0)} MB, private ${(busy.priv / 1048576).toFixed(0)} MB`);
    const t1 = usage(app.pid);
    await sleep(20000);
    const t2 = usage(app.pid);
    console.log(`idle CPU over 20 s with the panel hidden: ${((t2.cpu - t1.cpu) / 20 * 100 / 8).toFixed(2)} % of the machine (${(t2.cpu - t1.cpu).toFixed(2)} cpu seconds)`);
    console.log(`app alone: working set ${(Number(ps(`(Get-Process -Id ${app.pid}).WorkingSet64`)) / 1048576).toFixed(0)} MB`);
    console.log(`threads in app: ${ps(`(Get-Process -Id ${app.pid}).Threads.Count`)}`);
    panel.close();
  } finally {
    app.kill();
    win.kill();
    process.exit(0);
  }
})();
