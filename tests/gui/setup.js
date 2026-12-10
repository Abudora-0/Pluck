// Installs, updates and uninstalls Pluck with the real Setup exe, into a scratch folder.
// It touches real per-user registry keys and the Start menu, so it restores what it finds and cleans up.
const { work, setupBuild, version, sleep, until, check, checks, spawn, spawnSync, fs, path, page } = require('./lib');

const run = work('setup');
const data = path.join(run, 'data');
const shots = path.join(run, 'shots');
const target = path.join(run, 'Installed', 'Pluck');
const setupExe = path.join(run, 'Pluck-Setup-test-win-x64.exe');
const port = 9351;
const runKey = 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run';
const uninstallKey = 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\Pluck';
const menuKey = 'HKCU\\Software\\Classes\\AllFilesystemObjects\\shell\\Pluck';
const startLink = path.join(process.env.APPDATA, 'Microsoft', 'Windows', 'Start Menu', 'Programs', 'Pluck.lnk');
// The desktop may live in OneDrive, so ask Windows where it is.
const desktop = spawnSync('powershell.exe', ['-NoProfile', '-Command', "[Environment]::GetFolderPath('DesktopDirectory')"], { encoding: 'utf8' }).stdout.trim();
const desktopLink = path.join(desktop, 'Pluck.lnk');
// Setup overwrites or removes these, so a copy of each is kept and put back.
const links = [startLink, desktopLink].map((link) => ({ link, saved: fs.existsSync(link) ? fs.readFileSync(link) : null }));
const reg = (...args) => spawnSync('reg', args, { encoding: 'utf8' });
const exists = (key, name) => (name ? reg('query', key, '/v', name) : reg('query', key)).status === 0;
const log = () => { try { return fs.readFileSync(path.join(data, 'pluck.log'), 'utf8'); } catch { return ''; } };
const env = { ...process.env, PLUCK_DATA: data, WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS: `--remote-debugging-port=${port}` };

fs.rmSync(run, { recursive: true, force: true, maxRetries: 20, retryDelay: 250 });
fs.mkdirSync(shots, { recursive: true });
fs.copyFileSync(setupBuild, setupExe);

// What was there before, so it can be put back.
const before = {
  run: reg('query', runKey, '/v', 'Pluck').stdout,
  menu: exists(menuKey),
  uninstall: exists(uninstallKey),
};
const runValue = /REG_SZ\s+(.*)/.exec(before.run)?.[1]?.trim();

let stages = 0;
// Each stage debugs on its own port, since the Pluck a stage starts keeps the port it inherited.
async function stage(name, exeFile, args, body) {
  const stagePort = port + stages++;
  console.log(`-- ${name}`);
  const child = spawn(exeFile, args, { env: { ...env, WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS: `--remote-debugging-port=${stagePort}` }, stdio: 'ignore' });
  let exited = false;
  child.on('exit', () => { exited = true; });
  try {
    const ui = await page(stagePort, 'setup.html');
    await sleep(800);
    await body(ui);
    check(`${name}: page has no errors`, ui.problems.length === 0, ui.problems.join('; '));
    ui.close();
  } catch (error) {
    check(`${name} ran`, false, error.stack);
  }
  await until(`${name} to exit`, () => exited, 20000).catch(() => child.kill());
}

const view = (ui) => ui.evaluate("['form','working','finished','failed'].find((id) => !document.getElementById(id).hidden)");
const click = (ui, id) => ui.evaluate(`document.getElementById('${id}').click()`);
const text = (ui, id) => ui.evaluate(`document.getElementById('${id}').innerText`);
const flag = (ui, name) => ui.evaluate(`document.querySelector('[data-flag="${name}"]').click()`);

(async () => {
  try {
    await stage('fresh install', setupExe, ['--dir', target], async (ui) => {
      check('it says Install Pluck', (await text(ui, 'title')) === 'Install Pluck', await text(ui, 'title'));
      check('the location is the one given', (await text(ui, 'where')) === target, await text(ui, 'where'));
      await ui.shot(path.join(shots, 'install-form.png'));
      await flag(ui, 'desktop');
      await flag(ui, 'menu');
      await click(ui, 'go');
      await until('install to finish', async () => (await view(ui)) === 'finished', 60000);
      await ui.shot(path.join(shots, 'install-done.png'));
      check('it reports the install is ready', (await text(ui, 'doneTitle')) === 'Pluck is ready');
      check('Pluck.exe is in place', fs.existsSync(path.join(target, 'Pluck.exe')));
      check('its pages came along', fs.existsSync(path.join(target, 'wwwroot', 'panel.html')) && fs.existsSync(path.join(target, 'wwwroot', 'fonts', 'gloock.woff2')));
      check('the Start menu has a shortcut', fs.existsSync(startLink));
      check('and so does the desktop, as asked', fs.existsSync(desktopLink));
      check('Windows lists it for uninstall', exists(uninstallKey, 'UninstallString') && reg('query', uninstallKey, '/v', 'DisplayVersion').stdout.includes(version), reg('query', uninstallKey).stdout);
      check('start with Windows points at the installed exe', reg('query', runKey, '/v', 'Pluck').stdout.includes(path.join(target, 'Pluck.exe')), reg('query', runKey, '/v', 'Pluck').stdout);
      check('the right-click entry is added', exists(`${menuKey}\\command`));
      await click(ui, 'go');
    });

    await until('installed Pluck to start', () => log().includes('Index ready'), 60000).catch(() => {});
    check('the installed Pluck runs and indexes', log().includes('Index ready'), log());
    const settings = fs.existsSync(path.join(data, 'settings.json')) ? JSON.parse(fs.readFileSync(path.join(data, 'settings.json'), 'utf8')) : {};
    check('its first run adopts the installer choices', settings.StartWithWindows === true && settings.ExplorerMenu === true, JSON.stringify(settings));
    const running = spawnSync('tasklist', ['/FI', 'IMAGENAME eq Pluck.exe', '/FO', 'CSV', '/NH'], { encoding: 'utf8' }).stdout;
    check('and it is the installed copy that runs', running.includes('Pluck.exe'), running);

    await stage('update', setupExe, ['--dir', target], async (ui) => {
      check('it says Update Pluck', (await text(ui, 'title')) === 'Update Pluck', await text(ui, 'title'));
      check('it warns that Pluck is running', !(await ui.evaluate("document.getElementById('running').hidden")));
      check('no options are offered', await ui.evaluate("document.getElementById('optionsStep').hidden"));
      await ui.shot(path.join(shots, 'update-form.png'));
      await click(ui, 'go');
      await until('update to finish', async () => (await view(ui)) === 'finished', 60000);
      check('the running copy was closed', !spawnSync('tasklist', ['/FI', 'IMAGENAME eq Pluck.exe', '/FO', 'CSV', '/NH'], { encoding: 'utf8' }).stdout.includes('Pluck.exe'));
      check('the desktop shortcut survived the update', fs.existsSync(desktopLink));
      check('the right-click entry survived the update', exists(`${menuKey}\\command`));
      await flag(ui, 'launch');
      await click(ui, 'go');
    });
    await sleep(1500);
    check('declining Open Pluck now leaves it closed', !spawnSync('tasklist', ['/FI', 'IMAGENAME eq Pluck.exe', '/FO', 'CSV', '/NH'], { encoding: 'utf8' }).stdout.includes('Pluck.exe'));

    await stage('uninstall', path.join(target, 'Pluck.exe'), ['--uninstall'], async (ui) => {
      check('it asks Remove Pluck?', (await text(ui, 'title')) === 'Remove Pluck?', await text(ui, 'title'));
      await flag(ui, 'removeData');
      await ui.shot(path.join(shots, 'uninstall-form.png'));
      await click(ui, 'go');
      await until('uninstall to finish', async () => (await view(ui)) === 'finished', 60000);
      await ui.shot(path.join(shots, 'uninstall-done.png'));
      check('it says Pluck is removed', (await text(ui, 'doneTitle')) === 'Pluck is removed');
      await click(ui, 'go');
    });
    await sleep(6000);
    check('the uninstall entry is gone', !exists(uninstallKey));
    check('the Start menu shortcut is gone', !fs.existsSync(startLink));
    check('the desktop shortcut is gone', !fs.existsSync(desktopLink));
    check('start with Windows is off', !exists(runKey, 'Pluck'));
    check('the right-click entry is gone', !exists(menuKey));
    check('the history and settings were removed, as asked', !fs.existsSync(path.join(data, 'settings.json')));
    check('the program folder is gone', !fs.existsSync(target), fs.existsSync(target) ? fs.readdirSync(target).join(',') : '');
    check('nothing of setup is left in temp', fs.readdirSync(process.env.TEMP).filter((n) => n.startsWith('PluckSetup-')).length === 0, fs.readdirSync(process.env.TEMP).filter((n) => n.startsWith('PluckSetup-')).join(','));

    // The way a package manager runs it: renamed, with no window.
    console.log('-- silent install');
    const renamed = path.join(run, 'installer.exe');
    fs.copyFileSync(setupBuild, renamed);
    const install = spawnSync(renamed, ['--install', '--silent', '--dir', target], { env, timeout: 60000 });
    check('a silent install exits with 0', install.status === 0, String(install.status));
    check('and puts Pluck in place', fs.existsSync(path.join(target, 'Pluck.exe')) && fs.existsSync(path.join(target, 'wwwroot', 'panel.html')));
    const entry = reg('query', uninstallKey).stdout;
    check('Windows lists it from Abudora', /Publisher\s+REG_SZ\s+Abudora/.test(entry), entry);
    check('with a quiet uninstall command', entry.includes('--uninstall --silent'), entry);
    check('it starts with Windows by default', exists(runKey, 'Pluck'));
    check('Pluck was not running, so it is not started', !spawnSync('tasklist', ['/FI', 'IMAGENAME eq Pluck.exe', '/FO', 'CSV', '/NH'], { encoding: 'utf8' }).stdout.includes('Pluck.exe'));

    console.log('-- silent uninstall');
    const remove = spawnSync(path.join(target, 'Pluck.exe'), ['--uninstall', '--silent'], { env, timeout: 60000 });
    check('a silent uninstall exits with 0', remove.status === 0, String(remove.status));
    await sleep(6000);
    check('the uninstall entry is gone again', !exists(uninstallKey));
    check('start with Windows is off again', !exists(runKey, 'Pluck'));
    check('the program folder is gone again', !fs.existsSync(target), fs.existsSync(target) ? fs.readdirSync(target).join(',') : '');
  } catch (error) {
    check('run completed', false, error.stack);
  } finally {
    spawnSync('taskkill', ['/F', '/IM', 'Pluck-Setup-test-win-x64.exe']);
    if (runValue) reg('add', runKey, '/v', 'Pluck', '/t', 'REG_SZ', '/d', runValue, '/f');
    if (!before.menu) reg('delete', menuKey, '/f');
    if (!before.uninstall) reg('delete', uninstallKey, '/f');
    for (const { link, saved } of links) {
      if (saved) fs.writeFileSync(link, saved);
      else fs.rmSync(link, { force: true });
    }
    console.log(`${checks.filter(Boolean).length}/${checks.length} checks passed`);
    process.exit(checks.every(Boolean) ? 0 : 1);
  }
})();
