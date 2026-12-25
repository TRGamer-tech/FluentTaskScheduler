const $ = (id) => document.getElementById(id);
const root = document.documentElement;
const store = (key, value) => {
  try {
    localStorage.setItem(key, value);
  } catch {
    // Storage is blocked: the choice lasts until the page is closed.
  }
};

// Runs by hour of day
const data = JSON.parse($('day-data').textContent);
const cells = [...document.querySelectorAll('button.cell')];
const time = (date) => date.toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' });

function showHour(hour) {
  for (const cell of cells) cell.setAttribute('aria-pressed', String(Number(cell.dataset.hour) === hour));
  for (const row of $('hour-tasks').children) row.hidden = Number(row.dataset.hour) !== hour;
}

function nextRun(task, now) {
  const next = new Date(now);
  next.setHours(task.hour, task.minute, 0, 0);
  if (task.day !== null) next.setDate(next.getDate() + ((task.day - next.getDay() + 7) % 7));
  if (next <= now) next.setDate(next.getDate() + (task.day === null ? 1 : 7));
  return next;
}

function next() {
  const now = new Date();
  const [first] = data.map((task) => ({ ...task, at: nextRun(task, now) })).sort((a, b) => a.at - b.at);
  const minutes = Math.ceil((first.at - now) / 60000);
  const wait = [Math.floor(minutes / 60) && `${Math.floor(minutes / 60)} h`, minutes % 60 && `${minutes % 60} min`].filter(Boolean).join(' ');
  const name = document.createElement('strong');
  name.textContent = first.name;
  $('next').replaceChildren(`It is ${time(now)}. With every template saved, `, name, ` would run next, in ${wait}.`);
  $('hours').style.setProperty('--now', (now.getHours() + now.getMinutes() / 60) / 24);
  $('hours').dataset.now = '';
  return first.hour;
}

for (const cell of cells) cell.addEventListener('click', () => showHour(Number(cell.dataset.hour)));
showHour(next());
setInterval(next, 30000);

// Navigation pane
const menu = document.querySelector('.menu');
const setMenu = (open) => {
  $('pane').toggleAttribute('data-open', open);
  menu.setAttribute('aria-expanded', String(open));
};
menu.addEventListener('click', () => setMenu(!$('pane').hasAttribute('data-open')));
$('pane').addEventListener('click', (event) => event.target.closest('a') && setMenu(false));
document.addEventListener('click', (event) => $('pane').contains(event.target) || setMenu(false));
document.addEventListener('keydown', (event) => {
  if (event.key !== 'Escape' || !$('pane').hasAttribute('data-open')) return;
  setMenu(false);
  menu.focus();
});

const links = new Map([...document.querySelectorAll('.sections a')].map((link) => [link.hash.slice(1), link]));
const sections = [...document.querySelectorAll('main > section')];
function mark() {
  const atEnd = innerHeight + scrollY >= root.scrollHeight - 4;
  const current = atEnd ? sections.at(-1) : sections.findLast((section) => section.getBoundingClientRect().top < innerHeight * 0.4);
  for (const [id, link] of links) {
    if (id === current?.id) link.setAttribute('aria-current', 'true');
    else link.removeAttribute('aria-current');
  }
}
addEventListener('scroll', mark, { passive: true });
addEventListener('resize', mark);
mark();

// A link to a release opens it.
function openRelease() {
  const target = location.hash.length > 1 && $(location.hash.slice(1));
  if (target?.tagName !== 'DETAILS') return;
  target.open = true;
  target.scrollIntoView();
}
addEventListener('hashchange', openRelease);
openRelease();

// Copy buttons
for (const button of document.querySelectorAll('.copy')) {
  if (!navigator.clipboard) break;
  button.hidden = false;
  button.addEventListener('click', async () => {
    try {
      await navigator.clipboard.writeText(button.previousElementSibling.textContent);
      button.textContent = 'Copied';
    } catch {
      button.textContent = 'Copy failed';
    }
    setTimeout(() => (button.textContent = 'Copy'), 2000);
  });
}

// Settings
const dark = matchMedia('(prefers-color-scheme: dark)');
const theme = $('theme');
const oled = $('oled');
function showSettings() {
  theme.value = root.dataset.theme ?? 'system';
  oled.setAttribute('aria-checked', String('oled' in root.dataset));
  oled.disabled = theme.value === 'light' || (theme.value === 'system' && !dark.matches);
}
theme.addEventListener('change', () => {
  if (theme.value === 'system') delete root.dataset.theme;
  else root.dataset.theme = theme.value;
  store('theme', theme.value);
  showSettings();
});
oled.addEventListener('click', () => {
  root.toggleAttribute('data-oled');
  store('oled', 'oled' in root.dataset ? 'on' : 'off');
  showSettings();
});
dark.addEventListener('change', showSettings);
showSettings();
$('appearance').hidden = false;

// Windows on ARM gets its own installer. Only Chromium browsers can tell.
navigator.userAgentData?.getHighEntropyValues?.(['architecture', 'platform']).then(({ architecture, platform }) => {
  if (platform !== 'Windows' || architecture !== 'arm') return;
  $('get').href = $('get').href.replace('Setup-x64', 'Setup-arm64');
  $('arch').firstChild.data = 'ARM64 installer, ';
}, () => {});

// A release that came out after the page was built
async function checkForUpdates() {
  const answer = await fetch('/api/latest');
  if (!answer.ok) return;
  const release = await answer.json();
  const version = release.tag.replace(/^v/i, '');
  const date = release.date && new Date(release.date).toLocaleDateString('en-GB', { day: 'numeric', month: 'long', year: 'numeric', timeZone: 'UTC' });
  const order = version.localeCompare(document.body.dataset.version, 'en', { numeric: true });
  if (order < 0) return;

  for (const size of document.querySelectorAll('[data-size]')) {
    const bytes = release.sizes[size.dataset.size];
    if (bytes) size.textContent = `${Math.round(bytes / 1e6)} MB`;
    else if (order > 0) size.textContent = '';
  }
  if (order > 0 || date) $('date').textContent = date ? `, ${date}` : '';
  if (order === 0) return;

  $('version').textContent = `Version ${version}`;
  $('version').href = release.url;
  const link = document.createElement('a');
  link.href = release.url;
  link.textContent = `${version}${date ? `, ${date}` : ''}: read the notes on GitHub`;
  const entry = document.createElement('p');
  entry.className = 'card';
  entry.append(link);
  $('release-list').prepend(entry);
  const item = document.createElement('li');
  const short = link.cloneNode();
  short.textContent = version;
  item.append(short);
  $('tree').prepend(item);
}
checkForUpdates().catch(() => {});
