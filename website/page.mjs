import { clock, repoUrl } from './sources.mjs';

const esc = (text) => String(text).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
const day = (date) => new Date(date).toLocaleDateString('en-GB', { day: 'numeric', month: 'long', year: 'numeric', timeZone: 'UTC' });
const megabytes = (size) => (size ? `${Math.round(size / 1e6)} MB` : '');
const anchor = (release) => `v${release.version.replace(/\W+/g, '-')}`;
const file = (name) => `${repoUrl}/releases/latest/download/${name}`;

const sections = [
  ['tasks', 'NavAllTasks', 'All tasks'],
  ['dashboard', 'NavDashboard', 'Dashboard'],
  ['quick-actions', 'NavQuickActions', 'Quick actions'],
  ['library', 'NavScriptLibrary', 'Library'],
  ['script-editor', 'NavScriptEditor', 'Script editor'],
  ['download', 'NavAdd', 'Download'],
  ['settings', 'NavSettings', 'Settings'],
];

const pane = (releases) => `
<header class="pane" id="pane">
  <button class="menu" type="button" aria-label="Menu" aria-expanded="false" aria-controls="pane-content"><span></span></button>
  <a class="brand" href="#top"><img src="/icon.svg" alt="" width="24" height="24"><span>FluentTaskScheduler</span></a>
  <div class="pane-content" id="pane-content">
    <nav class="tree" aria-label="Releases">
      <p>Releases</p>
      <ul id="tree">
        ${releases.slice(0, 4).map((release) => `<li><a href="#${anchor(release)}">${esc(release.version)}</a></li>`).join('\n        ')}
        <li><a href="#releases">All releases</a></li>
      </ul>
    </nav>
    <nav class="sections" aria-label="Sections">
      <ul>
        ${sections.map(([id, icon, label]) => `<li><a href="#${id}" title="${label}"><img src="/icons/${icon}.svg" alt="" width="20" height="20"><span>${label}</span></a></li>`).join('\n        ')}
      </ul>
    </nav>
  </div>
</header>`;

const taskRow = (task) => `
      <li data-hour="${task.hour ?? ''}">
        <strong>${esc(task.name)}</strong>
        <span class="when">${esc(task.when)}</span>
        <p>${esc(task.description)}</p>
      </li>`;

function hours(templates) {
  const timed = templates.filter((task) => task.hour !== undefined).sort((a, b) => a.hour - b.hour || a.minute - b.minute);
  const chosen = timed[0].hour;
  const cells = Array.from({ length: 24 }, (_, hour) => {
    const count = timed.filter((task) => task.hour === hour).length;
    const label = `<span class="hour${hour % 6 ? '' : ' major'}">${clock(hour).replace(':00', '')}</span>`;
    return count
      ? `<li><button type="button" class="cell" data-hour="${hour}" data-count="${Math.min(count, 3)}" aria-pressed="${hour === chosen}" aria-label="${clock(hour)}, ${count} ${count === 1 ? 'task' : 'tasks'}"></button>${label}</li>`
      : `<li><span class="cell"></span>${label}</li>`;
  });
  const others = templates.length - timed.length;
  return `
  <section class="day" aria-labelledby="day-title">
    <div class="day-head">
      <h2 id="day-title">Runs by hour of day</h2>
      <p id="next">The app comes with ${templates.length} templates. This is when they would run.</p>
    </div>
    <ol class="hours" id="hours">
      ${cells.join('\n      ')}
    </ol>
    <p class="quiet">These are the templates from the app’s library at their default times.${others ? ` The other ${others} wait for you to sign in or lock the PC.` : ''} Nothing is scheduled until you save one.</p>
    <ul class="rows" id="hour-tasks" aria-live="polite">${timed.map(taskRow).join('')}
    </ul>
    <script type="application/json" id="day-data">${JSON.stringify(timed.map(({ name, hour, minute, day: weekday }) => ({ name, hour, minute, day: weekday }))).replace(/</g, '\\u003c')}</script>
  </section>`;
}

function library(templates) {
  const groups = [...new Set(templates.map((task) => task.group))];
  return groups
    .map(
      (group) => `
    <h3>${esc(group)}</h3>
    <ul class="rows">${templates.filter((task) => task.group === group).map(taskRow).join('')}
    </ul>`,
    )
    .join('');
}

const command = (title, text, note) => `
      <li class="card">
        <div><strong>${title}</strong><p>${note}</p></div>
        <div class="command"><pre><code>${esc(text)}</code></pre><button type="button" class="button copy" hidden>Copy</button></div>
      </li>`;

const download = (title, note, name, sizes) => `
      <li class="card">
        <div><strong>${title}</strong><p>${note}</p></div>
        <div class="buttons">
          ${['x64', 'arm64'].map((arch) => `<a class="button" href="${file(name(arch))}">${arch === 'x64' ? 'x64' : 'ARM64'} <small data-size="${name(arch)}">${megabytes(sizes[name(arch)])}</small></a>`).join('\n          ')}
        </div>
      </li>`;

const shot = (name, alt, extra = '') => `<img class="shot" src="/shots/${name}.png" width="1280" height="800" loading="lazy" alt="${alt}"${extra}>`;

export function page({ templates, quickActions, readme, releases, site }) {
  const [latest] = releases;
  const description = 'A free, open-source Windows app for the tasks in the Windows Task Scheduler. See what is scheduled, what ran and what failed.';
  return `<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>FluentTaskScheduler: a readable Task Scheduler for Windows</title>
<meta name="description" content="${description}">
<meta name="color-scheme" content="light dark">
<meta property="og:title" content="FluentTaskScheduler">
<meta property="og:description" content="${description}">
<meta property="og:type" content="website">${site ? `
<meta property="og:url" content="${site}/">
<meta property="og:image" content="${site}/shots/1-Overview.png">
<meta name="twitter:card" content="summary_large_image">
<link rel="canonical" href="${site}/">` : ''}
<link rel="icon" href="/icon.svg" type="image/svg+xml">
<link rel="stylesheet" href="/style.css">
<script src="/theme.js"></script>
<script src="/app.js" defer></script>
</head>
<body data-version="${esc(latest.version)}">
<a class="skip" href="#content">Skip to content</a>
${pane(releases)}
<main id="content" tabindex="-1">
  <section class="hero" id="top">
    <h1>See what Windows runs while you’re not looking</h1>
    <div class="hero-text">
      <p class="lead">FluentTaskScheduler is a free, open-source app for the tasks in the Windows Task Scheduler. It shows what is scheduled, what ran and what failed, and you can change all of it without opening the old console.</p>
      <div>
        <a class="button accent" id="get" href="${file('Setup-x64.msi')}">Download for Windows</a>
        <p class="quiet"><a href="#${anchor(latest)}" id="version">Version ${esc(latest.version)}</a><span id="date">${latest.date ? `, ${day(latest.date)}` : ''}</span>. Windows 10 (1809) or later. <span id="arch">x64 installer, <a href="#download">other downloads</a>.</span></p>
      </div>
    </div>
  </section>
${hours(templates)}

  <section id="tasks">
    <h2>Your scheduled tasks in one list</h2>
    <div class="prose">
      <p>Each row shows when a task runs next and has a switch that turns it off. Search by name, path, category or tag, or show only what is running right now. Select a few and run, move or delete them together.</p>
      <p>They stay ordinary Windows tasks. Close the app or uninstall it, and they keep running on schedule.</p>
    </div>
    ${shot('1-Overview', 'The task list with seven tasks of a Housekeeping folder, each with its next run, category, tags and a switch', ' data-wide')}

    <div class="pair">
      <div class="crop editor">${shot('7-Add-And-Edit', 'The task editor, open on a task called Sync photos to NAS that runs on Saturdays and Sundays at 4:00 AM')}</div>
      <div class="prose">
        <h3>An editor that leaves the rest alone</h3>
        <p>Give a task as many triggers and actions as you like: the first Monday of the month, every time you unlock the PC, or when a certain event shows up in the log. Saving writes only what you changed, so settings the editor doesn’t show stay as they were.</p>
        <p>Completion actions start another task when this one succeeds or fails. The app has to be running for those; by default it stays in the notification area when you close the window.</p>
      </div>
    </div>

    <div class="pair flip">
      <div class="crop snooze">${shot('8-Snooze-All', 'The Snooze All Tasks dialog with a date, a time and a checkbox to also suspend scheduled triggers')}</div>
      <div class="prose">
        <h3>Snooze it all before a presentation</h3>
        <p>For half an hour, until you restart, or until a time you pick. Tick “Also suspend scheduled triggers” and the app disables your tasks (Windows’ own only if you ask for that), then turns exactly those back on afterwards. Without the tick, Windows still starts tasks on schedule.</p>
        <p>You can also snooze one task from its details.</p>
      </div>
    </div>
  </section>

  <section id="dashboard">
    <div class="split">
      <div class="prose">
        <h2>Find out the backup failed before you need it</h2>
        <p>The dashboard covers the last seven days: how many runs succeeded, which took longest, what is running now and what comes next. Narrow it to one category and you’re looking at just your backups.</p>
        <p>Click a failed run to get to its task, where the event log says what happened.</p>
        <p class="infobar">Windows ships with task history switched off, and without it there is nothing to show. The app offers to switch it on, which needs administrator rights once.</p>
      </div>
      ${shot('2-Dashboard', 'The dashboard, narrowed to the Backup category: three tasks, a health score of 75 percent, runs by hour of day and a list of recent runs')}
    </div>
  </section>

  <section id="quick-actions">
    <h2>The commands you look up every time</h2>
    <div class="split narrow">
      <p class="prose">One click runs them and shows the output. Some need administrator rights, and the two that could annoy you, clearing the temp folder and restarting Explorer, ask first.</p>
      <ul class="cards">${quickActions.map((action) => `
        <li class="card"><div><strong>${esc(action.name)}</strong><p>${esc(action.description)}</p></div></li>`).join('')}
      </ul>
    </div>
  </section>

  <section id="library">
    <h2>${templates.length} tasks you don’t have to write yourself</h2>
    <p class="prose">A template opens the editor already filled in. Read it, change the paths, save. Several of these delete files or shut the PC down, and the app tells you so before you do.</p>
${library(templates)}
  </section>

  <section id="script-editor">
    <h2>Write a script, try it, put it on a schedule</h2>
    <p class="prose">The script editor runs PowerShell 5.1 and prints output and errors as they arrive. Save the script to the library and make a task from it. Edit it later and the task runs the new version.</p>
    ${shot('5-ScriptEditor', 'The script editor with a PowerShell script that lists free disk space, and its output below', ' data-bleed')}

    <div class="terminal">
      <div class="prose">
        <h3>From your own scripts</h3>
        <p>The app answers these commands without opening a window. The <a href="${repoUrl}#command-line">README</a> explains exit codes and why PowerShell needs a pipe to wait for the answer.</p>
      </div>
      <pre tabindex="0"><code>${esc(readme.commandLine).replace(/^(#.*)$/gm, '<i>$1</i>')}</code></pre>
    </div>

    <h3>Keyboard shortcuts in the task list</h3>
    <dl class="keys">${readme.shortcuts.map(({ keys, action }) => `
      <div><dt>${keys.map((key) => `<kbd>${esc(key)}</kbd>`).join(' ')}</dt><dd>${esc(action)}</dd></div>`).join('')}
    </dl>
  </section>

  <section id="download">
    <h2>Download</h2>
    <p class="prose">Everything the app needs is included, so there is no .NET runtime to install first. On Windows 10, install the current Windows updates before you start it.</p>
    <ul class="cards">${download('Setup', 'Installs for you or for all users.', (arch) => `Setup-${arch}.msi`, latest.sizes)}${download('Portable', 'Unpack the ZIP anywhere and keep the folder together.', (arch) => `Portable-${arch}.zip`, latest.sizes)}${command('winget', readme.winget, 'Uses the setup.')}${command('Scoop', readme.scoop, 'Uses the portable ZIP.')}${command('Chocolatey', readme.chocolatey, 'Uses the setup.')}
    </ul>
    <p class="quiet">Package managers can be a few days behind a new release. The app checks for updates when it starts and asks before it installs one.</p>
  </section>

  <section id="releases">
    <h2>Releases</h2>
    <div class="releases" id="release-list">${releases.map((release) => `
      <details id="${anchor(release)}">
        <summary><strong>${esc(release.version)}</strong> <span>${esc(release.title)}</span>${release.date ? ` <time datetime="${esc(release.date)}">${day(release.date)}</time>` : ''}</summary>
        <div class="notes">
          ${release.notes}
          <p><a href="${esc(release.url)}">${esc(release.tag)} on GitHub</a></p>
        </div>
      </details>`).join('')}
    </div>
  </section>

  <section id="settings">
    <h2>Settings</h2>
    <h3>Appearance</h3>
    <ul class="cards" id="appearance" hidden>
      <li class="card"><div><label for="theme"><strong>App Theme</strong></label><p>Works on this page too.</p></div>
        <select id="theme"><option value="system">Use Windows setting</option><option value="light">Light</option><option value="dark">Dark</option></select></li>
      <li class="card"><div><strong id="oled-label">OLED Mode</strong><p>Pure black background. Requires the dark theme.</p></div>
        <button type="button" class="switch" id="oled" role="switch" aria-checked="false" aria-labelledby="oled-label"><span></span></button></li>
    </ul>
    <p class="prose">The app has these two, and speaks English, German, Japanese and Simplified Chinese. Its settings can be exported to a file and imported on another PC.</p>

    <h3>About</h3>
    <div class="prose">
      <p>FluentTaskScheduler is built with WinUI 3 and .NET 10 and is under the <a href="${repoUrl}/blob/main/LICENSE">MIT License</a>. Take the <a href="${repoUrl}">source</a>, fork it, change what bugs you.</p>
      <p>Most of the code was written with the help of AI. Unit tests and UI tests that drive the real app run on every change, but bugs can still get through. Try a task somewhere harmless before you trust it with anything important.</p>
      <p>Something broken or missing? <a href="${repoUrl}/issues/new/choose">Open an issue</a>. If you’d like to pay for a coffee, <a href="https://buymeacoffee.com/t.r.g">you can do that too</a>.</p>
    </div>
  </section>

  <footer class="quiet">
    <p>Not affiliated with Microsoft. Icons: <a href="https://github.com/microsoft/fluentui-system-icons">Fluent UI System Icons</a>. Font where Segoe UI is missing: <a href="/fonts/LICENSE.txt">Selawik</a>.</p>
  </footer>
</main>
</body>
</html>
`;
}
