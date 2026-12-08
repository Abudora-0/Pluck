const { work, sleep, until, check, checks, spawn, spawnSync, fs, path, page } = require('./lib');
const run = work('setup-fail');
fs.rmSync(run, { recursive: true, force: true, maxRetries: 20, retryDelay: 250 });
fs.mkdirSync(path.join(run, 'shots'), { recursive: true });
const setupExe = path.join(run, 'Pluck-Setup-0.2.0-win-x64.exe');
fs.copyFileSync('D:/Code/Personal Projects/Pluck/dist/setup-build/Pluck.exe', setupExe);
const env = { ...process.env, PLUCK_DATA: path.join(run, 'data'), WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS: '--remote-debugging-port=9361' };
const uninstallKey = 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\Pluck';
(async () => {
  const had = spawnSync('reg', ['query', uninstallKey]).status === 0;
  let exited = false;
  const child = spawn(setupExe, ['--dir', 'Z:\\Nowhere\\Pluck'], { env, stdio: 'ignore' });
  child.on('exit', () => { exited = true; });
  try {
    const ui = await page(9361, 'setup.html');
    await sleep(800);
    await ui.evaluate("document.getElementById('go').click()");
    await until('failure', () => ui.evaluate("!document.getElementById('failed').hidden"), 30000);
    await ui.shot(path.join(run, 'shots', 'failed.png'));
    const error = await ui.evaluate("document.getElementById('error').innerText");
    console.log('error shown:', error);
    check('a bad folder shows the stopped screen', error.length > 0);
    check('nothing was registered', spawnSync('reg', ['query', uninstallKey]).status === 0 === had);
    await ui.evaluate("document.getElementById('go').click()");
    await until('exit', () => exited, 20000);
    check('Close ends setup', exited);
    check('page has no errors', ui.problems.length === 0, ui.problems.join('; '));
  } catch (e) { check('ran', false, e.stack); child.kill(); }
  console.log(`${checks.filter(Boolean).length}/${checks.length} checks passed`);
  process.exit(checks.every(Boolean) ? 0 : 1);
})();
