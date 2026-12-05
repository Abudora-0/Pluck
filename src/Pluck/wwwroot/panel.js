'use strict';

const $ = (id) => document.getElementById(id);
const host = window.chrome?.webview;
const send = (message) => host?.postMessage(message);

const state = {
  mode: 'open',
  app: '',
  fileName: '',
  filter: 'all',
  folders: false,
  everywhere: false,
  parents: [],
  seq: 0,
  results: null,
  index: null,
  selected: 0,
  enterPending: false,
};

const query = $('query');
const body = $('body');

const isSave = () => state.mode === 'save';
const isFirstRun = () => state.mode === 'firstRun';
const rows = () => state.results?.groups.flatMap((group) => group.rows) ?? [];
const current = () => rows()[state.selected];
const parent = () => state.parents.at(-1) ?? null;

function el(tag, className, text) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined) node.textContent = text;
  return node;
}

function search() {
  state.seq += 1;
  send({
    type: 'query',
    seq: state.seq,
    text: query.value,
    filter: state.filter,
    folders: isSave() || state.folders,
    everywhere: state.everywhere,
    parent: parent(),
  });
}

function startSession(message) {
  Object.assign(state, {
    mode: message.mode,
    app: message.app,
    fileName: message.fileName,
    typeExtension: message.typeExtension ?? '',
    filter: message.filter,
    folders: false,
    everywhere: false,
    parents: message.parent ? [message.parent] : [],
    results: null,
    selected: 0,
    enterPending: false,
  });
  query.value = '';
  endRename(false);
  $('context').textContent = isFirstRun() ? 'First run' : `${isSave() ? 'Save' : 'Open'} · ${state.app}`;
  renderChrome();
  render();
  if (!isFirstRun()) {
    search();
    query.focus();
  }
}

function renderChrome() {
  const foldersView = isSave() || state.folders;
  $('saving').hidden = !isSave();
  $('search').hidden = isFirstRun();
  $('chips').hidden = isFirstRun() || foldersView;
  let label = foldersView ? 'Find a folder' : 'Find a file';
  if (parent()) label += ` in ${leaf(parent())}`;
  else if (state.everywhere) label += ' anywhere on this PC';
  $('searchLabel').textContent = label;
  for (const chip of $('chips').children) {
    chip.setAttribute('aria-pressed', String(chip.dataset.filter === state.filter));
  }
  renderFileName();
  renderCaret();
}

const leaf = (path) => path.replace(/\\+$/, '').split('\\').pop() || path;

function renderFileName() {
  const name = state.fileName || 'No file name yet';
  const dot = state.fileName.lastIndexOf('.');
  // With extensions hidden in Explorer, the dialog's file type says what will be added.
  const extension = dot > 0 ? state.fileName.slice(dot + 1) : state.typeExtension;
  $('savingName').textContent = name;
  $('savingExt').textContent = extension.toUpperCase();
  $('savingExt').hidden = !extension;
}

function renderCaret() {
  const value = query.value;
  const position = query.selectionStart ?? value.length;
  $('typed').textContent = value;
  $('measure').textContent = value.slice(0, position);
  const x = $('measure').offsetWidth - query.scrollLeft;
  const caret = $('caret');
  caret.style.left = `${x}px`;
  caret.classList.toggle('after', value.length > 0 && position === value.length);
  caret.classList.toggle('inside', position < value.length);
  $('mirror').style.left = `${-query.scrollLeft}px`;
  $('placeholder').hidden = value.length > 0;
}

function render() {
  const results = state.results;
  const view = isFirstRun() ? 'indexing' : results?.state;
  body.replaceChildren();
  $('count').textContent = results?.count ?? '';

  if (view === 'indexing') renderIndexing();
  else if (view === 'none') renderNothing();
  else if (view) renderRows(view === 'empty');

  renderSavesAs();
  renderFooter(view);
}

function renderRows(isEmpty) {
  const compact = isEmpty && !isSave();
  if (compact && !parent()) {
    const invite = rows().length > 0 ? 'Start typing, or take a recent one.' : 'Start typing to find it.';
    body.append(el('div', 'headline invite', invite));
  }
  let index = 0;
  for (const group of state.results.groups) {
    body.append(el('div', 'group label', group.label));
    for (const row of group.rows) body.append(rowElement(row, index++, compact));
  }
  scrollToSelection();
}

function rowElement(row, index, compact) {
  const selected = index === state.selected;
  const button = el('button', compact ? 'row compact' : 'row');
  button.type = 'button';
  button.tabIndex = -1;
  button.title = row.path;
  button.setAttribute('role', 'option');
  button.setAttribute('aria-selected', String(selected));
  button.addEventListener('click', () => {
    state.selected = index;
    pick();
  });

  const name = el('span', 'name');
  if (row.isFolder) name.append(folderIcon(selected));
  name.append(highlighted(row.name, row.matches));

  // The last folder is kept whole where possible, so long paths shorten from the middle.
  const path = el('span', compact || row.isFolder ? 'path plain' : 'path');
  if (row.head) path.append(el('span', 'head', row.head));
  path.append(el('span', 'tail', row.tail));

  const main = el('span', 'main');
  main.append(name, path);
  button.append(el('span', 'rail', row.when), main);
  if (!compact) button.append(sideElement(row, selected));
  return button;
}

function sideElement(row, selected) {
  const side = el('span', 'side');
  if (isSave()) {
    if (row.pinned) side.append(el('span', 'tag', 'Pinned'));
    else if (row.saves > 0) side.append(el('span', 'tag', row.saves === 1 ? '1 save' : `${row.saves} saves`));
    if (selected) side.append(el('span', 'enter', '↵ Save here'));
    return side;
  }
  if (!row.isFolder && row.ext) side.append(el('span', 'tag', row.ext));
  if (selected) side.append(el('span', 'enter', '↵ Enter'));
  else if (row.size) side.append(el('span', 'size', row.size));
  return side;
}

function folderIcon(selected) {
  const ns = 'http://www.w3.org/2000/svg';
  const svg = document.createElementNS(ns, 'svg');
  svg.setAttribute('width', '16');
  svg.setAttribute('height', '16');
  svg.setAttribute('viewBox', '0 0 16 16');
  svg.setAttribute('aria-hidden', 'true');
  const shape = document.createElementNS(ns, 'path');
  shape.setAttribute('d', 'M2 4.5A1.5 1.5 0 013.5 3H6l1.5 1.8h5A1.5 1.5 0 0114 6.3v5.2a1.5 1.5 0 01-1.5 1.5h-9A1.5 1.5 0 012 11.5z');
  shape.setAttribute('fill', 'none');
  shape.setAttribute('stroke', selected ? 'var(--sel-text)' : 'var(--text)');
  shape.setAttribute('stroke-width', '1.3');
  shape.setAttribute('stroke-linejoin', 'round');
  svg.append(shape);
  return svg;
}

/** The name with matched [start, length] runs wrapped in <mark>. */
function highlighted(text, ranges) {
  const span = el('span');
  let done = 0;
  for (const [start, length] of ranges) {
    span.append(text.slice(done, start), el('mark', '', text.slice(start, start + length)));
    done = start + length;
  }
  span.append(text.slice(done));
  return span;
}

function renderNothing() {
  const { query: text, folderCount, everywhere, searching } = state.results;
  const message = el('div', 'message');
  const headline = el('div', 'headline');
  if (searching) {
    headline.textContent = 'Looking everywhere.';
    message.append(headline, el('div', 'note', 'Walking the drives on this PC. Matches appear as they are found.'));
    body.append(message);
    return;
  }

  headline.append('Nothing named ', el('mark', '', text), '.');
  const folders = folderCount === 1 ? 'the one folder' : `the ${folderCount} folders`;
  const note = everywhere
    ? 'Pluck looked through every local drive. System folders are left out.'
    : `Pluck looked through ${folders} it indexes. The file may live somewhere else.`;

  const actions = el('div', 'actions');
  if (!everywhere) actions.append(action('Search every folder on this PC', 'Tab', searchEverywhere, true));
  actions.append(action('Add a folder to Pluck', 'Ctrl N', addFolder, false));
  message.append(headline, el('div', 'note', note), actions);
  body.append(message);
}

function action(label, key, run, primary) {
  const button = el('button', primary ? 'action primary' : 'action');
  button.type = 'button';
  button.append(el('span', '', label), el('small', '', key));
  button.addEventListener('click', run);
  return button;
}

function renderIndexing() {
  const folders = state.index?.folders ?? [];
  const finished = folders.filter((f) => f.state === 'done' || f.state === 'missing').length;
  const scanning = finished < folders.length;
  const message = el('div', 'message');
  message.append(el('div', 'headline', scanning ? 'Getting to know your files.' : 'Ready when you are.'));

  const bar = el('div', 'progress');
  const fill = el('div');
  fill.style.width = `${folders.length ? Math.round((finished / folders.length) * 100) : 0}%`;
  bar.append(fill);
  const noun = folders.length === 1 ? 'folder' : 'folders';
  const progress = scanning ? `Indexing · ${finished} of ${folders.length} ${noun}` : `Indexed · ${folders.length} ${noun}`;
  message.append(bar, el('div', 'progress-text', progress));

  const list = el('div', 'folders');
  const words = { done: 'Done', indexing: 'Indexing', waiting: 'Waiting', missing: 'Not found' };
  for (const folder of folders) {
    const line = el('div', `folder ${folder.state}`);
    line.append(el('span', 'where', folder.path), el('span', 'state', words[folder.state]));
    list.append(line);
  }
  message.append(list);

  let note = 'You can search now. Results fill in as each folder finishes.';
  if (isFirstRun()) note = 'Open any Open or Save dialog and Pluck appears beside it.';
  message.append(el('div', 'note', note));
  body.append(message);
}

function renderSavesAs() {
  const row = isSave() && state.results?.state !== 'none' ? current() : undefined;
  $('savesAs').hidden = !row;
  if (!row) return;
  $('savesAsFolder').textContent = `${shortTrail(row.trail)} › `;
  $('savesAsFile').textContent = state.fileName || '(name from the dialog)';
}

/** The end of a deep path says the most, so earlier folders give way first. */
function shortTrail(trail) {
  const parts = trail.split(' › ');
  return parts.length > 4 ? ['…', ...parts.slice(-3)].join(' › ') : trail;
}

function renderFooter(view) {
  const key = (cap, text) => {
    const span = el('span');
    span.append(el('kbd', '', cap), ` ${text}`);
    return span;
  };
  let hints;
  if (view === 'indexing') {
    hints = [key('Esc', 'dismiss'), el('span', '', 'Runs once, then stays current')];
  } else if (view === 'none') {
    hints = [key('⌫', 'edit'), key('Esc', 'dismiss')];
  } else if (isSave()) {
    hints = [key('↑↓', 'move'), key('↵', 'save here'), key('→', 'open folder'), key('Esc', 'dismiss')];
  } else {
    hints = [key('↑↓', 'move'), key('↵', 'pluck'), key('Tab', state.folders ? 'files' : 'folders'), key('Esc', 'dismiss')];
  }
  $('foot').classList.toggle('dense', isSave() && hints.length > 3);
  $('foot').replaceChildren(...hints);
}

function select(index) {
  const items = body.querySelectorAll('.row');
  if (items.length === 0) return;
  state.selected = (index + items.length) % items.length;
  const top = body.scrollTop;
  render();
  body.scrollTop = top;
  scrollToSelection();
}

function scrollToSelection() {
  const row = body.querySelector('[aria-selected="true"]');
  if (!row) return;
  // The first row keeps the headline and group label above it in view.
  if (state.selected === 0) body.scrollTop = 0;
  else row.scrollIntoView({ block: 'nearest' });
}

function pick() {
  // Enter can beat the results of the last keystroke. Wait for them instead of picking a stale row.
  if (state.results?.seq !== state.seq) {
    state.enterPending = true;
    return;
  }
  const row = current();
  if (row) send({ type: 'pick', path: row.path });
}

function searchEverywhere() {
  state.everywhere = true;
  state.parents = [];
  state.results = null;
  renderChrome();
  render();
  search();
  query.focus();
}

const addFolder = () => send({ type: 'addFolder' });

function refresh() {
  state.selected = 0;
  renderChrome();
  search();
}

function setFilter(filter) {
  state.filter = filter;
  refresh();
  query.focus();
}

function openFolder() {
  const row = current();
  if (!row?.isFolder || row.path === parent()) return false;
  state.parents.push(row.path);
  state.everywhere = false;
  query.value = '';
  refresh();
  return true;
}

function leaveFolder() {
  if (!parent()) return false;
  state.parents.pop();
  refresh();
  return true;
}

function startRename() {
  $('savingFile').hidden = true;
  const input = $('savingInput');
  input.hidden = false;
  input.value = state.fileName;
  input.focus();
  const dot = input.value.lastIndexOf('.');
  input.setSelectionRange(0, dot > 0 ? dot : input.value.length);
}

function endRename(keep) {
  const input = $('savingInput');
  if (input.hidden) return;
  const name = input.value.trim();
  input.hidden = true;
  $('savingFile').hidden = false;
  // These characters are not allowed in Windows file names.
  if (keep && name && !/[\\/:*?"<>|]/.test(name)) {
    state.fileName = name;
    send({ type: 'fileName', name });
  }
  renderFileName();
  renderSavesAs();
  query.focus();
}

function onKey(event) {
  if (!$('savingInput').hidden) {
    if (event.key === 'Enter' || event.key === 'Escape') {
      event.preventDefault();
      endRename(event.key === 'Enter');
    }
    return;
  }
  if (event.key === 'Escape') {
    event.preventDefault();
    send({ type: 'dismiss' });
    return;
  }
  if (isFirstRun()) return;

  const key = event.key;
  if (key === 'ArrowDown' || key === 'ArrowUp') {
    event.preventDefault();
    select(state.selected + (key === 'ArrowDown' ? 1 : -1));
  } else if (key === 'Enter') {
    event.preventDefault();
    if (!event.repeat) pick();
  } else if (key === 'Tab') {
    event.preventDefault();
    if (state.results?.state === 'none' && !state.everywhere) searchEverywhere();
    else if (!isSave()) {
      state.folders = !state.folders;
      state.parents = [];
      refresh();
    }
  } else if (event.ctrlKey && key.toLowerCase() === 'n') {
    event.preventDefault();
    addFolder();
  } else if (event.ctrlKey && key.toLowerCase() === 'p') {
    event.preventDefault();
    const row = current();
    if (isSave() && row) send({ type: 'pin', path: row.path });
  } else if (key === 'ArrowRight' && isSave() && query.selectionStart === query.value.length) {
    if (openFolder()) event.preventDefault();
  } else if ((key === 'ArrowLeft' || key === 'Backspace') && query.value === '') {
    if (leaveFolder()) event.preventDefault();
  }
}

query.addEventListener('input', () => {
  state.selected = 0;
  state.enterPending = false;
  // Clearing the box ends a whole-PC search.
  if (!query.value && state.everywhere) {
    state.everywhere = false;
    renderChrome();
  }
  renderCaret();
  search();
});
for (const name of ['keyup', 'select', 'click', 'scroll']) query.addEventListener(name, renderCaret);
document.addEventListener('selectionchange', renderCaret);
document.addEventListener('keydown', onKey);
// Clicks anywhere should not take the keyboard away from the search box.
document.addEventListener('mousedown', (event) => {
  if (!event.target.closest('input, .scroll')) event.preventDefault();
});
$('chips').addEventListener('click', (event) => {
  const chip = event.target.closest('[data-filter]');
  if (chip) setFilter(chip.dataset.filter);
});
$('rename').addEventListener('click', startRename);
$('savingInput').addEventListener('blur', () => endRename(true));

function onResults(message) {
  if (message.seq !== state.seq) return;
  const keep = state.results?.seq === message.seq ? current()?.path : undefined;
  state.results = message;
  const found = keep ? rows().findIndex((row) => row.path === keep) : -1;
  state.selected = found >= 0 ? found : Math.min(state.selected, Math.max(rows().length - 1, 0));
  render();
  if (state.enterPending && !message.searching) {
    state.enterPending = false;
    pick();
  }
}

host?.addEventListener('message', ({ data }) => {
  if (data.type === 'session') startSession(data);
  else if (data.type === 'results') onResults(data);
  else if (data.type === 'index') {
    state.index = data;
    if (isFirstRun()) render();
  } else if (data.type === 'refresh') search();
  else if (data.type === 'focus') {
    query.focus();
    renderCaret();
  }
});

document.fonts.ready.then(renderCaret);
send({ type: 'ready' });
