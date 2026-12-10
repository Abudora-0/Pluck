'use strict';

const $ = (id) => document.getElementById(id);
const desk = $('desk');
const query = $('query');
const results = $('results');
const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)').matches;

const files = [
  ['Invoice_March_2026.pdf', 'Documents › Clients › Northwind', 'Today'],
  ['inventory-count.xlsx', 'Documents › Shop', 'Thu'],
  ['Interview notes.docx', 'Documents › Hiring', 'Wed'],
  ['passport-scan.pdf', 'Documents › Personal › Scans', 'Nov 21'],
  ['Resume_final.pdf', 'Documents', 'Nov 18'],
  ['logo-export@2x.png', 'Pictures › Brand', 'Nov 14'],
  ['Quarterly report Q3.pptx', 'Documents › Reports', 'Nov 3'],
  ['budget 2026.xlsx', 'Documents › Money', 'Oct 29'],
  ['team-offsite.jpg', 'Pictures › 2026', 'Oct 12'],
  ['rental agreement signed.pdf', 'Desktop › Flat', 'Sep 30'],
  ['meeting-minutes.docx', 'Desktop', 'Sep 8'],
  ['invoice template.docx', 'Documents › Templates', '2025'],
];

const folders = [
  ['Invoices', 'Documents › Clients', 'Today'],
  ['Northwind', 'Documents › Clients', 'Thu'],
  ['Reports', 'Documents', 'Wed'],
  ['Scans', 'Documents › Personal', 'Nov 21'],
  ['Brand', 'Pictures', 'Nov 14'],
  ['Money', 'Documents', 'Oct 29'],
  ['Downloads', 'This PC', 'Oct 20'],
  ['Screenshots', 'Pictures', 'Oct 2'],
  ['Flat', 'Desktop', 'Sep 30'],
  ['Templates', 'Documents', '2025'],
];

const saveName = 'statement-november.pdf';

let mode = 'open';
let matches = [];
let selected = 0;
let busy = false;
let timers = [];

const wait = (ms, run) => timers.push(setTimeout(run, ms));

function stopTimers() {
  timers.forEach(clearTimeout);
  timers = [];
}

/** Whole substrings win; otherwise the letters must appear in order, ideally at word starts. */
function match(name, token) {
  const text = name.toLowerCase();
  const at = text.indexOf(token);
  const boundary = (i) => i === 0 || /[^a-z0-9]/.test(text[i - 1]);
  if (at >= 0) {
    const positions = [...token].map((_, i) => at + i);
    return { score: 200 + (boundary(at) ? 30 : 0) - at, positions };
  }
  const positions = [];
  let from = 0;
  for (const letter of token) {
    const found = text.indexOf(letter, from);
    if (found < 0) return null;
    positions.push(found);
    from = found + 1;
  }
  const starts = positions.filter(boundary).length;
  const spread = positions.at(-1) - positions[0] + 1 - positions.length;
  if (spread > token.length * 2 && starts * 2 <= token.length) return null;
  return { score: 50 + starts * 10 - spread, positions };
}

function search() {
  const tokens = query.value.toLowerCase().split(/\s+/).filter(Boolean);
  const source = mode === 'save' ? folders : files;
  matches = source
    .map(([name, folder, when], order) => {
      const hits = tokens.map((token) => match(name, token));
      if (hits.includes(null)) return null;
      return {
        name,
        folder,
        when,
        order,
        score: hits.reduce((sum, hit) => sum + hit.score, 0),
        marked: new Set(hits.flatMap((hit) => hit.positions)),
      };
    })
    .filter(Boolean)
    .sort((a, b) => b.score - a.score || a.order - b.order);
  selected = 0;
  render();
}

function el(tag, className, text) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined) node.textContent = text;
  return node;
}

function highlighted(item) {
  const name = el('span', 'name');
  let run = '';
  let marked = false;
  const flush = () => {
    if (run) name.append(marked ? el('mark', '', run) : run);
    run = '';
  };
  [...item.name].forEach((letter, i) => {
    if (item.marked.has(i) !== marked) {
      flush();
      marked = !marked;
    }
    run += letter;
  });
  flush();
  return name;
}

function render() {
  results.replaceChildren();
  if (matches.length === 0) {
    results.append(el('div', 'nothing', `Nothing named ${query.value.trim()}.`));
    query.removeAttribute('aria-activedescendant');
    return;
  }
  matches.forEach((item, i) => {
    const row = el('button', 'row');
    row.type = 'button';
    row.id = `row${i}`;
    row.tabIndex = -1;
    row.setAttribute('role', 'option');
    const main = el('span');
    main.append(highlighted(item), el('span', 'folder', item.folder));
    const extension = mode === 'save' ? '' : item.name.split('.').pop().toUpperCase();
    row.append(el('span', 'when', item.when), main);
    if (extension) row.append(el('span', 'ext', extension));
    row.addEventListener('click', () => {
      select(i);
      pluck();
    });
    results.append(row);
  });
  select(selected);
}

function select(index) {
  if (matches.length === 0) return;
  selected = (index + matches.length) % matches.length;
  [...results.children].forEach((row, i) => row.setAttribute('aria-selected', String(i === selected)));
  query.setAttribute('aria-activedescendant', `row${selected}`);
  const row = results.children[selected];
  // Scrolls the list only. scrollIntoView would drag the whole page along.
  if (row.offsetTop - results.offsetTop < results.scrollTop) results.scrollTop = row.offsetTop - results.offsetTop;
  const bottom = row.offsetTop - results.offsetTop + row.offsetHeight;
  if (bottom > results.scrollTop + results.clientHeight) results.scrollTop = bottom - results.clientHeight;
}

function fullPath(item) {
  const folder = item.folder === 'This PC' ? '' : `${item.folder.replaceAll(' › ', '\\')}\\`;
  const path = `C:\\Users\\you\\${folder}${item.name}`;
  return mode === 'save' ? `${path}\\${saveName}` : path;
}

function pluck() {
  const item = matches[selected];
  if (!item || busy) return;
  busy = true;
  const path = fullPath(item);
  const fill = () => {
    $('winInput').textContent = path;
    wait(350, () => $('winOk').classList.add('pressed'));
    wait(600, () => confirm(item, path));
  };
  if (reducedMotion) fill();
  else fly(item.name, results.children[selected]).then(fill);
}

/** Carries the picked name from its row across to the dialog's file name box. */
function fly(name, row) {
  const flyer = $('flyer');
  const origin = desk.getBoundingClientRect();
  const from = row.getBoundingClientRect();
  const to = $('winInput').getBoundingClientRect();
  flyer.textContent = name;
  const at = (x, y) => `translate(${x - origin.left}px, ${y - origin.top}px)`;
  return flyer.animate(
    [
      { transform: at(from.left + 60, from.top + 8), opacity: 1 },
      { transform: at(from.left + 100, from.top + 8), opacity: 1, offset: 0.22 },
      { transform: at(to.left + 4, to.top - 4), opacity: 1 },
    ],
    { duration: 720, easing: 'cubic-bezier(0.6, 0, 0.2, 1)' },
  ).finished;
}

function confirm(item, path) {
  desk.classList.add('confirmed');
  $('doneTitle').textContent = mode === 'save' ? `Saved to ${item.name}.` : 'Opened.';
  $('donePath').textContent = path;
  $('status').textContent = 'That was the whole job.';
  $('again').hidden = false;
}

function reset() {
  stopTimers();
  busy = false;
  desk.classList.remove('confirmed');
  $('winOk').classList.remove('pressed');
  $('winInput').textContent = mode === 'save' ? saveName : '';
  $('status').textContent = 'Type in the panel, then press Enter.';
  $('again').hidden = true;
  query.value = '';
  search();
}

function setMode(next) {
  mode = next;
  const saving = mode === 'save';
  for (const button of document.querySelectorAll('[data-mode]')) {
    button.setAttribute('aria-pressed', String(button.dataset.mode === mode));
  }
  $('winTitle').textContent = saving ? 'Save As' : 'Open';
  $('winOk').textContent = saving ? 'Save' : 'Open';
  $('context').textContent = saving ? 'Save · msedge' : 'Open · msedge';
  $('queryLabel').textContent = saving ? 'Find a folder' : 'Find a file';
  $('verb').textContent = saving ? 'save here' : 'pluck';
  reset();
}

query.addEventListener('input', () => {
  if (busy) {
    const typed = query.value;
    reset();
    query.value = typed;
  }
  search();
});

query.addEventListener('keydown', (event) => {
  if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
    event.preventDefault();
    select(selected + (event.key === 'ArrowDown' ? 1 : -1));
  } else if (event.key === 'Enter') {
    event.preventDefault();
    pluck();
  } else if (event.key === 'Escape') {
    reset();
  }
});

for (const button of document.querySelectorAll('[data-mode]')) {
  button.addEventListener('click', () => setMode(button.dataset.mode));
}

$('again').addEventListener('click', () => {
  reset();
  query.focus({ preventScroll: true });
});

setMode('open');

// Plays once when the demo comes into view, and gets out of the way as soon as someone touches it.
if (!reducedMotion) {
  let playing = false;
  const takeOver = () => {
    observer.disconnect();
    if (!playing) return;
    playing = false;
    reset();
  };
  const observer = new IntersectionObserver(([entry]) => {
    if (!entry.isIntersecting) return;
    observer.disconnect();
    playing = true;
    [...'inv'].forEach((_, i) => wait(900 + i * 260, () => {
      query.value = 'inv'.slice(0, i + 1);
      search();
    }));
    wait(2300, pluck);
    wait(6800, () => {
      playing = false;
      reset();
    });
  }, { threshold: 0.6 });
  observer.observe(desk);
  const stage = document.querySelector('.stage');
  for (const type of ['pointerdown', 'keydown', 'focusin']) stage.addEventListener(type, takeOver, { capture: true });
}
