// The black and gold theme: starts in it, looks at the panel and settings, switches back live.
const { work, exe, sleep, until, page, dialog, check, checks, spawn, fs, path } = require('./lib');

const run = work('theme');
const data = path.join(run, 'data');
const demo = path.join(run, 'Demo');
const shots = path.join(run, 'shots');
const port = 9371;
fs.rmSync(run, { recursive: true, force: true, maxRetries: 20, retryDelay: 250 });
fs.mkdirSync(shots, { recursive: true });
for (const name of ['Documents/Finance/budget_2026.xlsx', 'Documents/Finance/Archive/old.txt', 'Documents/Career/resume.docx', 'Work/Thesis/chapter.docx']) {
  fs.mkdirSync(path.dirname(path.join(demo, name)), { recursive: true });
  fs.writeFileSync(path.join(demo, name), 'x');
}
const settingsFile = path.join(data, 'settings.json');
fs.mkdirSync(data, { recursive: true });
fs.writeFileSync(settingsFile, JSON.stringify({ Folders: ['Documents', 'Work'].map((d) => path.join(demo, d)), Hotkey: 'Ctrl+Space', ExcludedApps: [], Theme: 'gold' }));
const log = () => { try { return fs.readFileSync(path.join(data, 'pluck.log'), 'utf8'); } catch { return ''; } };
const env = { ...process.env, PLUCK_DATA: data, WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS: `--remote-debugging-port=${port}` };
const themeOf = (ui) => ui.evaluate('document.documentElement.dataset.theme');
const colors = (ui) => ui.evaluate("JSON.stringify([getComputedStyle(document.body).backgroundColor, getComputedStyle(document.body).color])");

(async () => {
  const app = spawn(exe, [], { env, stdio: 'ignore' });
  const children = [app];
  try {
    await until('startup', () => log().includes('Index ready'), 60000);
    const panel = await page(port, 'panel.html');
    check('the panel starts in black and gold', (await themeOf(panel)) === 'gold', await themeOf(panel));
    const d = dialog(demo, 'SaveFileDialog', "$d.FileName = 'a.txt'");
    children.push(d);
    await until('dialog', () => / Dialog \w+ class=/.test(log()), 30000);
    await sleep(1500);
    await panel.type('fin');
    await panel.shot(path.join(shots, 'gold-save.png'));
    const [back, text] = JSON.parse(await colors(panel));
    check('its background is near black', /rgb\(10, 10, 10\)/.test(back), back);
    check('and its text is gold', /rgb\(222, 222, 222\)/.test(text), text);
    await panel.key('Escape');
    d.kill();

    // Open settings by starting Pluck a second time.
    children.push(spawn(exe, [], { env, stdio: 'ignore' }));
    const settings = await page(port, 'settings.html');
    await sleep(1200);
    check('settings opens in black and gold', (await themeOf(settings)) === 'gold');
    check('and marks it chosen', await settings.evaluate("document.querySelector('[data-theme-id=\"gold\"]').getAttribute('aria-checked') === 'true'"));
    await settings.evaluate("document.querySelector('[data-theme-id=\"gold\"]').scrollIntoView({ block: 'center' })");
    await sleep(300);
    await settings.shot(path.join(shots, 'gold-settings.png'));
    await settings.click('[data-theme-id="indigo"]');
    await sleep(700);
    check('choosing Indigo changes the open settings page at once', (await themeOf(settings)) === 'indigo', await themeOf(settings));
    check('and the panel too, while it is hidden', (await themeOf(panel)) === 'indigo', await themeOf(panel));
    check('and it is saved', JSON.parse(fs.readFileSync(settingsFile, 'utf8')).Theme === 'indigo');
    await settings.shot(path.join(shots, 'indigo-settings.png'));
    await settings.click('[data-theme-id="gold"]');
    await sleep(700);
    check('and back to black and gold', (await themeOf(settings)) === 'gold' && JSON.parse(fs.readFileSync(settingsFile, 'utf8')).Theme === 'gold');
    check('no errors on either page', settings.problems.length === 0 && panel.problems.length === 0, [...settings.problems, ...panel.problems].join('; '));
  } catch (error) {
    check('run completed', false, error.stack);
  } finally {
    for (const c of children) c.kill();
    console.log(`${checks.filter(Boolean).length}/${checks.length} checks passed`);
    process.exit(checks.every(Boolean) ? 0 : 1);
  }
})();
