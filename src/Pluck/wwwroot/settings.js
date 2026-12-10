'use strict';

const $ = (id) => document.getElementById(id);
const host = window.chrome?.webview;
const send = (message) => host?.postMessage(message);

const hotkeys = { hotkey: 'Ctrl+Space', transferHotkey: 'Ctrl+Alt+M', launchHotkey: 'Ctrl+Alt+O' };
// Which hotkey is waiting for new keys, if any.
let capturing = null;

function el(tag, className, text) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined) node.textContent = text;
  return node;
}

function cross(size) {
  const ns = 'http://www.w3.org/2000/svg';
  const svg = document.createElementNS(ns, 'svg');
  svg.setAttribute('width', size);
  svg.setAttribute('height', size);
  svg.setAttribute('viewBox', '0 0 12 12');
  svg.setAttribute('aria-hidden', 'true');
  const path = document.createElementNS(ns, 'path');
  path.setAttribute('d', 'M2 2l8 8M10 2l-8 8');
  path.setAttribute('stroke', 'var(--muted)');
  path.setAttribute('stroke-width', '1.5');
  path.setAttribute('stroke-linecap', 'round');
  svg.append(path);
  return svg;
}

function renderFolders(folders) {
  $('folders').replaceChildren(...folders.map((folder) => {
    const row = el('div', 'folder-row');
    // Long paths are cut in the middle so the folder's own name stays readable.
    const cut = folder.replace(/.$/, '').lastIndexOf('\\');
    const path = el('div', 'where');
    path.title = folder;
    if (cut > 0) path.append(el('span', 'head', folder.slice(0, cut)), el('span', 'tail', folder.slice(cut)));
    else path.append(el('span', 'tail', folder));
    const remove = el('button', 'remove');
    remove.type = 'button';
    remove.setAttribute('aria-label', `Remove ${folder}`);
    remove.append(cross(12));
    remove.addEventListener('click', () => send({ type: 'removeFolder', path: folder }));
    row.append(path, remove);
    return row;
  }));
}

function renderApps(apps) {
  const chips = apps.map((name) => {
    const chip = el('button', 'app');
    chip.type = 'button';
    chip.setAttribute('aria-label', `Remove ${name} from excluded apps`);
    chip.append(el('span', '', name), cross(10));
    chip.addEventListener('click', () => send({ type: 'includeApp', name }));
    return chip;
  });
  const add = el('button', 'add');
  add.type = 'button';
  add.append(el('span', 'plus', '+'), el('span', '', 'Add app'));
  add.addEventListener('click', () => {
    if ($('picker').hidden) send({ type: 'listApps' });
    else $('picker').hidden = true;
  });
  $('apps').replaceChildren(...chips, add);
}

function renderRunning(apps) {
  const items = apps.map((name) => {
    const item = el('button', '', name);
    item.type = 'button';
    item.addEventListener('click', () => {
      $('picker').hidden = true;
      send({ type: 'excludeApp', name });
    });
    return item;
  });
  $('running').replaceChildren(...items);
  $('picker').hidden = false;
  $('picker').scrollIntoView({ block: 'nearest' });
}

const hotkeyBoxes = {
  hotkey: { keys: 'keys', button: 'changeHotkey', problem: 'hotkeyProblem' },
  transferHotkey: { keys: 'transferKeys', button: 'changeTransferHotkey', problem: 'transferProblem' },
  launchHotkey: { keys: 'launchKeys', button: 'changeLaunchHotkey', problem: 'launchProblem' },
};

function renderHotkeys() {
  for (const [name, ids] of Object.entries(hotkeyBoxes)) {
    const keys = $(ids.keys);
    keys.replaceChildren();
    if (capturing === name) {
      keys.textContent = 'Press the new keys, or Esc';
    } else {
      hotkeys[name].split('+').forEach((part, index) => {
        if (index > 0) keys.append('+');
        keys.append(el('kbd', '', part));
      });
    }
    $(ids.button).textContent = capturing === name ? 'Cancel' : 'Change';
  }
}

function setCapturing(name) {
  capturing = name;
  for (const ids of Object.values(hotkeyBoxes)) $(ids.problem).hidden = true;
  renderHotkeys();
}

/** The key name HotkeySpec understands, or null for a bare modifier or unsupported key. */
function keyName({ code }) {
  const letter = /^(?:Key|Digit)([A-Z0-9])$/.exec(code);
  if (letter) return letter[1];
  if (/^F\d{1,2}$/.test(code)) return code;
  const named = {
    Space: 'Space', Tab: 'Tab', Enter: 'Enter', Insert: 'Insert', Delete: 'Delete', Home: 'Home', End: 'End',
    PageUp: 'PageUp', PageDown: 'PageDown', Backquote: '`', Semicolon: ';', Equal: '=', Comma: ',', Minus: '-',
    Period: '.', Slash: '/', BracketLeft: '[', Backslash: '\\', BracketRight: ']', Quote: "'",
  };
  return named[code] ?? null;
}

document.addEventListener('keydown', (event) => {
  if (!capturing) {
    if (event.key === 'Escape') {
      if ($('picker').hidden) send({ type: 'close' });
      else $('picker').hidden = true;
    }
    return;
  }
  event.preventDefault();
  if (event.key === 'Escape') {
    setCapturing(null);
    return;
  }
  const key = keyName(event);
  if (!key) return;
  const parts = [event.ctrlKey && 'Ctrl', event.altKey && 'Alt', event.shiftKey && 'Shift', event.metaKey && 'Win', key];
  const target = capturing;
  setCapturing(null);
  send({ type: target, text: parts.filter(Boolean).join('+') });
});

for (const [name, ids] of Object.entries(hotkeyBoxes)) {
  $(ids.button).addEventListener('click', () => setCapturing(capturing === name ? null : name));
}
$('explorerMenu').addEventListener('click', () => {
  send({ type: 'explorerMenu', on: $('explorerMenu').getAttribute('aria-checked') !== 'true' });
});
$('addFolder').addEventListener('click', () => send({ type: 'addFolder' }));
$('browseApp').addEventListener('click', () => {
  $('picker').hidden = true;
  send({ type: 'browseApp' });
});
$('startup').addEventListener('click', () => {
  send({ type: 'startWithWindows', on: $('startup').getAttribute('aria-checked') !== 'true' });
});
$('autoUpdate').addEventListener('click', () => {
  send({ type: 'autoUpdate', on: $('autoUpdate').getAttribute('aria-checked') !== 'true' });
});
$('close').addEventListener('click', () => send({ type: 'close' }));
for (const button of $('themes').children) {
  button.addEventListener('click', () => send({ type: 'theme', id: button.dataset.themeId }));
}

host?.addEventListener('message', ({ data }) => {
  if (data.type === 'settings') {
    hotkeys.hotkey = data.hotkey;
    hotkeys.transferHotkey = data.transferHotkey;
    hotkeys.launchHotkey = data.launchHotkey;
    renderFolders(data.folders);
    renderApps(data.excluded);
    renderHotkeys();
    $('startup').setAttribute('aria-checked', String(data.startWithWindows));
    $('explorerMenu').setAttribute('aria-checked', String(data.explorerMenu));
    $('autoUpdate').setAttribute('aria-checked', String(data.autoUpdate));
    $('updateNote').textContent = data.installed
      ? 'Asks GitHub once a day, and installs a new version when no file dialog is open.'
      : 'Asks GitHub once a day, and tells you when a new version is out.';
    for (const button of $('themes').children) button.setAttribute('aria-checked', String(button.dataset.themeId === data.theme));
    for (const [name, ids] of Object.entries(hotkeyBoxes)) {
      const problem = data[`${name}Problem`];
      $(ids.problem).textContent = problem ?? '';
      $(ids.problem).hidden = !problem;
    }
  } else if (data.type === 'apps') renderRunning(data.apps);
});

send({ type: 'ready' });
