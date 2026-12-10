'use strict';

const $ = (id) => document.getElementById(id);
const host = window.chrome?.webview;
const send = (message) => host?.postMessage(message);

const flags = { startup: true, desktop: false, menu: false, removeData: false, launch: true };
const views = ['form', 'working', 'finished', 'failed'];

let mode = 'install';
let stage = 'form';

const words = {
  install: { context: 'Setup', title: 'Install Pluck', go: 'Install', working: 'Installing Pluck', done: 'Pluck is ready' },
  update: { context: 'Update', title: 'Update Pluck', go: 'Update', working: 'Updating Pluck', done: 'Pluck is updated' },
  uninstall: { context: 'Uninstall', title: 'Remove Pluck?', go: 'Uninstall', working: 'Removing Pluck', done: 'Pluck is removed' },
};

function show(view) {
  stage = view;
  for (const id of views) $(id).hidden = id !== view;
}

// The middle bar of the big mark starts level with the others and is plucked out as the work goes.
function pluck(percent) {
  document.querySelector('.rail .logo-mid').style.transform = `translateX(${(percent / 100 - 1) * 8}px)`;
}

function setFlag(button, on) {
  button.setAttribute('aria-checked', String(on));
}

function apply(data) {
  mode = data.mode;
  const text = words[mode];
  $('context').textContent = text.context;
  $('title').textContent = text.title;
  $('go').textContent = text.go;
  $('hint').textContent = `Version ${data.version}`;
  $('where').textContent = data.directory;
  $('running').hidden = !data.running;

  const uninstalling = mode === 'uninstall';
  const updating = mode === 'update';
  $('lede').textContent = uninstalling
    ? 'Pluck and its shortcuts come off this PC. Your files are not touched.'
    : updating
      ? `${data.installed === data.version ? `Pluck ${data.version} is already installed. This puts a fresh copy over it.` : `Pluck ${data.installed} is installed. This replaces it with ${data.version}.`} Your folders, history and settings stay as they are.`
      : 'A search panel beside every Open and Save dialog. It installs for you only, so Windows will not ask for administrator rights.';
  $('whereStep').hidden = uninstalling;
  $('whereTitle').textContent = updating ? 'Installed in' : 'Install location';
  $('change').hidden = updating;
  $('optionsStep').hidden = uninstalling || updating;
  $('dataStep').hidden = !uninstalling;
  $('dataPath').textContent = data.dataDirectory;

  Object.assign(flags, { startup: data.options.startup, desktop: data.options.desktop, menu: data.options.menu });
  for (const button of document.querySelectorAll('.switch')) setFlag(button, flags[button.dataset.flag]);
  show('form');
}

function progress(percent, text) {
  $('fill').style.width = `${percent}%`;
  $('meter').setAttribute('aria-valuenow', String(percent));
  $('percent').textContent = `${percent}%`;
  $('step').textContent = text;
  pluck(percent);
}

function buttons({ cancel, go }) {
  $('cancel').hidden = cancel === null;
  $('go').hidden = go === null;
  if (cancel) $('cancel').textContent = cancel;
  if (go) $('go').textContent = go;
}

function begin() {
  const text = words[mode];
  $('workingTitle').textContent = text.working;
  progress(0, 'Starting');
  show('working');
  $('close').disabled = true;
  buttons({ cancel: null, go: null });
  if (mode === 'uninstall') send({ type: 'uninstall', removeData: flags.removeData });
  else send({ type: 'install', startup: flags.startup, desktop: flags.desktop, menu: flags.menu });
}

function finish() {
  const text = words[mode];
  const uninstalling = mode === 'uninstall';
  $('doneTitle').textContent = text.done;
  $('doneLede').textContent = uninstalling ? 'Thanks for trying it.' : '';
  $('doneLede').hidden = !uninstalling;
  $('tips').hidden = uninstalling;
  $('launchRow').hidden = uninstalling;
  $('close').disabled = false;
  show('finished');
  buttons({ cancel: null, go: uninstalling ? 'Close' : 'Finish' });
}

for (const button of document.querySelectorAll('.switch')) {
  button.addEventListener('click', () => {
    flags[button.dataset.flag] = !flags[button.dataset.flag];
    setFlag(button, flags[button.dataset.flag]);
  });
}

$('change').addEventListener('click', () => send({ type: 'chooseDirectory' }));
$('close').addEventListener('click', () => send({ type: 'close' }));
$('cancel').addEventListener('click', () => send({ type: 'close' }));
$('go').addEventListener('click', () => {
  if (stage === 'form') begin();
  else if (stage === 'finished') send({ type: 'finish', launch: mode !== 'uninstall' && flags.launch });
  else send({ type: 'close' });
});

document.addEventListener('keydown', (event) => {
  if (event.key === 'Escape' && stage !== 'working') send({ type: 'close' });
});

host?.addEventListener('message', ({ data }) => {
  if (data.type === 'setup') apply(data);
  else if (data.type === 'directory') $('where').textContent = data.directory;
  else if (data.type === 'progress') progress(data.percent, data.text);
  else if (data.type === 'done') {
    progress(100, 'Done');
    finish();
  } else if (data.type === 'failed') {
    $('error').textContent = data.text;
    $('close').disabled = false;
    show('failed');
    buttons({ cancel: null, go: 'Close' });
  }
});

send({ type: 'ready' });
