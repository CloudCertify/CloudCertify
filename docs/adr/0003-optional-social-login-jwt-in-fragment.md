# 0003 — Optional social login: API-owned OAuth, JWT returned via redirect fragment

- Status: Accepted
- Date: 2026-07-03
- Amended: 2026-12-26 (an attempt that has a User answers only to that User; see
  Amendment below)

## Context

We want Google/GitHub login to build reliable cross-attempt identity and a
better experience, but quizzes must keep working anonymously (email-only).
The web app is a pure Vite SPA on Vercel; the API is a separate origin
(`api-cloudcertify.snowye.dev`). There is no server-rendered frontend, so the
API must own the OAuth flow (client secrets cannot live in the SPA).

The IETF "OAuth 2.0 for Browser-Based Apps" BCP recommends the BFF pattern:
server does the code exchange and the browser holds only an httpOnly cookie.
That would couple both apps to a shared parent cookie domain (`.snowye.dev`)
and require CORS-with-credentials plus CSRF handling.

## Decision

- The API implements the RFC 6749 authorization-code flow (with `state` and
  PKCE) for Google and GitHub.
- On callback the API upserts User + Provider, runs Claiming, signs its own
  self-contained JWT (UserId claim, 30-day expiry, no refresh tokens), and
  redirects to the SPA with the JWT in the **URL fragment**
  (`/auth/callback#token=...`). Fragments never reach server logs or Referer
  headers. The SPA stores it in localStorage and sends `Authorization: Bearer`.
- Auth is optional everywhere except `/me/*`: a bearer token overrides any
  body-supplied email; without a token, the email-only flow is unchanged.

## Consequences

- Deliberate deviation from the BCP's cookie recommendation: a JS-readable
  token is exposed to XSS. Accepted because the account protects only quiz
  history (no payments, no PII beyond provider profile), and it removes the
  cookie-domain coupling and CSRF surface.
- No revocation: logout is client-side (drop localStorage); a stolen token is
  valid until expiry. Revisit (shorter TTL + refresh, or cookie/BFF) if the
  account ever guards anything sensitive.

## Related domain rules (see CONTEXT.md)

- A User has 1..n Providers; auto-link only on provider-verified email.
- Claiming matches any of the User's provider-verified emails, runs on every
  login, is idempotent, and keeps the Submission's original email for
  provenance.

## Amendment (2026-12-26): an attempt that has a User needs that User's token

Auth stays optional for starting an attempt. Continuing one now depends on how
it was started:

- Started logged in: Answer, Check, Submit and Finish require the token of the
  Submission's User. Anyone else, no token included, gets 403.
- Started anonymously: addressed by Submission id, no token needed. Repeating
  Submit or Finish on a finished one returns its result.
- Claimed: addressed by id until it is finished, because Claiming also reaches
  attempts still running in a tab that has no token. The kept email is what
  identifies these. Once finished it is the User's history and needs their
  token. Accepted cost: a visitor with no token, whose attempt was Claimed
  elsewhere and whose final response was lost, gets 403 on the retry.

The refusal is 403 and never 401, because the web app drops its session on a
401. A token that expires mid-attempt is no longer sent, so the attempt answers
403 until the User logs in again. Nothing recorded is lost, and the attempt
continues from where it was in the same tab.
