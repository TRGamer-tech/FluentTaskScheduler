// Reads what the page says about the app from the repository and from GitHub, so that nobody has to
// keep a second copy of it. Whatever cannot be found stops the build: Vercel then keeps the last
// good page online, which beats one with holes in it.
import { readFile } from 'node:fs/promises';

const root = new URL('../', import.meta.url);
export const repo = 'TRGamer-tech/FluentTaskScheduler';
export const repoUrl = `https://github.com/${repo}`;

const read = async (path) => (await readFile(new URL(path, root), 'utf8')).replace(/^\uFEFF/, '').replace(/\r\n/g, '\n');

function need(value, what) {
  if (!value || value.length === 0) throw new Error(`Not found: ${what}. Did its source change? See website/sources.mjs.`);
  return value;
}

const unescapeXml = (text) =>
  text.replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&quot;/g, '"').replace(/&apos;/g, "'").replace(/&amp;/g, '&');

/** The English texts of the app. */
export async function readStrings() {
  const xml = await read('src/FluentTaskScheduler/Strings/en-US/Resources.resw');
  const strings = new Map();
  for (const [, name, value] of xml.matchAll(/<data name="([^"]+)"[^>]*>\s*<value>([\s\S]*?)<\/value>/g))
    strings.set(name, unescapeXml(value));
  return strings;
}

const days = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];

export const clock = (hour, minute = 0) =>
  `${hour % 12 || 12}:${String(minute).padStart(2, '0')} ${hour < 12 ? 'AM' : 'PM'}`;

/** The task templates that come with the app, with the time each one runs. */
export async function readTemplates(strings) {
  const code = await read('src/FluentTaskScheduler.Core/Library/BuiltInTemplates.cs');
  const blocks = need(code.split(/^\s*Define\("/m).slice(1), 'the templates in BuiltInTemplates.cs');
  return blocks.map((block) => {
    const [, id, group] = need(block.match(/^(\w+)", TemplateGroup\.(\w+)/), 'the name and group of a template');
    const trigger = need(block.match(/^\s*Trigger = (.+?),?$/m), `the trigger of ${id}`)[1];
    const at = block.match(/^\s*At = new\((\d+), (\d+)\)/m);
    const weekday = trigger.match(/^Weekly\(DaysOfTheWeek\.(\w+)\)/)?.[1];
    const template = {
      id,
      group: need(strings.get(`Templates.Group.${group}`), `the heading of ${group}`),
      name: need(strings.get(`Templates.${id}.Name`), `the name of ${id}`),
      description: need(strings.get(`Templates.${id}.Desc`), `the description of ${id}`),
      elevated: /^\s*RunElevated = true/m.test(block),
    };
    if (at && (weekday || trigger === 'Daily')) {
      template.hour = Number(at[1]);
      template.minute = Number(at[2]);
      template.day = weekday ? days.indexOf(weekday) : null;
      template.when = `${weekday ? `${weekday}s` : 'Daily'} at ${clock(template.hour, template.minute)}`;
    } else if (trigger.includes('AtLogon')) template.when = 'When you sign in';
    else if (trigger.includes('SessionLock')) template.when = 'When you lock the PC';
    else throw new Error(`The page cannot put the trigger of ${id} into words: ${trigger}`);
    return template;
  });
}

export function readQuickActions(strings) {
  const actions = [...strings.keys()]
    .map((key) => key.match(/^QuickActions\.(\w+)\.Title$/)?.[1])
    .filter(Boolean)
    .map((id) => ({
      name: need(strings.get(`QuickActions.${id}.Title`), `the name of ${id}`),
      description: need(strings.get(`QuickActions.${id}.Desc`), `the description of ${id}`),
    }));
  return need(actions, 'the quick actions');
}

/** Commands and shortcuts, from the README. */
export async function readReadme() {
  const text = await read('README.md');
  const section = (heading) => {
    const start = text.indexOf(`\n${heading}\n`);
    if (start < 0) throw new Error(`The README has no heading "${heading}" any more. See website/sources.mjs.`);
    const level = heading.match(/^#+/)[0].length;
    const rest = text.slice(start + heading.length + 2);
    // Comments in the code blocks start with # as well, so those are blanked out for the search.
    const prose = rest.replace(/^```[\s\S]*?^```/gm, (code) => ' '.repeat(code.length));
    const end = prose.search(new RegExp(`^#{1,${level}} `, 'm'));
    return end < 0 ? rest : rest.slice(0, end);
  };
  const code = (heading) => need(section(heading).match(/```\w*\n([\s\S]*?)```/), `the command under "${heading}"`)[1].trim();
  const shortcuts = [...section('### Keyboard shortcuts').matchAll(/^\| `([^`]+)`\s*\| (.+?)\s*\|$/gm)].map(([, keys, action]) => ({
    keys: keys.split(' + '),
    action,
  }));
  return {
    winget: code('### winget'),
    scoop: code('### Scoop'),
    chocolatey: code('### Chocolatey'),
    commandLine: code('## Command line'),
    shortcuts: need(shortcuts, 'the keyboard shortcuts'),
  };
}

const plain = (text) =>
  text
    .replace(/[\p{Extended_Pictographic}\u{FE0F}\u{200D}]/gu, '')
    .replace(/\s*\u2014\s*/g, ', ')
    .replace(/ {2,}/g, ' ')
    .trim();

function tidyNotes(html) {
  return html
    .split(/(<[^>]+>)/)
    .map((part) => {
      if (!part.startsWith('<')) return part.replace(/[\p{Extended_Pictographic}\u{FE0F}\u{200D}]/gu, '').replace(/\s*\u2014\s*/g, ', ');
      const [, close, name] = part.match(/^<(\/?)([\w-]+)/) ?? [];
      if (!name) return '';
      const tag = { h1: 'h4', h2: 'h4', h3: 'h5', h4: 'h6' }[name] ?? name;
      if (!/^(h[4-6]|p|ul|ol|li|strong|em|b|i|code|pre|br|hr|a|table|thead|tbody|tr|th|td|blockquote|del)$/.test(tag)) return '';
      if (close) return `</${tag}>`;
      const href = tag === 'a' && part.match(/\shref="(https:\/\/[^"]+)"/)?.[1];
      return href ? `<a href="${href}">` : `<${tag}>`;
    })
    .join('')
    .replace(/<(h[4-6]|li|p)>\s+/g, '<$1>');
}

function toRelease({ tag, name, date, html, sizes }) {
  const version = tag.replace(/^v/i, '');
  const title = plain(name).replace(/^v?[\d.]+\s*[-:]?\s*/i, '');
  return { tag, version, title, date, notes: tidyNotes(html), sizes, url: `${repoUrl}/releases/tag/${tag}` };
}

async function get(url, accept) {
  const answer = await fetch(url, {
    headers: { Accept: accept, 'User-Agent': 'fluenttaskscheduler-website' },
    signal: AbortSignal.timeout(20000),
  });
  if (!answer.ok) throw new Error(`${url} answered ${answer.status}`);
  return answer;
}

/** The published releases, newest first. */
export async function readReleases() {
  try {
    const answer = await get(`https://api.github.com/repos/${repo}/releases?per_page=100`, 'application/vnd.github.html+json');
    const releases = (await answer.json()).filter((release) => !release.draft && !release.prerelease);
    return need(releases, 'published releases').map((release) =>
      toRelease({
        tag: release.tag_name,
        name: release.name,
        date: release.published_at,
        html: release.body_html ?? '',
        sizes: Object.fromEntries(release.assets.map((asset) => [asset.name, asset.size])),
      }),
    );
  } catch (error) {
    // The API allows few requests per address, and build machines share theirs. The feed has no such
    // limit. It lacks the sizes of the files and the dates (it only says when a release was last edited) and ends after ten releases.
    console.warn(`${error.message}. Reading the release feed instead.`);
    const feed = await (await get(`${repoUrl}/releases.atom`, 'application/atom+xml')).text();
    const entries = [...feed.matchAll(/<entry>([\s\S]*?)<\/entry>/g)].map(([, entry]) => ({
      tag: decodeURIComponent(entry.match(/\/releases\/tag\/([^"]+)"/)[1]),
      name: unescapeXml(entry.match(/<title>([\s\S]*?)<\/title>/)[1]),
      date: null,
      html: unescapeXml(entry.match(/<content[^>]*>([\s\S]*?)<\/content>/)?.[1] ?? ''),
      sizes: {},
    }));
    // The feed does not mark prereleases. This link leads to the newest release that is none, so what
    // is listed before it is left out.
    const latest = await fetch(`${repoUrl}/releases/latest`, { redirect: 'manual', signal: AbortSignal.timeout(20000) });
    const tag = decodeURIComponent(latest.headers.get('location')?.match(/\/releases\/tag\/([^/?#]+)$/)?.[1] ?? '');
    const first = entries.findIndex((entry) => entry.tag === tag);
    if (first < 0) throw new Error(`The release feed does not list the latest release "${tag}".`);
    return entries.slice(first).map(toRelease);
  }
}
