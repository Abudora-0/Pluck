'use strict';

const $ = (id) => document.getElementById(id);
const host = window.chrome?.webview;
const send = (message) => host?.postMessage(message);

const state = {
  mode: 'open',
  app: '',
  fileName: '',
  filter: 'all',
  date: '',
  folders: false,
  everywhere: false,
  parents: [],
  seq: 0,
  transfer: null,
  results: null,
  index: null,
  selected: 0,
  pendingEnter: null,
  multiple: false,
  marked: [],
  launch: false,
};

// A row held down, until it is let go or pulled far enough to be a drag.
let press = null;
// Set once a drag starts, so letting go over the same row is not read as a click.
let dragged = false;
// Pictures Windows could not draw, so they are not asked for again on every redraw.
const noPicture = new Set();

const query = $('query');
const body = $('body');

const isSave = () => state.mode === 'save';
const isFolderPick = () => state.mode === 'folder';
// Save, Move or copy and Select Folder all want a folder, so they only list folders.
const foldersOnly = () => isSave() || isFolderPick();
const isFirstRun = () => state.mode === 'firstRun';
const isTransfer = () => state.transfer !== null;
// With no file name there is nothing to save yet, so Enter only takes the dialog to the folder.
const enterVerb = () => {
  if (isTransfer()) return state.transfer.copy ? 'Copy here' : 'Move here';
  if (isFolderPick()) return 'Select';
  return state.fileName ? 'Save here' : 'Go here';
};

/** The files being moved, as a short phrase. */
function transferSummary() {
  const { count, names } = state.transfer;
  return count <= 2 ? names.join(' and ') : `${names.join(', ')} and ${count - 2} more`;
}
// Only an Open dialog that takes several files lets them be marked, and only in the files view.
const canMark = () => state.multiple && !foldersOnly() && !state.folders;
const folderOf = (path) => path.slice(0, path.lastIndexOf('\\'));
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
    date: foldersOnly() || state.folders ? '' : state.date,
    folders: foldersOnly() || state.folders,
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
    transfer: message.transfer ?? null,
    filter: message.filter,
    date: '',
    folders: false,
    everywhere: false,
    parents: message.parent ? [message.parent] : [],
    results: null,
    selected: 0,
    pendingEnter: null,
    multiple: message.multiple ?? false,
    marked: [],
    launch: message.launch ?? false,
  });
  query.value = '';
  endRename(false);
  $('context').textContent = isFirstRun() ? 'First run' : isTransfer() ? 'Move or copy' : state.launch ? 'Open anything' : `${isSave() ? 'Save' : isFolderPick() ? 'Select folder' : 'Open'} · ${state.app}`;
  $('notice').hidden = true;
  renderChrome();
  render();
  if (!isFirstRun()) {
    search();
    query.focus();
  }
}

function renderChrome() {
  const foldersView = foldersOnly() || state.folders;
  $('saving').hidden = !isSave();
  $('search').hidden = isFirstRun();
  $('chips').hidden = isFirstRun() || foldersView;
  let label = foldersView ? 'Find a folder' : 'Find a file';
  if (parent()) label += ` in ${leaf(parent())}`;
  else if (state.everywhere) label += ' anywhere on this PC';
  $('searchLabel').textContent = label;
  for (const chip of $('chips').children) {
    const on = chip.dataset.date ? chip.dataset.date === state.date : chip.dataset.filter === state.filter;
    chip.setAttribute('aria-pressed', String(on));
  }
  renderFileName();
  renderCaret();
}

const leaf = (path) => path.replace(/\\+$/, '').split('\\').pop() || path;

function renderFileName() {
  $('rename').hidden = isTransfer();
  if (isTransfer()) {
    const verb = state.transfer.copy ? 'Copying' : 'Moving';
    $('savingLabel').textContent = `${verb} from ${state.transfer.source}`;
    $('savingName').textContent = transferSummary();
    $('savingExt').hidden = true;
    return;
  }
  $('savingLabel').textContent = 'Saving';
  const name = state.fileName || 'No file name yet';
  const dot = state.fileName.lastIndexOf('.');
  // With extensions hidden in Explorer, the dialog's file type says what will be added.
  const extension = dot > 0 ? '' : state.typeExtension || '';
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
  $('count').textContent = canMark() && state.marked.length ? `${state.marked.length} marked` : results?.count ?? '';

  if (view === 'indexing') renderIndexing();
  else if (view === 'none') renderNothing();
  else if (view) renderRows(view === 'empty');

  renderSavesAs();
  renderReach(view);
  renderFooter(view);
}

/** The index only holds the chosen folders, so a typed search can always be widened to the whole PC. */
function canReachEverywhere() {
  return state.results?.state === 'results' && state.results.query !== '' && !state.everywhere && !parent() && !isFirstRun();
}

function renderReach(view) {
  $('reach').hidden = !canReachEverywhere();
  // Tab is free in Save and Move, where there is no files and folders switch.
  $('reachKey').textContent = foldersOnly() ? 'Tab' : 'Ctrl E';
}

function renderRows(isEmpty) {
  const compact = isEmpty && !foldersOnly();
  if (compact && !parent()) {
    let invite = rows().length > 0 ? 'Start typing, or take a recent one.' : 'Start typing to find it.';
    if (state.date) invite = rows().length > 0 ? `${datePhrase()}.` : `Nothing from ${datePhrase().toLowerCase()}.`;
    body.append(el('div', 'headline invite', invite));
  }
  // Last used only means something in a list nobody has searched or opened yet.
  const showWhen = !state.results.query && !parent();
  // A lone group of results needs no heading above it. The search label already says where we are.
  const heading = state.results.groups.length > 1 || state.everywhere || (!state.results.query && !parent());
  let index = 0;
  for (const group of state.results.groups) {
    if (heading) body.append(el('div', 'group label', group.label));
    for (const row of group.rows) body.append(rowElement(row, index++, compact, showWhen));
  }
  scrollToSelection();
}

function rowElement(row, index, compact, showWhen) {
  const selected = index === state.selected;
  const button = el('button', ['row', compact ? 'compact' : '', showWhen ? '' : 'bare'].join(' ').replace(/\s+/g, ' ').trim());
  button.type = 'button';
  button.tabIndex = -1;
  button.title = `${row.path}\nDrag it into another app. Ctrl+Shift+C copies the path.`;
  button.setAttribute('role', 'option');
  button.setAttribute('aria-selected', String(selected));
  if (canMark() && state.marked.includes(row.path)) button.classList.add('marked');
  button.addEventListener('mousedown', (event) => {
    dragged = false;
    if (event.button === 0) press = { x: event.clientX, y: event.clientY, path: row.path };
  });
  button.addEventListener('click', (event) => {
    if (dragged) return;
    state.selected = index;
    if (event.ctrlKey && canMark()) toggleMark(row);
    else pick();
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
  if (showWhen) button.append(el('span', 'rail', row.when));
  button.append(main);
  if (!compact || pictured(row)) button.append(sideElement(row));
  return button;
}

/** Only what the footer cannot say: a pinned folder, or how big a file is. */
function sideElement(row) {
  const side = el('span', 'side');
  if (canMark() && state.marked.includes(row.path)) side.append(el('span', 'tag', 'Marked'));
  else if (row.pinned) side.append(el('span', 'tag', 'Pinned'));
  else if (!row.isFolder && row.size && !pictured(row)) side.append(el('span', 'size', row.size));
  if (pictured(row)) side.append(thumbnail(row));
  return side;
}

const pictured = (row) => row.thumb !== '' && !noPicture.has(row.thumb);

function thumbnail(row) {
  const image = el('img', 'thumb');
  image.alt = '';
  image.draggable = false;
  // Windows has no picture for some files, and those show their size after all.
  image.addEventListener('error', () => {
    noPicture.add(row.thumb);
    image.replaceWith(el('span', 'size', row.size));
  });
  image.src = row.thumb;
  return image;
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

const datePhrase = () => (state.date === 'today' ? 'Today' : 'This week');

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
  let note = everywhere
    ? 'Pluck looked through every local drive. System folders are left out.'
    : `Pluck looked through ${folders} it indexes. The file may live somewhere else.`;
  if (state.date && !foldersOnly() && !state.folders) note += ` Only files from ${datePhrase().toLowerCase()} are shown.`;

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
  const row = foldersOnly() && state.results?.state !== 'none' ? current() : undefined;
  $('savesAs').hidden = !row;
  if (!row) return;
  $('savesAsFolder').textContent = shortTrail(row.trail);
  if (isTransfer()) $('savesAsLabel').textContent = state.transfer.copy ? 'Copies to' : 'Moves to';
  else if (isFolderPick()) $('savesAsLabel').textContent = 'Selects';
  else $('savesAsLabel').textContent = state.fileName ? 'Saves to' : 'Goes to';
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
  } else if (isTransfer()) {
    const [first, second] = state.transfer.copy ? ['copy', 'move'] : ['move', 'copy'];
    hints = [key('↵', first), key('Ctrl ↵', second), key('⇧ ↵', 'open'), key('Esc', 'dismiss')];
  } else if (foldersOnly()) {
    hints = [key('↵', enterVerb().toLowerCase()), key('⇧ ↵', 'open'), key('Ctrl P', current()?.pinned ? 'unpin' : 'pin'), key('Esc', 'dismiss')];
  } else if (state.launch) {
    hints = state.folders
      ? [key('↵', 'open'), key('⇧ ↵', 'inside'), key('Tab', 'files'), key('Esc', 'dismiss')]
      : [key('↵', 'open'), key('Ctrl ↵', 'show'), key('Tab', 'folders'), key('Esc', 'dismiss')];
  } else if (state.folders) {
    hints = [key('↵', 'go'), key('⇧ ↵', 'open'), key('Tab', 'files'), key('Esc', 'dismiss')];
  } else if (state.multiple) {
    const count = state.marked.length;
    hints = [key('↵', count ? `pluck ${count}` : 'pluck'), key('Ctrl M', 'mark'), key('Tab', 'folders'), key('Esc', 'dismiss')];
  } else {
    hints = [key('↵', 'pluck'), key('⇧ ↵', 'folder'), key('Tab', 'folders'), key('Esc', 'dismiss')];
  }
  $('foot').classList.add('dense');
  $('foot').replaceChildren(...hints);
}

function select(index) {
  const count = rows().length;
  if (count === 0) return;
  state.selected = (index + count) % count;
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

/** Moves by a screenful, stopping at either end rather than wrapping around. */
function page(direction) {
  const row = body.querySelector('.row');
  if (!row) return;
  const step = Math.max(1, Math.floor(body.clientHeight / row.offsetHeight) - 1);
  select(Math.min(Math.max(state.selected + direction * step, 0), rows().length - 1));
}

/** Enter can beat the results of the last keystroke. Wait for them instead of acting on a stale row. */
function whenCurrent(action) {
  if (state.results?.seq !== state.seq) state.pendingEnter = action;
  else action();
}

/** Marks a file to pick along with others, or unmarks it. The dialog wants them all from one folder. */
function toggleMark(row) {
  if (!canMark() || !row || row.isFolder) return;
  const at = state.marked.indexOf(row.path);
  if (at >= 0) state.marked.splice(at, 1);
  else if (state.marked.length && folderOf(state.marked[0]) !== folderOf(row.path)) {
    showNotice('Marked files have to be in one folder.');
    return;
  } else state.marked.push(row.path);
  $('notice').hidden = true;
  const top = body.scrollTop;
  render();
  body.scrollTop = top;
}

function showNotice(text) {
  $('notice').textContent = text;
  $('notice').hidden = false;
}

function pick(alternate = false) {
  if (canMark() && state.marked.length && !alternate) {
    send({ type: 'pickMany', paths: state.marked });
    return;
  }
  whenCurrent(() => {
    const row = current();
    if (!row) return;
    // Ctrl+Enter does the other thing: copy instead of move, or for a file, go to its folder.
    if (isTransfer()) {
      send({ type: 'pick', path: row.path, copy: state.transfer.copy !== alternate });
      return;
    }
    // On its own, Pluck opens what was found. Ctrl+Enter shows it in its folder instead.
    if (state.launch) {
      send({ type: 'pick', path: row.path, reveal: alternate });
      return;
    }
    const around = alternate && !foldersOnly();
    send({ type: 'pick', path: around ? row.path.slice(0, row.path.lastIndexOf('\\') + 1) : row.path });
  });
}

/** Ctrl+Shift+C, as in File Explorer: the path of the selected file, or of every marked one. */
function copyPaths() {
  whenCurrent(() => {
    if (canMark() && state.marked.length) send({ type: 'copyPath', paths: state.marked });
    else if (current()) send({ type: 'copyPath', paths: [current().path] });
  });
}

/** Shift+Enter: look inside the selected folder, or for a file, at the folder it is in. */
function browse() {
  whenCurrent(() => {
    const row = current();
    if (row) openFolder(row);
  });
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
$('reach').addEventListener('click', searchEverywhere);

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

/** Today and This week are switches: choosing the one that is on turns it off again. */
function setDate(date) {
  state.date = state.date === date ? '' : date;
  refresh();
  query.focus();
}

const nextDate = () => ({ '': 'today', today: 'week', week: 'week' })[state.date];

function openFolder(row) {
  const folder = row.isFolder ? row.path : row.path.slice(0, row.path.lastIndexOf('\\'));
  if (!folder || folder === parent()) return false;
  state.parents.push(folder);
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
  render();
  query.focus();
}

function onKey(event) {
  // While an input method is still composing a word, Enter and the arrows belong to it.
  if (event.isComposing) return;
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
  } else if (key === 'PageDown' || key === 'PageUp') {
    event.preventDefault();
    page(key === 'PageDown' ? 1 : -1);
  } else if (key === 'Enter') {
    event.preventDefault();
    if (event.repeat) return;
    if (event.shiftKey) browse();
    else pick(event.ctrlKey);
  } else if (key === 'Tab') {
    event.preventDefault();
    if (state.results?.state === 'none' && !state.everywhere) searchEverywhere();
    else if (foldersOnly()) {
      if (canReachEverywhere()) searchEverywhere();
    } else {
      state.folders = !state.folders;
      refresh();
    }
  } else if (event.ctrlKey && event.shiftKey && key.toLowerCase() === 'c') {
    event.preventDefault();
    copyPaths();
  } else if (event.ctrlKey && key.toLowerCase() === 't') {
    event.preventDefault();
    // Any date, Today, This week, then any date again.
    if (!$('chips').hidden) setDate(nextDate());
  } else if (event.ctrlKey && key.toLowerCase() === 'm') {
    event.preventDefault();
    whenCurrent(() => toggleMark(current()));
  } else if (event.ctrlKey && key.toLowerCase() === 'e') {
    event.preventDefault();
    if (canReachEverywhere()) searchEverywhere();
  } else if (event.ctrlKey && key.toLowerCase() === 'n') {
    event.preventDefault();
    addFolder();
  } else if (event.ctrlKey && key.toLowerCase() === 'p') {
    event.preventDefault();
    const row = current();
    if (foldersOnly() && row) send({ type: 'pin', path: row.path });
  } else if (key === 'ArrowRight' && (foldersOnly() || state.folders) && query.selectionStart === query.value.length) {
    if (current()?.isFolder && openFolder(current())) event.preventDefault();
  } else if ((key === 'ArrowLeft' || key === 'Backspace') && query.value === '') {
    if (leaveFolder()) event.preventDefault();
  }
}

query.addEventListener('input', () => {
  $('notice').hidden = true;
  state.selected = 0;
  state.pendingEnter = null;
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
// A page cannot hand real files to another app, so the window starts the drag.
document.addEventListener('mousemove', (event) => {
  if (!press) return;
  if (event.buttons !== 1) {
    press = null;
  } else if (Math.hypot(event.clientX - press.x, event.clientY - press.y) > 6) {
    const { path } = press;
    press = null;
    dragged = true;
    send({ type: 'drag', paths: canMark() && state.marked.includes(path) ? state.marked : [path] });
  }
});
document.addEventListener('mouseup', () => {
  press = null;
});
$('chips').addEventListener('click', (event) => {
  const chip = event.target.closest('.chip');
  if (chip?.dataset.date) setDate(chip.dataset.date);
  else if (chip) setFilter(chip.dataset.filter);
});
$('rename').addEventListener('click', startRename);
$('savingInput').addEventListener('blur', () => endRename(true));

function onResults(message) {
  if (message.seq !== state.seq) return;
  // The same query answered again, because files changed or a disk walk found more.
  const again = state.results?.seq === message.seq;
  if (again && JSON.stringify(message) === JSON.stringify(state.results)) return;
  const keep = again ? current()?.path : undefined;
  const top = body.scrollTop;
  state.results = message;
  const found = keep ? rows().findIndex((row) => row.path === keep) : -1;
  state.selected = found >= 0 ? found : Math.min(state.selected, Math.max(rows().length - 1, 0));
  render();
  if (again) body.scrollTop = top;
  if (state.pendingEnter && !message.searching) {
    const run = state.pendingEnter;
    state.pendingEnter = null;
    run();
  }
}

host?.addEventListener('message', ({ data }) => {
  if (data.type === 'session') startSession(data);
  else if (data.type === 'results') onResults(data);
  else if (data.type === 'index') {
    state.index = data;
    if (isFirstRun()) render();
  } else if (data.type === 'fileName') {
    state.fileName = data.name;
    renderFileName();
    render();
  } else if (data.type === 'notice') showNotice(data.text); else if (data.type === 'refresh') search();
  else if (data.type === 'focus') {
    query.focus();
    renderCaret();
  }
});

document.fonts.ready.then(renderCaret);
send({ type: 'ready' });
