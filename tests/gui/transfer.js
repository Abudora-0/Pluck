// Move and copy from a real File Explorer window. Only a window this test opens is touched,
// and keys are only sent while it, or Pluck, is in front.
const { work, exe, sleep, until, helper, page, check, checks, spawn, spawnSync, fs, path } = require('./lib');

const run = work('transfer');
const data = path.join(run, 'data');
const shots = path.join(run, 'shots');
const source = path.join(run, 'Source');
const dest = path.join(run, 'Dest');
const port = 9341;
const only = process.argv[2];

const ps = (command) => spawnSync('powershell.exe', ['-NoProfile', '-Command', command], { encoding: 'utf8' }).stdout.trim();
const write = (full, text = 'x') => { fs.mkdirSync(path.dirname(full), { recursive: true }); fs.writeFileSync(full, text); };
const fill = (folder) => {
  fs.rmSync(folder, { recursive: true, force: true });
  for (const name of ['a.txt', 'b.txt', 'c d.txt', 'Sub/inner.txt']) write(path.join(folder, name));
};
const list = (folder) => (fs.existsSync(folder) ? fs.readdirSync(folder).sort() : []);

fs.rmSync(run, { recursive: true, force: true, maxRetries: 20, retryDelay: 250 });
for (const dir of [data, shots, path.join(dest, 'Archive', '2026', 'Invoices'), path.join(dest, 'Archive', 'Misc'), path.join(dest, 'Other')]) fs.mkdirSync(dir, { recursive: true });
fill(source);
fs.writeFileSync(path.join(data, 'settings.json'), JSON.stringify({ Folders: [dest], Hotkey: 'Ctrl+Space', TransferHotkey: 'Ctrl+Alt+Shift+Space', ExcludedApps: [] }));
const log = () => { try { return fs.readFileSync(path.join(data, 'pluck.log'), 'utf8'); } catch { return ''; } };
const env = { ...process.env, PLUCK_DATA: data, WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS: `--remote-debugging-port=${port}` };
const menuKey = 'HKCU\\Software\\Classes\\AllFilesystemObjects\\shell\\Pluck';

(async () => {
  const win = helper();
  const app = spawn(exe, [], { env, stdio: 'ignore' });
  const opened = [];
  let panel;

  const explorerPids = () => ps('(Get-Process explorer).Id -join ","').split(',').map(Number);
  const panelWindow = async () => (await win('windows', { pid: app.pid })).find((w) => w.title === 'Pluck' && w.right - w.left < 590);
  const panelShown = () => until('panel', panelWindow, 8000).catch(() => null);
  const panelHidden = () => until('panel to hide', async () => !(await panelWindow()), 5000).catch(() => false);

  // Opens a new Explorer window on a folder and returns it.
  async function explorer(folder) {
    const title = path.basename(folder);
    spawn('explorer.exe', [folder], { detached: true, stdio: 'ignore' }).unref();
    const found = await until(`explorer on ${title}`, async () => {
      for (const pid of explorerPids()) {
        const w = (await win('windows', { pid })).find((x) => x.class === 'CabinetWClass' && x.title.startsWith(title));
        if (w) return w;
      }
    }, 20000);
    opened.push(found.hwnd);
    await sleep(1500);
    return found;
  }

  const keys = async (window, combo) => {
    await win('focus', { hwnd: window.hwnd });
    await sleep(300);
    const answer = await win('chord', { keys: combo, allowed: [window.pid, app.pid] });
    if (!answer.sent) throw new Error(`keys not sent, front is ${JSON.stringify(answer.front)}`);
    await sleep(600);
  };
  // Explorer's own automation object sets the selection and the clipboard, since keys may not reach its file list.
  const select = async (window, all) => { await win('select', { hwnd: window.hwnd, all }); await sleep(300); };
  const selectAll = (window) => select(window, true);
  const clip = async (window, cut) => { await win('clip', { hwnd: window.hwnd, cut }); await sleep(300); };
  const summon = (window) => keys(window, [0x11, 0x12, 0x10, 0x20]);

  async function scenario(name, body) {
    if (only && !name.includes(only)) return;
    console.log(`-- ${name}`);
    try { await body(); } catch (error) {
      check(`${name} ran`, false, `${error.message}\n${JSON.stringify(await win('front'))}\n${log().split('\n').slice(-6).join('\n')}`);
    }
    if (await panelWindow()) { await panel.key('Escape'); await sleep(500); }
  }

  try {
    await until('startup', () => log().includes('Index ready'), 60000);
    panel = await page(port, 'panel.html');
    const window = await explorer(source);

    await scenario('nothing selected', async () => {
      await select(window, false);
      await summon(window);
      await sleep(1200);
      check('no panel without a selection', !(await panelWindow()), JSON.stringify(await panelWindow()));
    });

    await scenario('move', async () => {
      await selectAll(window);
      await summon(window);
      check('the panel appears for the selected files', !!(await panelShown()));
      const text = await panel.text();
      await panel.shot(path.join(shots, 'move.png'));
      check('it names what is moving and from where', /MOVING FROM SOURCE/i.test(text) && text.includes('and 2 more'), text);
      check('it says Move or copy', /MOVE OR COPY/i.test(text) && text.includes('↵ move'), text);
      await panel.type('invoic');
      await panel.shot(path.join(shots, 'move-search.png'));
      check('folders are found', (await panel.text()).includes('Invoices'), await panel.text());
      await panel.key('Enter');
      await until('files to arrive', () => list(path.join(dest, 'Archive', '2026', 'Invoices')).length === 4, 15000);
      check('everything moved', list(source).length === 0 && list(path.join(dest, 'Archive', '2026', 'Invoices')).join() === 'Sub,a.txt,b.txt,c d.txt'.split(',').sort().join(), `${list(source)} | ${list(path.join(dest, 'Archive', '2026', 'Invoices'))}`);
      check('the folder came with its contents', fs.existsSync(path.join(dest, 'Archive', '2026', 'Invoices', 'Sub', 'inner.txt')));
      check('the panel is gone', await panelHidden());
      check('the log says so', await until('move logged', () => /Move of 4 to .*Invoices: Done/.test(log()), 10000).then(() => true, () => false), log());
    });

    await scenario('undo', async () => {
      await keys(window, [0x11, 0x5a]);
      await sleep(2500);
      console.log(`      after Ctrl+Z in Explorer, Source holds: ${list(source).join(', ') || 'nothing'}`);
      check('Explorer can undo a move', list(source).length === 4, `${list(source)}`);
    });

    await scenario('copy', async () => {
      fill(source);
      await sleep(1500);
      await selectAll(window);
      await summon(window);
      await panelShown();
      await panel.type('misc');
      await panel.key('Enter', 2);
      await until('files to arrive', () => list(path.join(dest, 'Archive', 'Misc')).length === 4, 15000);
      check('Ctrl+Enter copies and leaves the originals', list(source).length === 4 && list(path.join(dest, 'Archive', 'Misc')).length === 4, `${list(source)}`);
      check('and the log says copy', await until('copy logged', () => /Copy of 4 to .*Misc: Done/.test(log()), 10000).then(() => true, () => false));
    });

    await scenario('same folder and itself', async () => {
      fill(source);
      await sleep(1500);
      await selectAll(window);
      await summon(window);
      await panelShown();
      await panel.type('source');
      await sleep(600);
      const present = (await panel.text()).toLowerCase().includes('source');
      console.log(`      source folder offered as a destination: ${present}`);
      await panel.type('x');
      await panel.key('Backspace');
    });

    await scenario('clipboard copy', async () => {
      fill(source);
      await sleep(1500);
      await selectAll(window);
      await clip(window, false);
      await summon(window);
      await panelShown();
      const text = await panel.text();
      check('a copied selection defaults to copy', /COPYING FROM SOURCE/i.test(text) && text.includes('↵ copy'), text);
      await panel.shot(path.join(shots, 'copy.png'));
      await panel.key('Escape');
      check('Esc hides the panel', await panelHidden());
      await sleep(500);
      const front = await win('front');
      check('and returns to Explorer', front.hwnd === window.hwnd, JSON.stringify(front));
    });

    await scenario('cut then pick elsewhere', async () => {
      fill(source);
      await sleep(1500);
      await selectAll(window);
      await clip(window, true);
      await summon(window);
      await panelShown();
      const text = await panel.text();
      check('a cut selection stays a move', /MOVING FROM SOURCE/i.test(text) && text.includes('↵ move'), text);
      await panel.type('other');
      await panel.key('Enter');
      await until('files to arrive', () => list(path.join(dest, 'Other')).length === 4, 15000);
      check('files moved to Other', list(source).length === 0 && list(path.join(dest, 'Other')).length === 4, `${list(source)}`);
    });

    await scenario('right-click launch', async () => {
      fill(source);
      await sleep(1500);
      await selectAll(window);
      await win('focus', { hwnd: window.hwnd });
      await sleep(400);
      spawn(exe, ['--transfer'], { env, stdio: 'ignore' });
      check('starting Pluck with --transfer opens the panel', !!(await panelShown()), log().split('\n').slice(-4).join('\n'));
      check('and it shows the same files', /MOVING FROM SOURCE/i.test(await panel.text()), await panel.text());
      await panel.key('Escape');
    });

    await scenario('menu entry', async () => {
      const options = spawn(exe, [], { env, stdio: 'ignore' });
      const settings = await page(port, 'settings.html');
      await sleep(1500);
      const before = spawnSync('reg', ['query', menuKey], { encoding: 'utf8' });
      await settings.shot?.(path.join(shots, 'settings-before.png'));
      await settings.click('#explorerMenu');
      await sleep(700);
      const on = spawnSync('reg', ['query', `${menuKey}\\command`], { encoding: 'utf8' });
      check('the switch adds the right-click entry', on.status === 0 && on.stdout.includes('--transfer'), on.stdout + on.stderr);
      await settings.shot(path.join(shots, 'settings.png'));
      await settings.click('#explorerMenu');
      await sleep(700);
      check('and removes it again', spawnSync('reg', ['query', menuKey]).status !== 0);
      check('it started off', before.status !== 0, before.stdout);
      await settings.click('#changeTransferHotkey');
      await sleep(300);
      await settings.key('K', 2 | 1);
      await sleep(700);
      const saved = JSON.parse(fs.readFileSync(path.join(data, 'settings.json'), 'utf8'));
      check('the transfer hotkey can be changed', saved.TransferHotkey === 'Ctrl+Alt+K', saved.TransferHotkey);
      check('settings page has no errors', settings.problems.length === 0, settings.problems.join('; '));
      await settings.evaluate("document.getElementById('close').click()");
      void options;
    });

    check('panel page has no errors', panel.problems.length === 0, panel.problems.join('; '));
  } catch (error) {
    check('run completed', false, error.stack);
  } finally {
    for (const hwnd of opened) await win('close', { hwnd });
    spawnSync('reg', ['delete', menuKey, '/f']);
    const errors = log().split('\n').filter((l) => /failed|Unhandled|Fatal|Exception/i.test(l));
    console.log(errors.length ? `--- log problems\n${errors.join('\n')}` : '--- no errors in the log');
    app.kill();
    win.kill();
    console.log(`${checks.filter(Boolean).length}/${checks.length} checks passed`);
    process.exit(checks.every(Boolean) ? 0 : 1);
  }
})();
