// The newest release, for the page to compare with the one it was built with. Vercel's cache answers
// nearly every request, so GitHub is asked every ten minutes or so and never by the visitor's browser.
const repo = 'TRGamer-tech/FluentTaskScheduler';
const options = () => ({ headers: { 'User-Agent': 'fluenttaskscheduler-website' }, signal: AbortSignal.timeout(4000) });

async function fromApi() {
  const answer = await fetch(`https://api.github.com/repos/${repo}/releases/latest`, options());
  if (!answer.ok) throw new Error(`GitHub's API answered ${answer.status}`);
  const release = await answer.json();
  return {
    tag: release.tag_name,
    date: release.published_at,
    url: release.html_url,
    sizes: Object.fromEntries(release.assets.map((asset) => [asset.name, asset.size])),
  };
}

// The API allows few requests per address, and Vercel's are shared. This link has no such limit, but
// all it gives away is the tag it leads to.
async function fromRedirect() {
  const answer = await fetch(`https://github.com/${repo}/releases/latest`, { ...options(), redirect: 'manual' });
  const url = answer.headers.get('location') ?? '';
  const tag = url.match(/\/releases\/tag\/([^/?#]+)$/)?.[1];
  if (!tag) throw new Error(`GitHub answered ${answer.status} without a release`);
  return { tag: decodeURIComponent(tag), date: null, url, sizes: {} };
}

export default async function handler(request, response) {
  try {
    const release = await fromApi().catch(fromRedirect);
    response.setHeader('Cache-Control', 'public, max-age=0, s-maxage=600, stale-while-revalidate=86400');
    response.status(200).json(release);
  } catch (error) {
    console.error(error);
    // The page keeps what it was built with.
    response.setHeader('Cache-Control', 'public, max-age=0, s-maxage=60');
    response.status(502).json({ error: 'The latest release could not be read.' });
  }
}
