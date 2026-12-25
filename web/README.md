# Noetrum web app

React + TypeScript (Vite), Tailwind with shadcn-style components, TanStack Query/Router/Table, and
`oidc-client-ts` (authorization code + PKCE, tokens kept in memory). It uses only the public API,
through a client generated from the committed contract `../api/openapi.v1.json`.

```bash
corepack enable          # once; pnpm's version is pinned in package.json
pnpm install
pnpm dev                 # http://localhost:5173, proxies /api and /app-config.json to http://localhost:5080
```

In production the API serves the built app from the same origin (see `../deploy/Dockerfile`). The
identity provider and client id aren't baked into the build: the app loads them from
`/app-config.json` at startup (`WebApp:*` settings on the API).

Start the API and Keycloak first (see `../deploy/README.md`) and sign in as one of the sample users.

| Command             | What it does |
|---------------------|--------------|
| `pnpm test`         | Vitest: app tests and `packages/expressions`, which runs the shared vectors in `../spec/expressions` |
| `pnpm typecheck`    | `tsc` for the app and the expressions package |
| `pnpm lint`         | ESLint, no warnings allowed |
| `pnpm build`        | Type-check and production build to `dist/` |
| `pnpm generate:api` | Regenerate `src/api/schema.d.ts` after the OpenAPI snapshot changes |

`packages/expressions` is the TypeScript twin of `src/Noetrum.Expressions`. Forms evaluate
required-when and validation rules with it as you type; the server enforces the same rules on save.
Any operator added on one side must be added on the other, with shared vectors.
