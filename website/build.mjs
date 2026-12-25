// Writes the page to dist/. Run it with "node build.mjs"; there is nothing to install.
import { access, cp, mkdir, rm, writeFile } from 'node:fs/promises';
import { page } from './page.mjs';
import { readQuickActions, readReadme, readReleases, readStrings, readTemplates } from './sources.mjs';

const here = (path) => new URL(path, import.meta.url);

const strings = await readStrings();
const [templates, readme, releases] = await Promise.all([readTemplates(strings), readReadme(), readReleases()]);
const domain = process.env.VERCEL_PROJECT_PRODUCTION_URL;

await rm(here('dist/'), { recursive: true, force: true });
await mkdir(here('dist/'), { recursive: true });
await cp(here('src/'), here('dist/'), { recursive: true });
await cp(here('../Assets/'), here('dist/shots/'), {
  recursive: true,
  filter: (path) => /(Assets|shots)[\\/]?$|[\\/]\d-[\w-]+\.png$/.test(path),
});
await cp(here('../src/FluentTaskScheduler/Assets/Navigation/'), here('dist/icons/'), { recursive: true });
await cp(here('../Assets/Source/AppIcon.svg'), here('dist/icon.svg'));
const html = page({ templates, quickActions: readQuickActions(strings), readme, releases, site: domain ? `https://${domain}` : '' });
for (const [, path] of html.matchAll(/(?:src|href)="\/([^"]+\.\w+)"/g))
  await access(here(`dist/${path}`)).catch(() => {
    throw new Error(`The page needs ${path}, which is not there. Was its source renamed?`);
  });
await writeFile(here('dist/index.html'), html);

console.log(`Built for ${releases[0].tag}: ${templates.length} templates, ${releases.length} releases.`);
