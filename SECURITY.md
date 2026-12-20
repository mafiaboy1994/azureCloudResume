# Security policy

This repository runs my live resume site: a Cloudflare Worker in front of an Azure Function and
Azure Cosmos DB. I take reports about it seriously, even though it is a personal project.

## Supported versions

Only the current `main` branch, which is what is deployed, is supported. Older commits and forks
are not.

## Reporting a vulnerability

**Please do not open a public issue, discussion or pull request for a security problem.**

Report it privately through GitHub:

1. Go to the [Security tab](https://github.com/mafiaboy1994/azureCloudResume/security) of this
   repository.
2. Choose **Report a vulnerability**.
3. Describe the issue, how to reproduce it, and what an attacker could do with it.

Helpful details include the affected component (`cloudflare/`, `frontend/`, `backend/` or a
workflow), the request or steps that show the problem, and any logs or screenshots.

## What to expect

This is maintained by one person in their spare time, so these are aims rather than guarantees:

- I will acknowledge your report within **7 days**.
- I will let you know whether I can reproduce it and what I plan to do within **14 days**.
- Once a fix is deployed, I am happy to credit you in the advisory if you would like.

Please give me a reasonable chance to fix the issue before you disclose it publicly.

## Scope

In scope:

- The Cloudflare Worker (`cloudflare/worker.mjs`) and the counter API it exposes.
- The Azure Function (`backend/api/api/`), including the origin secret check and visitor throttle.
- The static site in `frontend/`.
- The GitHub Actions workflows in `.github/workflows/`.
- Secrets or credentials accidentally committed to this repository.

Out of scope:

- Inflating the visitor count within the documented throttle limits. The counter is public by
  design (see *Security notes* in the [README](README.md)).
- Denial of service or volumetric attacks, and automated scanner output with no demonstrated impact.
- Vulnerabilities in Cloudflare, Microsoft Azure or GitHub themselves. Please report those to the
  vendor.
- Third-party fonts and CSS bundled under `frontend/css/`, unless they lead to a real issue on the site.

## Testing safely

Please only test against your own deployment where you can. If you need to test the live site, keep
it light, do not try to access data that is not yours, and do not degrade the service for others.
