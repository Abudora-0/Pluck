// Feature rows, the keyboard and checksum copy buttons.
// The row crossing the middle of the screen is the selected one, like in the panel.
const jobs = document.querySelectorAll('.jobs li');
const watcher = new IntersectionObserver(
  (entries) => {
    for (const entry of entries) entry.target.classList.toggle('on', entry.isIntersecting);
  },
  { rootMargin: '-50% 0px -50% 0px' },
);
jobs.forEach((job) => watcher.observe(job));

// Widths are in keys and every row adds up to 16. An empty name is a gap.
const layout = [
  ['Esc', '1', '2', '3', '4', '5', '6', '7', '8', '9', '0', '-', '=', ['Backspace', 3]],
  [['Tab', 2], 'Q', 'W', 'E', 'R', 'T', 'Y', 'U', 'I', 'O', 'P', '[', ']', ['\\', 2]],
  [['Caps', 2.25], 'A', 'S', 'D', 'F', 'G', 'H', 'J', 'K', 'L', ';', "'", ['Enter', 2.75]],
  [['Shift', 2.25], 'Z', 'X', 'C', 'V', 'B', 'N', 'M', ',', '.', '/', ['Shift', 1.75], 'Up', ''],
  [['Ctrl', 1.5], ['Win', 1.25], ['Alt', 1.25], ['Space', 6.5], ['Alt', 1.25], ['Ctrl', 1.25], 'Left', 'Down', 'Right'],
];
const labels = { Up: '↑', Down: '↓', Left: '←', Right: '→', Backspace: '⌫' };

const board = document.getElementById('board');
const shortcuts = [...document.querySelectorAll('#shortcuts li')];
const used = new Set(shortcuts.flatMap((item) => item.dataset.keys.split(' ')));
const caps = new Map();

for (const row of layout) {
  for (const entry of row) {
    const [name, width] = Array.isArray(entry) ? entry : [entry, 1];
    const cap = document.createElement('span');
    cap.className = used.has(name) ? 'cap used' : 'cap';
    cap.style.gridColumn = `span ${width * 4}`;
    cap.textContent = labels[name] ?? name;
    if (!name) cap.style.visibility = 'hidden';
    board.append(cap);
    // Only the left-hand Shift, Ctrl and Alt light up for a shortcut.
    if (!caps.has(name)) caps.set(name, cap);
  }
}

function light(names) {
  for (const [name, cap] of caps) cap.classList.toggle('lit', names.includes(name));
}

function choose(item) {
  shortcuts.forEach((other) => other.classList.toggle('on', other === item));
  light(item.dataset.keys.split(' '));
}

for (const item of shortcuts) {
  for (const type of ['pointerenter', 'focus', 'click']) item.addEventListener(type, () => choose(item));
}
choose(shortcuts[0]);

const keyNames = {
  Escape: 'Esc', Control: 'Ctrl', ' ': 'Space', CapsLock: 'Caps', Meta: 'Win', PageUp: 'PgUp',
  ArrowUp: 'Up', ArrowDown: 'Down', ArrowLeft: 'Left', ArrowRight: 'Right',
};
const held = new Set();

addEventListener('keydown', (event) => {
  if (event.target.closest?.('input')) return;
  const name = keyNames[event.key] ?? (event.key.length === 1 ? event.key.toUpperCase() : event.key);
  if (!caps.has(name)) return;
  held.add(name);
  shortcuts.forEach((item) => item.classList.remove('on'));
  light([...held]);
});
addEventListener('keyup', (event) => {
  held.delete(keyNames[event.key] ?? event.key.toUpperCase());
  held.delete(keyNames[event.key] ?? event.key);
});
addEventListener('blur', () => held.clear());

for (const button of document.querySelectorAll('.copy')) {
  button.addEventListener('click', async () => {
    await navigator.clipboard.writeText(button.parentElement.querySelector('code').textContent);
    button.textContent = 'Copied';
    setTimeout(() => (button.textContent = 'Copy'), 1600);
  });
}
