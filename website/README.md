# The website

One page without dependencies, hosted on Vercel at [fts.schmidtbit.ch](https://fts.schmidtbit.ch). `node build.mjs` (Node 22 or later) writes it to `dist/`.

## What keeps it up to date

Every push to `main` builds and publishes the site. Other branches do not. The build reads:

| On the page | Comes from |
|---|---|
| Templates and the hours they run at | `BuiltInTemplates.cs` and the English `Resources.resw` |
| Quick actions | the English `Resources.resw` |
| Shortcuts, command line, package manager commands | the `README.md` of the repository |
| Screenshots | `Assets/` |
| Icons | `src/FluentTaskScheduler/Assets/Navigation` and `Assets/Source/AppIcon.svg` |
| Releases and their notes | GitHub |

If something is no longer where the build looks for it, the build fails and Vercel keeps the last good page online. The places are in `sources.mjs`.

A release needs no push. The download buttons lead to GitHub's `releases/latest`, and the page asks `/api/latest` whether a version newer than its own is out. That answer is at most about ten minutes old, plus one visit. The full notes of the new release appear with the next push.

The sentences in `page.mjs` are written by hand. When a feature changes, change them too, and check `.crop` in `style.css` when the pictures of the editor or the snooze dialog are replaced: it cuts the dialog out of the picture by its position.
