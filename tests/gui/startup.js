const { work, spawn, spawnSync, fs, path, sleep } = require('./lib');
const exes = { plain: 'D:\\Code\\Personal Projects\\Pluck\\dist\\Pluck-0.2.0-win-x64-standalone\\Pluck.exe', compressed: 'D:\\Code\\Personal Projects\\Pluck\\dist\\setup-build\\Pluck.exe' };
(async () => {
  for (const round of [1, 2, 3]) for (const [name, exe] of Object.entries(exes)) {
    const data = work('startup-data');
    fs.rmSync(data, { recursive: true, force: true });
    const started = Date.now();
    const child = spawn(exe, [], { env: { ...process.env, PLUCK_DATA: data }, stdio: 'ignore' });
    let ready = 0;
    while (!ready && Date.now() - started < 60000) {
      try { if (fs.readFileSync(path.join(data, 'pluck.log'), 'utf8').includes('Index ready')) ready = Date.now() - started; } catch {}
      await sleep(50);
    }
    console.log(`${name} run ${round}: ${ready} ms`);
    spawnSync('taskkill', ['/F', '/PID', String(child.pid), '/T']);
    await sleep(1500);
  }
  fs.rmSync(work('startup-data'), { recursive: true, force: true });
})();
