# Frontend

The static resume site. Everything in this folder except this README, `.env*` and `.dev.vars*`
(see `.assetsignore`) is published by the Cloudflare Worker as static assets.

- `index.html` holds the resume content.
- `main.js` calls `GET /api/getResumeCounter` on page load and writes the count into the
  `#counter` element.
- `css/`, `js/` and `images/` come from the original site template.

Preview locally with `npx --no-install wrangler dev` from the repository root.
