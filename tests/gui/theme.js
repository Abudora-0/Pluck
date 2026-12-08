// Themes: an old theme id falls back to black and white, and settings switches every page live.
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
// "gold" was a theme in an older version.
fs.writeFileSync(settingsFile, JSON.stringify({ Folders: ['Documents', 'Work'].map((d) => path.join(demo, d)), Hotkey: 'Ctrl+Space', ExcludedApps: [], Theme: 'gold' }));
const log = () => { try { return fs.readFileSync(path.join(data, 'pluck.log'), 'utf8'); } catch { return ''; } };
const saved = () => JSON.parse(fs.readFileSync(settingsFile, 'utf8')).Theme;
const env = { ...process.env, PLUCK_DATA: data, WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS: `--remote-debugging-port=${port}` };
const themeOf = (ui) => ui.evaluate('document.documentElement.dataset.theme');
const colors = async (ui) => JSON.parse(await ui.evaluate("JSON.stringify([getComputedStyle(document.body).backgroundColor, getComputedStyle(document.body).color])"));

(async () => {
  const app = spawn(exe, [], { env, stdio: 'ignore' });
  const children = [app];
  let dialogs = 0;
  // Shows a save dialog, searches in the panel beside it, and returns the panel's colours.
  async function savePanel(panel, shot) {
    const d = dialog(demo, 'SaveFileDialog', "$d.FileName = 'a.txt'");
    children.push(d);
    dialogs++;
    await until('dialog', () => (log().match(/ Dialog \w+ class=/g) || []).length >= dialogs, 30000);
    await sleep(1500);
    await panel.type('fin');
    await sleep(300);
    await panel.shot(path.join(shots, shot));
    const result = await colors(panel);
    await panel.key('Escape');
    d.kill();
    await sleep(700);
    return result;
  }

  try {
    await until('startup', () => log().includes('Index ready'), 60000);
    const panel = await page(port, 'panel.html');
    check('an unknown theme falls back to black and white', (await themeOf(panel)) === 'mono', await themeOf(panel));
    let [back, text] = await savePanel(panel, 'mono-save.png');
    check('its background is near black', back === 'rgb(10, 10, 10)', back);
    check('and its text is near white', text === 'rgb(222, 222, 222)', text);

    // Open settings by starting Pluck a second time.
    children.push(spawn(exe, [], { env, stdio: 'ignore' }));
    const settings = await page(port, 'settings.html');
    await sleep(1200);
    const chosen = (id) => settings.evaluate(`document.querySelector('[data-theme-id="${id}"]').getAttribute('aria-checked') === 'true'`);
    check('settings opens in black and white', (await themeOf(settings)) === 'mono');
    check('and marks it chosen', await chosen('mono'));
    await settings.evaluate("document.getElementById('themes').scrollIntoView({ block: 'center' })");
    await sleep(300);
    await settings.shot(path.join(shots, 'mono-settings.png'));

    await settings.click('[data-theme-id="light"]');
    await sleep(700);
    check('choosing Light changes the open settings page at once', (await themeOf(settings)) === 'light', await themeOf(settings));
    check('and marks it chosen', await chosen('light'));
    check('and the panel too, while it is hidden', (await themeOf(panel)) === 'light', await themeOf(panel));
    check('and it is saved', saved() === 'light', saved());
    await settings.shot(path.join(shots, 'light-settings.png'));
    [back, text] = await savePanel(panel, 'light-save.png');
    check('the light panel is near white', back === 'rgb(250, 250, 249)', back);
    check('with dark text', text === 'rgb(26, 26, 26)', text);

    await settings.click('[data-theme-id="indigo"]');
    await sleep(700);
    check('choosing Indigo works too', (await themeOf(settings)) === 'indigo' && (await themeOf(panel)) === 'indigo' && saved() === 'indigo');
    await settings.shot(path.join(shots, 'indigo-settings.png'));
    await settings.click('[data-theme-id="mono"]');
    await sleep(700);
    check('and back to black and white', (await themeOf(settings)) === 'mono' && saved() === 'mono');
    check('no errors on either page', settings.problems.length === 0 && panel.problems.length === 0, [...settings.problems, ...panel.problems].join('; '));
  } catch (error) {
    check('run completed', false, error.stack);
  } finally {
    for (const c of children) c.kill();
    console.log(`${checks.filter(Boolean).length}/${checks.length} checks passed`);
    process.exit(checks.every(Boolean) ? 0 : 1);
  }
})();
