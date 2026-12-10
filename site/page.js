// Feature rows, the keyboard, checksum copy buttons and the footer strings.
const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)').matches;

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

// Three strings with the proportions of the mark: [start, end, height] as fractions of the box.
const shape = [[0.06, 0.68, 0.25], [0.28, 0.94, 0.5], [0.06, 0.55, 0.75]];
const svg = document.getElementById('strings');
const strings = [...svg.querySelectorAll('path')].map((path, i) => ({ path, i, at: 0.5, amplitude: 0, struck: 0 }));
let size = { width: 0, height: 0 };
let last = null;
let frame = 0;

function draw(string, bend) {
  const [start, end, height] = shape[string.i];
  const x1 = start * size.width;
  const x2 = end * size.width;
  const y = height * size.height;
  const middle = x1 + (x2 - x1) * string.at;
  string.path.setAttribute('d', `M${x1} ${y} Q${middle} ${y + bend * 2} ${x2} ${y}`);
}

function vibrate(now) {
  let moving = false;
  for (const string of strings) {
    if (!string.amplitude) continue;
    const age = (now - string.struck) / 1000;
    const strength = string.amplitude * Math.exp(-age * 2.6);
    if (Math.abs(strength) < 0.4) string.amplitude = 0;
    else moving = true;
    draw(string, string.amplitude ? strength * Math.cos(age * (34 + string.i * 7)) : 0);
  }
  frame = moving ? requestAnimationFrame(vibrate) : 0;
}

function strike(string, at, force) {
  if (reducedMotion) return;
  string.at = at;
  string.amplitude = force;
  string.struck = performance.now();
  frame ||= requestAnimationFrame(vibrate);
}

function measure() {
  size = { width: svg.clientWidth, height: svg.clientHeight };
  strings.forEach((string) => draw(string, 0));
}

function point(event) {
  const box = svg.getBoundingClientRect();
  return { x: event.clientX - box.left, y: event.clientY - box.top };
}

/** A pointer that crosses a string between two moves has plucked it. */
svg.addEventListener('pointermove', (event) => {
  const now = point(event);
  for (const string of strings) {
    const [start, end, height] = shape[string.i];
    const y = height * size.height;
    const at = (now.x / size.width - start) / (end - start);
    if (last && at > 0 && at < 1 && (last.y - y) * (now.y - y) <= 0 && last.y !== now.y) {
      const speed = now.y - last.y;
      strike(string, at, Math.sign(speed) * Math.min(14 + Math.abs(speed) * 1.5, 46));
    }
  }
  last = now;
});
svg.addEventListener('pointerleave', () => (last = null));
svg.addEventListener('pointerdown', (event) => {
  const { x, y } = point(event);
  const nearest = strings.reduce((a, b) =>
    Math.abs(shape[a.i][2] * size.height - y) < Math.abs(shape[b.i][2] * size.height - y) ? a : b);
  const [start, end] = shape[nearest.i];
  strike(nearest, Math.min(Math.max((x / size.width - start) / (end - start), 0.05), 0.95), 34);
});

addEventListener('resize', measure);
measure();

// A single strum the first time the footer shows up, so people know the strings move.
new IntersectionObserver(([entry], observer) => {
  if (!entry.isIntersecting) return;
  observer.disconnect();
  strings.forEach((string, i) => setTimeout(() => strike(string, 0.4, 30), i * 160));
}, { threshold: 0.8 }).observe(svg);
