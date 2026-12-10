// Drives the real app against real dialogs: searching, folders, browsing, picking one or several files,
// Select Folder pickers, the hotkey, rename and pin, the whole PC search, adding folders and settings.
// Usage: node features.js [part of a scenario name]
const { work, exe, folderPicker, sleep, until, helper, page, dialog, check, checks, spawn, spawnSync, fs, path } = require('./lib');

const run = work('features');
const data = path.join(run, 'data');
const demo = path.join(run, 'Demo');
const shots = path.join(run, 'shots');
const extra = path.join(run, 'Extra Folder');
// The whole PC search leaves out AppData, where the temp folder lives, so this file sits beside the repo.
const outside = path.resolve(__dirname, '../../feature-test-tmp');
const port = 9336;

fs.rmSync(run, { recursive: true, force: true, maxRetries: 20, retryDelay: 250 });
fs.rmSync(outside, { recursive: true, force: true });
for (const dir of [data, shots, extra, outside]) fs.mkdirSync(dir, { recursive: true });
const write = (full, text = 'x') => { fs.mkdirSync(path.dirname(full), { recursive: true }); fs.writeFileSync(full, text); };
for (const name of ['Documents/Finance/budget_2026.xlsx', 'Documents/Finance/notes.txt', 'Documents/Finance/Archive/old.txt',
  'Documents/Career/resume.docx', 'Pictures/beach.png', 'Work/Thesis/chapter.docx']) write(path.join(demo, name));
for (let i = 1; i <= 30; i++) write(path.join(demo, 'Work', 'Paging', `pg_${String(i).padStart(2, '0')}.txt`));
write(path.join(extra, 'qqx_only_in_extra.txt'));
// A real picture for the thumbnails, and a file dated a month ago for the date filters.
const picture = path.join(demo, 'Pictures', 'sunset_photo.png');
const oldFile = path.join(demo, 'Documents', 'Finance', 'ledger_last_month.txt');
write(oldFile);
spawnSync('powershell.exe', ['-NoProfile', '-Command', `
  Add-Type -AssemblyName System.Drawing
  $b = New-Object System.Drawing.Bitmap 320, 200
  $g = [System.Drawing.Graphics]::FromImage($b)
  $g.Clear([System.Drawing.Color]::Transparent)
  $g.FillEllipse([System.Drawing.Brushes]::Orange, 60, 20, 200, 160)
  $b.Save('${picture}')
  $old = (Get-Date).AddDays(-30)
  $f = Get-Item '${oldFile}'
  $f.CreationTime = $old
  $f.LastWriteTime = $old`]);
write(path.join(outside, 'zzqv_outside_the_index.txt'));
const roots = ['Documents', 'Pictures', 'Work'].map((d) => path.join(demo, d));
const settingsFile = path.join(data, 'settings.json');
fs.writeFileSync(settingsFile, JSON.stringify({ Folders: roots, Hotkey: 'Ctrl+Space', ExcludedApps: [] }));
const settings = () => JSON.parse(fs.readFileSync(settingsFile, 'utf8'));
const log = () => { try { return fs.readFileSync(path.join(data, 'pluck.log'), 'utf8'); } catch { return ''; } };
const dialogs = () => log().split('\n').filter((l) => / Dialog \w+ class=/.test(l));
const startupValue = () => spawnSync('reg', ['query', 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run', '/v', 'Pluck'], { encoding: 'utf8' });

const only = process.argv[2];
const env = { ...process.env, PLUCK_DATA: data, WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS: `--remote-debugging-port=${port}` };

(async () => {
  const hadStartup = startupValue().status === 0;
  const win = helper();
  const app = spawn(exe, [], { env, stdio: 'ignore' });
  const children = [app];
  let panel;

  const panelWindow = async () => (await win('windows', { pid: app.pid })).find((w) => w.title === 'Pluck' && w.right - w.left < 590); // settings is wider
  const panelShown = () => until('panel', async () => await panelWindow(), 6000).catch(() => null);
  const panelHidden = () => until('panel to hide', async () => !(await panelWindow()), 4000).catch(() => false);
  const text = () => panel.text();
  const lower = async () => (await panel.text()).toLowerCase();
  // Clears the search box the way typing would.
  const clear = () => panel.evaluate("(() => { const q = document.getElementById('query'); q.value = ''; q.dispatchEvent(new Event('input')); })()");

  /** Waits for the next dialog Pluck notices, then for the panel beside it. */
  async function adopt(child) {
    const before = dialogs().length;
    children.push(child);
    await until('dialog', () => dialogs().length > before, 30000);
    child.hwnd = parseInt(/ Dialog (\w+) class=/.exec(dialogs()[before])[1], 16);
    await sleep(1200);
    return child;
  }
  const open = (type, setup = '', left = 80) => adopt(dialog(demo, type, setup, left));

  /** A modern Select Folder picker, shown by the dialog test program. */
  function pickFolderDialog() {
    const child = spawn(folderPicker, ['--pick-folder', demo]);
    let out = '';
    child.stdout.on('data', (d) => { out += d; });
    child.result = new Promise((resolve) => child.on('close', () => resolve(out.trim())));
    child.answer = (ms = 8000) => Promise.race([child.result, sleep(ms).then(() => 'no result')]);
    return adopt(child);
  }

  async function finish(child) {
    if (child.exitCode === null) { child.kill(); await sleep(700); }
  }
  async function scenario(name, body) {
    if (only && !name.includes(only)) return;
    console.log(`-- ${name}`);
    try { await body(); } catch (error) {
      check(`${name} ran`, false, `${error.message}\n${JSON.stringify(await win('front'))}\n${log().split('\n').slice(-6).join('\n')}`);
    }
    for (const child of children.slice(1)) await finish(child);
    children.length = 1;
  }

  try {
    await until('startup', () => log().includes('Index ready'), 60000);
    panel = await page(port, 'panel.html');

    await scenario('live updates', async () => {
      await open('OpenFileDialog');
      write(path.join(demo, 'Documents', 'wvfresh_arrival.txt'));
      await sleep(1200);
      await panel.type('wvfresh');
      check('a file created while the panel is open is found', (await text()).includes('wvfresh_arrival.txt'), await text());
      fs.rmSync(path.join(demo, 'Documents', 'wvfresh_arrival.txt'));
      await sleep(1200);
      check('and disappears when deleted', !(await text()).includes('wvfresh_arrival.txt'), await text());
    });

    await scenario('folders view', async () => {
      const d = await open('OpenFileDialog');
      await panel.key('Tab');
      await panel.type('fin');
      await panel.shot(path.join(shots, 'folders.png'));
      check('Tab switches to folders', (await lower()).includes('find a folder') && (await text()).includes('Finance'), await text());
      await panel.key('Enter');
      await sleep(1500);
      const inside = await lower();
      check('Enter on a folder moves the dialog there and lists its files', inside.includes('find a file in finance') && inside.includes('budget_2026.xlsx'), inside);
      check('the dialog is still open', d.exitCode === null);
      await panel.key('Enter');
      const got = await d.answer();
      check('a file inside it can then be picked', got.startsWith('OK:') && got.includes('\\Finance\\'), got);
    });

    await scenario('dialog moves', async () => {
      const d = await open('OpenFileDialog');
      const place = async (x) => {
        await win('move', { hwnd: d.hwnd, x, y: 150 });
        await sleep(900);
        return [await win('info', { hwnd: d.hwnd }), await panelWindow()];
      };
      let [box, beside] = await place(60);
      check('panel follows to the right edge', beside && beside.left - box.right > 0 && beside.left - box.right < 30, JSON.stringify([box, beside]));
      [box, beside] = await place(1920 - (box.right - box.left) - 20);
      check('panel moves to the left when the right has no room', beside && box.left - beside.right > 0 && box.left - beside.right < 30, JSON.stringify([box, beside]));
      await win('move', { hwnd: d.hwnd, x: 100, y: 100 });
      await win('close', { hwnd: d.hwnd });
      check('cancelling the dialog hides the panel', await panelHidden());
      check('the app gets Cancel', (await d.answer()) === 'CANCEL');
    });

    await scenario('hotkey', async () => {
      const d = await open('OpenFileDialog');
      const mine = [app.pid, d.pid];
      const press = async (keys = [0x11, 0x20]) => { const r = await win('chord', { keys, allowed: mine }); await sleep(900); return r; };
      let front = await win('front');
      check('panel has the keyboard when it appears', front.pid === app.pid, JSON.stringify(front));
      await press();
      front = await win('front');
      check('hotkey in the panel hides it and returns to the dialog', !(await panelWindow()) && front.hwnd === d.hwnd, JSON.stringify(front));
      await press();
      front = await win('front');
      check('hotkey on the dialog brings it back with the keyboard', !!(await panelWindow()) && front.pid === app.pid, JSON.stringify(front));
      front = await win('focus', { hwnd: d.hwnd });
      await sleep(400);
      check('clicking back to the dialog keeps the panel', !!(await panelWindow()), JSON.stringify(front));
      await press();
      front = await win('front');
      check('hotkey from the dialog moves into the panel', front.pid === app.pid, JSON.stringify(front));
    });

    await scenario('rename and pin', async () => {
      let d = await open('SaveFileDialog', "$d.Filter = 'PDF (*.pdf)|*.pdf'; $d.FileName = 'draft.pdf'");
      await panel.click('#rename');
      await panel.type('Signed copy');
      await panel.key('Enter');
      check('the new name shows', (await text()).includes('Signed copy'), await text());
      await panel.type('thes');
      await panel.key('p', 2);
      await panel.shot(path.join(shots, 'pinned.png'));
      check('Ctrl+P pins the folder', await panel.evaluate("[...document.querySelectorAll('.tag')].some(t => t.textContent === 'Pinned')"), await text());
      await panel.key('Enter');
      const got = await d.answer();
      check('save uses the renamed file in the picked folder', got.startsWith('OK:') && /\\Thesis\\Signed copy(\.pdf)?$/i.test(got), got);
      d = await open('SaveFileDialog', "$d.FileName = 'next.txt'");
      await panel.shot(path.join(shots, 'save-empty.png'));
      const empty = await lower();
      check('the pinned folder leads the empty save view', empty.includes('pinned & often used') && empty.includes('thesis'), empty);
      await panel.key('p', 2);
      check('Ctrl+P again unpins it', !(await panel.evaluate("[...document.querySelectorAll('.tag')].some(t => t.textContent === 'Pinned')")), await text());
    });

    await scenario('no file name', async () => {
      const d = await open('SaveFileDialog');
      await panel.type('fin');
      check('without a name Enter only goes to the folder', (await lower()).includes('go here') && (await lower()).includes('goes to'), await text());
      await panel.key('Enter');
      await sleep(1200);
      check('the dialog stays open for the name', d.exitCode === null);
    });

    await scenario('mouse', async () => {
      const d = await open('OpenFileDialog');
      await panel.click('.chip[data-filter="images"]');
      await panel.type('beach');
      check('the Images chip filters', (await text()).includes('beach.png'), await text());
      await panel.click('.row');
      const got = await d.answer();
      check('clicking a row picks it', got.startsWith('OK:') && got.endsWith('beach.png'), got);
    });

    await scenario('browse inside', async () => {
      let d = await open('SaveFileDialog', "$d.FileName = 'x.txt'");
      await panel.type('fin');
      await panel.key('Enter', 8);
      let now = await lower();
      check('Shift+Enter looks inside the folder', now.includes('find a folder in finance') && now.includes('archive'), now);
      await panel.shot(path.join(shots, 'browse-folder.png'));
      await panel.key('Backspace');
      check('Backspace steps back out', !(await lower()).includes('in finance'), await text());
      await finish(d);
      d = await open('OpenFileDialog');
      await panel.type('budget');
      await panel.key('Enter', 8);
      now = await lower();
      check('on a file it shows the folder it is in', now.includes('find a file in finance') && now.includes('notes.txt'), now);
      await panel.shot(path.join(shots, 'browse-file.png'));
      await panel.key('ArrowDown');
      await panel.key('Enter');
      const got = await d.answer();
      check('and a file there can be picked', got.startsWith('OK:') && got.includes('\\Finance\\'), got);
    });

    await scenario('paging', async () => {
      await open('OpenFileDialog');
      await panel.type('pg_');
      const selected = () => panel.evaluate("[...document.querySelectorAll('.row')].findIndex(r => r.getAttribute('aria-selected') === 'true')");
      const total = await panel.evaluate("document.querySelectorAll('.row').length");
      await panel.key('PageDown');
      const first = await selected();
      check('Page Down moves a screenful', first >= 2 && first < total - 1, `${first} of ${total}`);
      for (let i = 0; i < 25; i++) await panel.key('PageDown');
      check('and stops at the end', (await selected()) === total - 1, `${await selected()} of ${total}`);
      for (let i = 0; i < 25; i++) await panel.key('PageUp');
      check('Page Up stops at the top', (await selected()) === 0, await selected());
    });

    await scenario('select folder', async () => {
      const d = await pickFolderDialog();
      const shown = await lower();
      check('a Select Folder picker gets the panel', shown.includes('select folder') && shown.includes('find a folder'), shown);
      await panel.type('thes');
      await panel.shot(path.join(shots, 'select-folder.png'));
      check('it says what Enter does', (await lower()).includes('selects') && (await lower()).includes('select'), await text());
      await panel.key('Enter');
      const got = await d.answer();
      check('Enter returns that folder to the app', /^OK:.*\\Work\\Thesis$/.test(got), got);
    });

    await scenario('pick several', async () => {
      let d = await open('OpenFileDialog');
      await panel.type('budget');
      check('a dialog that takes one file offers no marking', !(await lower()).includes('mark'), await text());
      await finish(d);
      d = await open('OpenFileDialog', '$d.Multiselect = $true');
      check('a dialog that takes several offers marking', (await lower()).includes('ctrl m'), await text());
      await panel.type('budget');
      await panel.key('m', 2);
      await clear();
      await panel.type('notes');
      await panel.key('m', 2);
      check('marked files are counted', (await lower()).includes('2 marked'), await text());
      await clear();
      await panel.type('resume');
      await panel.key('m', 2);
      check('a file from another folder is refused', (await lower()).includes('one folder') && (await lower()).includes('2 marked'), await text());
      await panel.shot(path.join(shots, 'marked.png'));
      await panel.key('Enter');
      const got = await d.answer();
      check('Enter picks all marked files', /^OK:.*\\budget_2026\.xlsx\|.*\\notes\.txt$/.test(got), got);
    });

    await scenario('open anything', async () => {
      // A plain window to press the hotkey over, so the keys never reach anything else.
      const script = "Add-Type -AssemblyName System.Windows.Forms; $f = New-Object System.Windows.Forms.Form -Property @{ Text = 'Pluck host'; TopMost = $true }; $f.ShowDialog()";
      const host = spawn('powershell.exe', ['-NoProfile', '-Sta', '-Command', script]);
      children.push(host);
      const hostWindow = await until('host window', async () => (await win('windows', { pid: host.pid })).find((w) => w.title === 'Pluck host'), 20000);
      await win('focus', { hwnd: hostWindow.hwnd });
      await sleep(500);
      await win('chord', { keys: [0x11, 0x12, 0x4f], allowed: [host.pid, app.pid] });
      check('the open anything hotkey shows the panel', !!(await panelShown()), JSON.stringify(await win('front')));
      check('with no dialog behind it', (await lower()).includes('open anything'), await text());
      await panel.shot(path.join(shots, 'open-anything.png'));
      await panel.key('Tab');
      await panel.type('thes');
      await panel.key('Enter');
      await sleep(1500);
      check('Enter opens the folder that was found', /Opened .*\\Work\\Thesis/.test(log()), log().split('\n').slice(-4).join(' | '));
      check('and the panel goes away', !(await panelWindow()));
      // Close the Explorer window it opened.
      spawnSync('powershell.exe', ['-NoProfile', '-Command',
        "(New-Object -ComObject Shell.Application).Windows() | Where-Object { $_.LocationName -eq 'Thesis' } | ForEach-Object { $_.Quit() }"]);
    });

    await scenario('search everywhere', async () => {
      const d = await open('OpenFileDialog');
      await panel.type('zzqv_outside');
      check('a file outside the index is not found', (await text()).includes('Nothing named'), await text());
      const started = Date.now();
      await panel.key('Tab');
      await until('whole PC result', async () => (await text()).includes('zzqv_outside_the_index.txt'), 90000);
      console.log(`      found after ${((Date.now() - started) / 1000).toFixed(1)} s`);
      await until('walk to end', async () => !(await text()).includes('so far'), 120000);
      await panel.key('Enter');
      const got = await d.answer();
      check('searching every folder finds and picks it', got.startsWith('OK:') && got.endsWith('zzqv_outside_the_index.txt'), got);
    });

    await scenario('widen to whole PC', async () => {
      let d = await open('SaveFileDialog', "$d.FileName = 'x.txt'");
      await panel.type('fin');
      const reach = () => panel.evaluate("(() => { const r = document.getElementById('reach'); return !r.hidden && r.getBoundingClientRect().height > 0; })()");
      check('save: results from the index still offer the whole PC', await reach(), await text());
      await panel.key('Tab');
      check('save: Tab widens the search to the whole PC', (await lower()).includes('anywhere on this pc'), await text());
      check('and the offer goes away', !(await reach()));
      await finish(d);
      d = await open('OpenFileDialog');
      await panel.type('bud');
      check('open: results from the index offer the whole PC', await reach(), await text());
      await panel.key('e', 2);
      check('open: Ctrl+E widens it', (await lower()).includes('anywhere on this pc'), await text());
    });

    await scenario('add folder', async () => {
      await open('OpenFileDialog');
      await panel.key('n', 2);
      const picker = await until('folder picker', async () => (await win('windows', { pid: app.pid })).find((w) => w.class === '#32770'), 10000);
      await sleep(800);
      const filled = await win('pickFolder', { hwnd: picker.hwnd, path: extra });
      await sleep(1500);
      const still = (await win('windows', { pid: app.pid })).find((w) => w.class === '#32770');
      if (still) { await win('pickFolder', { hwnd: still.hwnd, path: extra }); await sleep(1500); }
      check('Ctrl+N adds the chosen folder', settings().Folders.some((f) => f.endsWith('Extra Folder')), `${JSON.stringify(filled)} ${settings().Folders}`);
      check('the panel comes back to the dialog', !!(await panelShown()));
      await panel.type('qqx_only');
      await sleep(800);
      check('files in the new folder are searchable', (await text()).includes('qqx_only_in_extra.txt'), await text());
    });

    await scenario('settings in effect', async () => {
      spawn(exe, [], { env, stdio: 'ignore' });
      const options = await page(port, 'settings.html');
      await sleep(1500);
      const send = (message) => options.evaluate(`window.chrome.webview.postMessage(${JSON.stringify(message)})`);

      await send({ type: 'excludeApp', name: 'powershell.exe' });
      await sleep(500);
      const before = log().split('Staying out').length;
      const excluded = dialog(demo, 'OpenFileDialog');
      children.push(excluded);
      await until('exclusion notice', () => log().split('Staying out').length > before, 20000);
      await sleep(800);
      check('an excluded app gets no panel', !(await panelWindow()), JSON.stringify(await panelWindow()));
      await finish(excluded);
      await send({ type: 'includeApp', name: 'powershell.exe' });

      await send({ type: 'hotkey', text: 'Ctrl+Shift+K' });
      await sleep(600);
      await options.evaluate("document.getElementById('close').click()");
      await sleep(600);
      const d = await open('OpenFileDialog');
      await win('chord', { keys: [0x11, 0x10, 0x4b], allowed: [app.pid, d.pid] });
      await sleep(900);
      check('the new hotkey works', !(await panelWindow()), JSON.stringify(await win('front')));
      await finish(d);

      spawn(exe, [], { env, stdio: 'ignore' });
      const again = await page(port, 'settings.html');
      await sleep(1500);
      if (hadStartup) console.log('      a Pluck startup entry already exists, leaving it alone');
      else {
        await again.click('#startup');
        await sleep(700);
        const on = startupValue();
        check('Start with Windows adds the startup entry', on.status === 0 && on.stdout.includes('Pluck.exe'), on.stdout + on.stderr);
        await again.click('#startup');
        await sleep(700);
        check('and removes it again', startupValue().status !== 0, startupValue().stdout);
      }
      await again.shot(path.join(shots, 'settings.png'));
      check('settings page has no errors', options.problems.concat(again.problems).length === 0, options.problems.concat(again.problems).join('; '));
      await again.evaluate("document.getElementById('close').click()");
    });

    await scenario('thumbnails and copy path', async () => {
      await open('OpenFileDialog');
      // This dialog is not DPI aware, and the panel has to be drawn at the screen's scale all the same.
      const width = await panel.evaluate('window.innerWidth');
      check('the panel is as wide as designed', width > 450 && width <= 460, width);
      await panel.type('sunset');
      const drawn = () => panel.evaluate("[...document.querySelectorAll('img.thumb')].some((i) => i.complete && i.naturalWidth > 0)");
      check('a picture shows its thumbnail', !!(await until('thumbnail', drawn, 8000).catch(() => false)), await panel.evaluate("document.querySelector('.row')?.innerHTML"));
      await panel.shot(path.join(shots, 'thumbnail.png'));
      const clipboard = (...args) => spawnSync('powershell.exe', ['-NoProfile', '-Command', ...args], { encoding: 'utf8' }).stdout.trim();
      const before = clipboard('Get-Clipboard -Raw');
      await panel.key('c', 10);
      await sleep(500);
      check('Ctrl+Shift+C copies the path', clipboard('Get-Clipboard') === picture, clipboard('Get-Clipboard'));
      check('and says so', (await text()).includes('Path copied'), await text());
      spawnSync('powershell.exe', ['-NoProfile', '-Command', '$input | Set-Clipboard'], { input: before });
    });

    await scenario('date filters', async () => {
      await open('OpenFileDialog');
      const pressed = (date) => panel.evaluate(`document.querySelector('.chip[data-date="${date}"]').getAttribute('aria-pressed')`);
      await panel.type('ledger');
      check('an old file is found with no date chosen', (await text()).includes('ledger_last_month.txt'), await text());
      await panel.click('.chip[data-date="today"]');
      check('Today leaves it out', (await text()).includes('Nothing named') && (await lower()).includes('only files from today'), await text());
      await panel.shot(path.join(shots, 'date-none.png'));
      await panel.click('.chip[data-date="today"]');
      check('choosing Today again turns it off', (await pressed('today')) === 'false' && (await text()).includes('ledger_last_month.txt'), await text());
      await clear();
      await panel.click('.chip[data-date="week"]');
      await sleep(500);
      const week = await lower();
      check('with nothing typed it lists the newest first', week.includes('newest first') && week.includes('sunset_photo.png') && !week.includes('ledger_last_month'), week);
      await panel.shot(path.join(shots, 'this-week.png'));
      await panel.key('t', 2);
      await panel.key('t', 2);
      check('Ctrl+T goes round to Today', (await pressed('today')) === 'true' && (await pressed('week')) === 'false');
    });

    check('panel page has no errors', panel.problems.length === 0, panel.problems.join('; '));
  } catch (error) {
    check('run completed', false, error.stack);
  } finally {
    const errors = log().split('\n').filter((l) => /failed|Unhandled|Fatal|Exception/i.test(l));
    console.log(errors.length ? `--- log problems\n${errors.join('\n')}` : '--- no errors in the log');
    if (!hadStartup && startupValue().status === 0) spawnSync('reg', ['delete', 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run', '/v', 'Pluck', '/f']);
    for (const child of children) child.kill();
    win.kill();
    fs.rmSync(outside, { recursive: true, force: true });
    console.log(`${checks.filter(Boolean).length}/${checks.length} checks passed`);
    process.exit(checks.every(Boolean) ? 0 : 1);
  }
})();
