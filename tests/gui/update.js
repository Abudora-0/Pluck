// Updates an installed Pluck from a local release feed, with real Setup builds signed by the real key.
// First build the two installers it needs:
//   dotnet publish src/Pluck <setup flags> -o dist/setup-build                    (the new version)
//   dotnet publish src/Pluck <setup flags> -p:Version=0.0.1 -o dist/setup-old     (the one being updated)
// The setup flags are the ones in scripts/release.ps1. Close Pluck first: setup stops every copy.
// Like setup.js it installs into a scratch folder and puts the registry and shortcuts back.
const http = require('http');
const { exe, setupBuild, version, work, sleep, until, dialog, page, check, checks, spawn, spawnSync, fs, path } = require('./lib');

const run = work('update');
const data = path.join(run, 'data');
const target = path.join(run, 'Installed', 'Pluck');
const releases = path.join(run, 'releases');
const oldBuild = path.resolve(__dirname, '../../dist/setup-old/Pluck.exe');
const installed = path.join(target, 'Pluck.exe');
const runKey = 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run';
const uninstallKey = 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\Pluck';
const startLink = path.join(process.env.APPDATA, 'Microsoft', 'Windows', 'Start Menu', 'Programs', 'Pluck.lnk');
// The desktop may live in OneDrive, so ask Windows where it is.
const desktop = spawnSync('powershell.exe', ['-NoProfile', '-Command', "[Environment]::GetFolderPath('DesktopDirectory')"], { encoding: 'utf8' }).stdout.trim();
// Setup overwrites or removes these, so a copy of each is kept and put back.
const links = [startLink, path.join(desktop, 'Pluck.lnk')].map((link) => ({ link, saved: fs.existsSync(link) ? fs.readFileSync(link) : null }));
const reg = (...args) => spawnSync('reg', args, { encoding: 'utf8' });
const read = (file) => { try { return fs.readFileSync(file, 'utf8'); } catch { return ''; } };
const log = () => read(path.join(data, 'pluck.log'));
const settings = () => JSON.parse(read(path.join(data, 'settings.json')) || '{}');
const listed = () => /DisplayVersion\s+REG_SZ\s+(\S+)/.exec(reg('query', uninstallKey).stdout)?.[1];
const running = () => spawnSync('tasklist', ['/FI', 'IMAGENAME eq Pluck.exe', '/FO', 'CSV', '/NH'], { encoding: 'utf8' }).stdout.includes('Pluck.exe');
const stop = async () => { spawnSync('taskkill', ['/F', '/IM', 'Pluck.exe']); await sleep(1500); };

if (running()) {
  console.error('Close Pluck first: this test stops every copy of it.');
  process.exit(1);
}

fs.rmSync(run, { recursive: true, force: true, maxRetries: 20, retryDelay: 250 });
fs.mkdirSync(releases, { recursive: true });
fs.mkdirSync(data, { recursive: true });

const before = {
  run: reg('query', runKey, '/v', 'Pluck').stdout,
  uninstall: reg('query', uninstallKey).status === 0,
};

function sign(file) {
  const result = spawnSync('dotnet', ['run', path.resolve(__dirname, '../../scripts/sign-update.cs'), '--', file], { encoding: 'utf8' });
  if (result.status !== 0) throw new Error(`Signing failed: ${result.stdout}${result.stderr}`);
}

const genuine = path.join(releases, 'genuine.exe');
const tampered = path.join(releases, 'tampered.exe');
const older = path.join(releases, 'older.exe');

// What the fake GitHub currently offers.
let offer = { tag: `v${version}`, file: tampered, sig: `${genuine}.sig` };
const asked = [];
const server = http.createServer((request, response) => {
  asked.push(request.url);
  const base = `http://127.0.0.1:${server.address().port}`;
  const name = `Pluck-Setup-${offer.tag.slice(1)}-win-x64.exe`;
  if (request.url === '/latest') {
    response.end(JSON.stringify({
      tag_name: offer.tag,
      assets: [
        { name, browser_download_url: `${base}/${name}` },
        { name: `${name}.sig`, browser_download_url: `${base}/${name}.sig` },
      ],
    }));
  } else if (request.url === `/${name}.sig`) response.end(fs.readFileSync(offer.sig));
  else if (request.url === `/${name}`) fs.createReadStream(offer.file).pipe(response);
  else response.writeHead(404).end();
});

const writeSettings = (extra = {}) =>
  fs.writeFileSync(path.join(data, 'settings.json'), JSON.stringify({ Folders: [releases], ...extra }));

let env;
const start = (file, port) => spawn(file, [], {
  env: { ...env, WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS: port ? `--remote-debugging-port=${port}` : '' },
  stdio: 'ignore',
});

(async () => {
  try {
    fs.copyFileSync(setupBuild, genuine);
    sign(genuine);
    fs.copyFileSync(oldBuild, older);
    sign(older);
    const bytes = fs.readFileSync(genuine);
    bytes[bytes.length >> 1] ^= 0xff;
    fs.writeFileSync(tampered, bytes);

    await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
    env = {
      ...process.env,
      PLUCK_DATA: data,
      PLUCK_UPDATE_FEED: `http://127.0.0.1:${server.address().port}/latest`,
      PLUCK_UPDATE_SECONDS: '3',
    };

    const renamed = path.join(releases, 'installer.exe');
    fs.copyFileSync(oldBuild, renamed);
    const install = spawnSync(renamed, ['--install', '--silent', '--dir', target], { env, timeout: 60000 });
    check('the old version installs', install.status === 0 && listed() === '0.0.1', `${install.status} ${listed()}`);

    console.log('-- switched off');
    writeSettings({ AutoUpdate: false });
    start(installed, 9361);
    await until('Pluck to start', () => log().includes('Pluck started'), 60000);
    await sleep(8000);
    check('with updates off nothing is asked', asked.length === 0, asked.join(' '));
    spawnSync(installed, [], { env });
    const ui = await page(9361, 'settings.html');
    await sleep(800);
    const note = () => ui.evaluate("document.getElementById('updateNote').innerText");
    const on = () => ui.evaluate("document.getElementById('autoUpdate').getAttribute('aria-checked')");
    check('settings says an installed copy installs updates', (await note()).includes('installs a new version'), await note());
    check('and shows the switch off', (await on()) === 'false');
    await ui.click('#autoUpdate');
    check('the switch turns it on', (await on()) === 'true' && settings().AutoUpdate === true, JSON.stringify(settings()));
    await ui.shot(path.join(run, 'settings.png'));
    check('settings page has no errors', ui.problems.length === 0, ui.problems.join('; '));
    ui.close();
    await stop();

    for (const [name, bad] of [
      ['a tampered installer', { tag: `v${version}`, file: tampered, sig: `${genuine}.sig` }],
      ['an old installer posing as new', { tag: 'v99.0.0', file: older, sig: `${older}.sig` }],
    ]) {
      console.log(`-- ${name}`);
      offer = bad;
      fs.rmSync(path.join(data, 'pluck.log'), { force: true });
      writeSettings();
      start(installed);
      await until('the download to be refused', () => log().includes('thrown away'), 60000);
      // The test's "once a day" is seconds, so stop offering it before looking at what is left.
      offer = { ...bad, tag: 'v0.0.1' };
      await sleep(6000);
      check(`${name} is refused`, !log().includes('Installing Pluck') && listed() === '0.0.1', log());
      const left = fs.existsSync(path.join(data, 'updates')) ? fs.readdirSync(path.join(data, 'updates')) : [];
      check(`${name} is not kept`, !left.some((f) => f.endsWith('.exe') || f.endsWith('.part')), left.join(' '));
      check('Pluck keeps running', running());
      await stop();
    }

    console.log('-- a genuine update, held back by an open dialog');
    offer = { tag: `v${version}`, file: genuine, sig: `${genuine}.sig` };
    fs.rmSync(path.join(data, 'pluck.log'), { force: true });
    writeSettings();
    // Long enough for the dialog to be on screen before the first check.
    env.PLUCK_UPDATE_SECONDS = '8';
    start(installed);
    await until('Pluck to start', () => log().includes('Pluck started'), 60000);
    const open = dialog(releases, 'OpenFileDialog');
    await sleep(20000);
    check('nothing installs while a dialog is open', !log().includes('Installing Pluck') && listed() === '0.0.1', log());
    open.kill();
    await until('the update to install', () => listed() === version, 60000);
    check('it installs once the dialog is gone', log().includes(`Installing Pluck ${version}`), log());
    await until('the new version to start', () => log().split('Pluck started').length > 2, 60000);
    check('the new version is running', running() && settings().LastVersion === version, JSON.stringify(settings()));
    check('it did not try twice', log().split('Installing Pluck').length === 2, log());
    await sleep(12000);
    check('the new version finds nothing newer', log().split('Installing Pluck').length === 2 && running(), log());
    await stop();

    console.log('-- a copy Setup did not install');
    offer = { tag: 'v99.0.0', file: genuine, sig: `${genuine}.sig` };
    asked.length = 0;
    writeSettings();
    env.PLUCK_UPDATE_SECONDS = '3';
    start(exe);
    await until('the news to be remembered', () => settings().UpdateSeen === '99.0.0', 60000);
    check('it only mentions the new version', asked.every((url) => url === '/latest'), asked.join(' '));
    await stop();
  } catch (error) {
    check('run completed', false, error.stack);
  } finally {
    await stop();
    server.close();
    if (fs.existsSync(installed)) spawnSync(installed, ['--uninstall', '--silent'], { env, timeout: 60000 });
    await sleep(6000);
    const runValue = /REG_SZ\s+(.*)/.exec(before.run)?.[1]?.trim();
    if (runValue) reg('add', runKey, '/v', 'Pluck', '/t', 'REG_SZ', '/d', runValue, '/f');
    if (!before.uninstall) reg('delete', uninstallKey, '/f');
    for (const { link, saved } of links) {
      if (saved) fs.writeFileSync(link, saved);
      else fs.rmSync(link, { force: true });
    }
    console.log(`${checks.filter(Boolean).length}/${checks.length} checks passed`);
    process.exit(checks.every(Boolean) ? 0 : 1);
  }
})();
