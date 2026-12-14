# Vendored markdown renderer (no CDN: assets ship in the app)

Copied byte for byte from upstream agterm at `c63e5158`, `agterm/Resources/markdown/` (#866):

| Library | Version | File | License |
|---|---|---|---|
| markdown-it | 14.1.0 | markdown-it-14.1.0.min.js | markdown-it-14.1.0.LICENSE (MIT) |
| highlight.js | 11.11.1 | highlight-11.11.1.min.js | highlight-11.11.1.LICENSE (BSD-3-Clause) |
| upstream | c63e5158 | render.js, page.css | the agterm license |

`MarkdownAssets` embeds the `.js` and `.css` files. The script runs markdown-it, highlight.js and render.js in that order.

The picture check in render.js and its comment differ from upstream: upstream embeds pictures as `data:image/` URIs, and this port serves them from the page's own host, so the check takes a `/image/` path.

To bump: `git show <rev>:agterm/Resources/markdown/<file> > <file>` from the upstream clone, then update this table.
