// The hero: a wall of file names that can be searched and plucked from.
const hero = document.getElementById('hero');
const wall = document.getElementById('wall');
const seek = document.getElementById('seek');
const tally = document.getElementById('tally');
const restore = document.getElementById('restore');
const plucked = document.getElementById('plucked');
const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)').matches;

// The files worth finding. Everything else on the wall is the usual clutter.
const wanted = [
  'Invoice_March_2026.pdf',
  'passport-scan.pdf',
  'Resume_final.pdf',
  'budget 2026.xlsx',
  'team-offsite.jpg',
  'rental agreement signed.pdf',
  'inventory-count.xlsx',
  'meeting-minutes.docx',
];

const clutter = [
  (n) => `document (${n % 40}).pdf`,
  (n) => `IMG_${2000 + n}.jpg`,
  (n) => `scan${String(n).padStart(4, '0')}.pdf`,
  (n) => `Screenshot ${100 + n}.png`,
  (n) => `New folder (${n % 12})`,
  (n) => `setup (${n % 9}).exe`,
  (n) => `final_FINAL_v${n % 7}.docx`,
  (n) => `untitled-${n}.png`,
  (n) => `download (${n % 30}).zip`,
  (n) => `Copy of Book${n % 20}.xlsx`,
  (n) => `VID_${5000 + n}.mp4`,
  (n) => `notes_old_${n % 25}.txt`,
];

let straws = [];
let pick = null;
let busy = false;
let timers = [];

const wait = (ms, run) => timers.push(setTimeout(run, ms));

/** Same wall on every visit, so a small seeded generator instead of Math.random. */
function randomFrom(seed) {
  return () => {
    seed = (seed * 48271) % 2147483647;
    return seed / 2147483647;
  };
}

function build() {
  const random = randomFrom(7);
  wall.replaceChildren();
  straws = [];
  for (let i = 0; i < 900; i++) {
    const straw = document.createElement('span');
    straw.className = 'straw';
    straw.textContent = clutter[Math.floor(random() * clutter.length)](Math.floor(random() * 900) + 1);
    wall.append(straw, ' ');
    straws.push(straw);
  }

  // Keep what can be seen, then hide the wanted files among it.
  const limit = wall.getBoundingClientRect().bottom - 40;
  const visible = straws.filter((straw) => straw.getBoundingClientRect().bottom < limit);
  for (const extra of straws.slice(visible.length)) extra.remove();
  straws = visible;
  wanted.forEach((name, i) => {
    const straw = straws[Math.floor(((i + 0.5) / wanted.length) * straws.length)];
    straw.textContent = name;
    straw.dataset.wanted = i;
  });
}

function search() {
  const tokens = seek.value.toLowerCase().split(/\s+/).filter(Boolean);
  wall.classList.toggle('searching', tokens.length > 0);
  const hits = [];
  for (const straw of straws) {
    const name = straw.textContent.toLowerCase();
    const hit = tokens.length > 0 && tokens.every((token) => name.includes(token));
    straw.classList.toggle('hit', hit);
    straw.classList.remove('pick');
    if (hit) hits.push(straw);
  }
  // A wanted file beats clutter, and earlier ones beat later ones.
  const rank = (straw) => Number(straw.dataset.wanted ?? wanted.length);
  pick = hits.sort((a, b) => rank(a) - rank(b))[0] ?? null;
  pick?.classList.add('pick');

  if (tokens.length === 0) tally.textContent = `${straws.length} files. Try inv.`;
  else if (!pick) tally.textContent = 'Nothing by that name here.';
  else tally.textContent = `${hits.length} of ${straws.length}. Enter plucks it.`;
}

function pluck(straw) {
  if (!straw) return;
  putBack();
  busy = true;
  const origin = hero.getBoundingClientRect();
  const from = straw.getBoundingClientRect();
  const to = seek.getBoundingClientRect();
  plucked.textContent = straw.textContent;
  plucked.style.visibility = 'visible';
  straw.classList.add('gone');
  restore.hidden = false;
  tally.textContent = 'Plucked.';

  const at = (x, y, scale) => `translate(${x - origin.left}px, ${y - origin.top}px) scale(${scale})`;
  const rest = at(to.left, to.top + (to.height - plucked.offsetHeight) / 2, 1);
  plucked.style.transform = rest;
  if (!reducedMotion) {
    plucked.animate(
      [
        { transform: at(from.left, from.top - 8, 0.45) },
        { transform: at(from.left + 28, from.top - 8, 0.5), offset: 0.28 },
        { transform: rest },
      ],
      { duration: 750, easing: 'cubic-bezier(0.6, 0, 0.2, 1)' },
    );
  }
}

function putBack() {
  busy = false;
  plucked.style.visibility = 'hidden';
  restore.hidden = true;
  wall.querySelector('.gone')?.classList.remove('gone');
}

function reset() {
  putBack();
  seek.value = '';
  search();
}

seek.addEventListener('input', () => {
  putBack();
  search();
});
seek.addEventListener('keydown', (event) => {
  if (event.key === 'Enter') {
    event.preventDefault();
    pluck(pick);
  } else if (event.key === 'Escape') {
    reset();
  }
});
wall.addEventListener('click', (event) => {
  const straw = event.target.closest('.straw');
  if (straw) pluck(straw);
});
restore.addEventListener('click', () => {
  reset();
  seek.focus({ preventScroll: true });
});

await document.fonts.ready;
build();
search();

let width = innerWidth;
let resizing;
addEventListener('resize', () => {
  // Phones resize the height as the address bar moves, which should not reshuffle anything.
  if (innerWidth === width) return;
  width = innerWidth;
  clearTimeout(resizing);
  resizing = setTimeout(() => {
    build();
    reset();
  }, 200);
});

// Shows the trick once, and stops as soon as someone joins in.
if (!reducedMotion && scrollY < 100) {
  let playing = true;
  const takeOver = () => {
    if (!playing) return;
    playing = false;
    timers.forEach(clearTimeout);
    reset();
  };
  for (const type of ['pointerdown', 'keydown', 'focusin']) hero.addEventListener(type, takeOver, { capture: true });
  [...'inv'].forEach((_, i) => wait(900 + i * 300, () => {
    seek.value = 'inv'.slice(0, i + 1);
    search();
  }));
  wait(2600, () => pluck(pick));
  wait(6500, () => {
    playing = false;
    if (busy) reset();
  });
}
