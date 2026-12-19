# CloudCertify web

Next.js 16 App Router, React, TypeScript and Tailwind, managed with Bun 1.5.
Run commands from `web/`.

```sh
bun install
bun run dev       # localhost:5173
bun run test      # Vitest; plain `bun test` runs Bun's own runner instead
bun run typecheck
bun run lint
bun run build
bun run start     # production, localhost:4173
```

Copy `.env.example` to `.env.local` to use a local API. `NEXT_PUBLIC_API_URL`
sets the browser API address at build time; `API_URL` optionally overrides it
for server requests. Both default to `https://api-cloudcertify.snowye.dev`.
Never put credentials in a `NEXT_PUBLIC_` variable.

Home, the catalog and quiz details render on the server from anonymous API
reads cached for five minutes per URL and language. Auth, progress and attempt
requests stay in the browser and never touch that cache. The language cookie
takes priority over `Accept-Language`.

Regenerate the API client with `bun run api:generate` when the API schema changes.
