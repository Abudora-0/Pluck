const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)').matches;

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
