# SiteRoof — Status

_Last updated: 2026-12-15. Phases 1–3, the visual redesign, the app polish pass and feedback pass 3 are complete. Published to GitHub (https://github.com/ved-cmpt/SiteRoof); CI green on `main`. **Deployed and VERIFIED on 2026-12-15: https://siteroof.onrender.com** (Render free, Frankfurt · Azure SQL free offer, Sweden Central)._

## Done

**Phase 1 — foundation and vertical slice**
- EF Core migrations for every entity (Tenant, User/Identity, Project, ProjectMembership, Milestone, WorkOrder
  with `rowversion`, comments, dependencies, ProgressLog, MaterialRequest, IntegrationOutbox, AuditEvent, mock ERP
  tables) with FKs, CHECK constraints (non-negative quantities, statuses, dates), unique keys and indexes.
- T-SQL views `vw_ProjectWorkOrderRollup` and `vw_WorkPackageCompletion`, used by the projects list,
  overview and project dashboard (documented in `docs/DATABASE.md`).
- Identity cookie auth, antiforgery on every unsafe `/api` call, roles (Admin, ProjectManager, SiteSupervisor,
  CrewMember), tenant query filters + project-membership checks on every read and write.
- "Try Demo": per-visitor tenant, password-less personas, persona switcher (manager/supervisor/crew of that
  tenant only), rate-limited provisioning, capacity cap.
- Idempotent seed: Riverbend Library Renovation (behind on drywall), Northgate Transit Shelter, Maplewood
  Community Centre (completed); 30 work orders, 11 milestones, overdue items, 5 pending + 1 rejected material
  requests, 1 ERP retry outbox event.
- REST API with OpenAPI (`/openapi/v1.json`), ProblemDetails with stable codes, validation, pagination, filters.
- Angular: landing page, case study, app shell, overview (KPIs, project switcher, status chart, attention queue),
  projects, project detail (board/list, dashboard, milestones & team, activity), work-order detail, 403/404.

**Phase 2 — domain workflows**
- Supervisor creates/assigns → crew reports progress and blockers → supervisor verifies/resolves → material request →
  manager approves/rejects once (audited) → transactional outbox → background worker → self-hosted mock ERP
  (503 on first attempt, bounded exponential backoff, idempotency key, external reference stored).
- `/app/approvals` with pending/approved/rejected, live ERP transmission status and integration health;
  `/api/integrations/health`; manual retry for failed transmissions.
- Comments, dependencies (cycle detection), closure rules, locked closed work, manager reopen with reason,
  optimistic concurrency with a visible 409 conflict banner.
- Activity feed + audit trail with before/after JSON at `/app/activity` and per project.
- Dashboards: overdue work, completion by work package, open blockers, approval backlog, recent activity.
- Accessibility and polish: skip links, labelled controls, visible focus, reduced motion, landmarks, responsive
  layouts (390 px to desktop), charts with legend + table view, validated chart palette.

**Phase 3 — hardening and presentation**
- Rules-based open-blocker summary with evidence links, labelled "Rules-based summary"; `IBlockerSummaryProvider`
  extension point for an optional AI provider (disabled, not implemented) with evidence filtering and fallback.
- Demo lifecycle: Reset My Demo (shell menu, banner and Admin page), 8-hour expiry, background cleanup,
  per-tenant quotas, rate limits.
- Security: rate limits (API, demo provisioning, sign-in), validation, CSP and security headers, HSTS in production,
  structured JSON logs, `/health` and `/health/ready`, secrets only from environment variables, `SECURITY.md`.
- Multi-stage `Dockerfile` (single container), `docker-compose.yml` (db + full profile), GitHub Actions CI
  (backend, frontend, Playwright, Docker build, required `ci-ok`, docs-only skip), Dependabot (monthly, grouped).
- Docs: README with real screenshots, `ARCHITECTURE.md`, `DATABASE.md`, `API.md`, `DEPLOYMENT.md`,
  final `/case-study` with SVG architecture, data model and deployment diagrams, MIT `LICENSE`.

**Visual redesign (2026-11-15)**
- One design system for the whole app ("a calm product UI printed on a construction drawing"): tokens in
  `web/src/styles/_tokens.scss`, Angular Material re-skinned in `_material.scss`, shared primitives in `_base.scss`.
  Warm drawing-paper background, hairlines, one construction-orange accent, Inter + JetBrains Mono (self-hosted),
  muted status pills with icons and labels, re-validated chart palette. Details in `docs/ARCHITECTURE.md`.
- Landing page rebuilt as a short drawing set: hero with a real screenshot, an annotated work-order screenshot with
  numbered callouts, a schedule-style capability table, an ERP split section, a verification strip with recorded
  numbers only, and a title-block footer. Case study, sign-in, demo start and 403/404 restyled to match.
- App shell: light sidebar with line icons and an accent marker, compact top bar with a new project switcher and
  the persona switcher, quieter demo strip. Overview, projects, board, dashboard, work order, approvals, activity
  and admin restyled (hairline KPI strips, mono ids/dates/quantities, hairline board cards).
- New browser test for the project switcher. A Playwright run exposed that the switcher's accessible name included
  option text; fixed with an explicit `aria-label` (no test assertion was relaxed).
- Screenshots in `docs/screenshots` and `web/public/screens` recaptured from the redesigned app.

**App polish pass (2026-11-15)**
- Audited every /app screen, dialog and state at 375, 768 and 1440 px (51 captures, untracked in `.local/audit/`),
  listed 34 issues and fixed each; resolutions are recorded next to the list.
- Type: IBM Plex Sans + IBM Plex Mono (self-hosted). App scale of three sizes (20/14/12 px), weights 400/500 with
  600 for page titles only; spacing scale 4–32 px; one 6px radius.
- Removed dashboard tells: greeting, six KPI tiles (now one 4-number strip), pills outside status columns, heading
  icons, card grids and filler sentences. Overview, projects, approvals, milestones, team and admin are tables.
- Phones and tablets: drawer navigation and one compact menu, tables stack into list rows, one board column at a
  time with a status picker, 44px touch targets, full-screen sheet dialogs, sticky submit for logging progress,
  crew sees "Assigned to me" first.
- Bugs found and fixed during the pass: the guided-demo panel opened over the content on phones; tab paging arrows
  overlapped tabs on phones; the tablet approvals table clipped its action column; desktop dialogs scrolled
  sideways; the compact menu header ran name and role together.
- New Playwright phone checks (375 px): no horizontal overflow on every /app route (plus milestones/team and list
  view), drawer and compact menu, one-column board, crew logs progress and a blocker, dialogs as full-screen sheets.

**Feedback pass 3 (2026-11-15)**
- Sidebar shell: logo and workspace name at the top; Home (renamed from Overview; `/app/overview` redirects to
  `/app/home`), Projects, Approvals, Activity, Admin; a plain-text project list with mono codes, neutral hover and
  active states, and a thin neutral `:focus-visible` ring. The top-bar project dropdown is gone.
- Guided demo entry and the profile menu (avatar, name, role, Act as, Reset my demo, Leave the demo) sit at the
  bottom-left of the sidebar; on phones the sidebar is a drawer with the same footer. The top bar is replaced by
  a one-line demo notice.
- Alignment: one left edge for page titles and content, equal table cell padding, numbers right-aligned in mono,
  duplicate workspace name above page titles removed; checked at 375, 768 and 1440 px. The app canvas uses the
  landing page's hairline grid; panels stay white. Text selection is a darker tint (ink on it is 11:1).
- New logo mark (plan view of a hip roof with one orange hip end), used in the app, landing, favicon and a new
  1200 × 630 social preview (`tests/e2e/scripts/social-preview.mjs`).
- Landing: split hero with a Home screenshot; the about section is replaced by "The problem" (coordination between
  office and site, and who it is for); minimal footer ("A personal project · all data is fictional", Try the demo,
  Case study, GitHub). No portfolio or job-application wording on the site; font and icon credits moved to
  `NOTICE.md`. Case study proofread and framed around the product problem.
- Copy: "(s)" placeholders replaced by proper singular/plural wording in the web app and API messages; guide
  buttons name the persona ("Switch to Marcus and go").
- Tests: new browser tests for the sidebar project list (only accessible projects, current one marked) and for the
  persona switcher living at the bottom of the sidebar and switching persona; phone drawer test updated for the
  sidebar footer. The scenario spec is now `demo-scenario.spec.ts`. No assertion was relaxed; the ERP text check
  now expects "after 2 attempts".
- Screenshots in `docs/screenshots` and `web/public/screens` recaptured from the new layout.

## Verification (run on 2026-11-15 after feedback pass 3, Windows 11, Docker Desktop)

| Command | Result |
| --- | --- |
| `cd web; npm run lint` | All files pass linting |
| `cd web; npm test` | **14 passed** (3 files, Vitest) |
| `cd web; npm run build` | Succeeded, no warnings; initial bundle 340.81 kB raw / 88.50 kB estimated transfer |
| `dotnet test SiteRoof.slnx` | **60 passed**, 0 failed (xUnit; SQL Server 2022 via Testcontainers) |
| `cd tests/e2e; npx playwright test --project=chromium` (API on :5080 serving the production build) | **16 passed** (11 desktop + 5 phone-viewport) |
| `cd tests/e2e; npx playwright test --project=screenshots` | 1 passed; screenshots recaptured |
| `docker compose --profile full up -d --build app` (default demo limit, 6 per client per 15 min) | Built and started; `/health/ready` Healthy; `/`, `/case-study`, `/app/home`, `/favicon.svg`, `/social-preview.png` return 200; `Demo__ProvisionPermitsPerWindow` = 6 in the container |
| `E2E_BASE_URL=http://localhost:8080 npx playwright test --project=chromium demo-scenario accessibility.spec.ts:54` | **2 passed** against the container (guided demo scenario; persona switcher in the sidebar) |

The full Playwright suite was not run against the default-limit container: it starts about 16 demo workspaces and
the production limit allows 6 per client per 15 minutes (see Known issues). It passed against the production build
served by the API, and two specs passed against the container.

Earlier checks still valid (no backend or workflow changes since): `dotnet build -c Release -warnaserror` 0 warnings,
actionlint no findings, gitleaks no leaks.

Local latency (pre-redesign; backend unchanged since), measured with `node scripts/measure-latency.mjs http://127.0.0.1:8080 30` against the
production container and SQL Server 2022 in Docker on the development machine (not a hosted environment):

| Request | Median | p95 |
| --- | --- | --- |
| `POST /api/demo/start` (provision tenant + seed, n=3) | 184 ms | 185 ms |
| `GET /api/overview` | 16 ms | 28 ms |
| `GET /api/projects/{id}/dashboard` | 33 ms | 49 ms |
| `GET /api/projects/{id}/work-orders` | 16 ms | 25 ms |
| `GET /api/projects/{id}/blocker-summary` | 16 ms | 20 ms |

These are single-machine numbers for orientation only; nothing has been measured on a hosted environment.

## GitHub and CI (2026-11-15)

- Repository: https://github.com/ved-cmpt/SiteRoof (public). `main` pushed with its full 72-commit history; before
  the first push the author/committer email of every commit was changed to the account's GitHub noreply address
  (messages, dates and trees unchanged). gitleaks on the full history: no leaks.
- First CI run on `main` (run 43747376084): all jobs passed.

| Job | Result |
| --- | --- |
| Backend build and tests | 60 passed, 0 failed (xUnit; SQL Server 2022 via Testcontainers) |
| Frontend lint, test and build | Lint clean; 14 passed (3 files, Vitest); build succeeded |
| Playwright end-to-end | 16 passed (chromium project) |
| Docker image build | Succeeded |
| ci-ok | Passed |

  Annotations only: some actions (`checkout@v4`, `setup-node@v4`, `setup-dotnet@v4`, `upload-artifact@v4`,
  `download-artifact@v4`, `paths-filter@v3`, docker actions) target the deprecated Node.js 20 runtime and are forced
  onto Node.js 24; the monthly Dependabot github-actions group is expected to bump them.
- Repository settings: description and topics set; Dependabot alerts and security updates enabled; `main`
  protected (pull request required with 0 approvals, required status check `ci-ok`, no force-push, no deletion,
  rules apply to administrators).

## Free hosting preparation (2026-12-15)

Target: Render free web service (Frankfurt, `render.yaml` Blueprint) and an Azure SQL Database free-offer
database (Sweden Central, `siteroof-sql-ved.database.windows.net`, database `siteroof`). Nothing is provisioned.

- **Idle database stays asleep.** The outbox dispatcher no longer polls every 2 s: approvals, manual retries and
  demo provisioning raise an in-process signal after commit; the dispatcher sleeps until the next signal or the
  earliest scheduled retry, and with an empty queue makes no database calls. Expired-demo cleanup is no longer
  a 10-minute timer; it runs in the background when a visitor starts or resets a demo, at most once per hour.
  The outbox dispatcher is the only hosted service, and a test checks that.
- **Health:** `/health/live` (Render's health check) never touches the database; `/health/ready` still checks it.
- **Azure SQL readiness:** retries on transient errors (6 attempts, delays capped at 20 s), connect timeout
  raised to at least 60 s, `Encrypt=False` refused in Production, 5-minute command timeout for startup
  migrations, role creation safe if two instances start together.
- **UI:** API calls slower than 2.5 s show "Waking up the database, one moment…". The Approvals page shows the
  worker as idle, scheduled (next retry) or running instead of "last ran".
- **Proxy and cookies:** `XSRF-TOKEN` now follows the same Secure policy as the auth cookie; forwarded headers
  trust only the hop Render appends (`ForwardedHeaders__ForwardLimit`, default 1).
- **Container fix:** Dependabot's images update (#1) had moved the Dockerfile to .NET 11 images, but the app
  targets .NET 10, so the image built but would not start ("You must install or update .NET"). The images are
  back on `sdk:10.0.405` / `aspnet:10.0.16`; Dependabot ignores .NET image major updates; CI now starts the image
  and requires `/health/live` to answer without a database.

Verification (2026-12-15, Windows 11, Docker Desktop):

| Command | Result |
| --- | --- |
| `dotnet build SiteRoof.slnx -c Release -warnaserror` | Succeeded, 0 warnings |
| `dotnet test SiteRoof.slnx -c Release` | **67 passed**, 0 failed (60 existing + 7 new hosting tests) |
| `cd web; npm run lint` | All files pass linting |
| `cd web; npm test` | **17 passed** (4 files; 3 new for the waking-up notice) |
| `cd web; npm run build` | Succeeded, no warnings; initial bundle 343.07 kB raw / 89.24 kB estimated transfer |
| `cd tests/e2e; npx playwright test --project=chromium` | **16 passed** |
| actionlint on `.github/workflows` | No findings |
| Production image with the Render settings, against local SQL Server | `/health/live` and `/health/ready` 200; with `X-Forwarded-Proto: https` the antiforgery, `XSRF-TOKEN` and auth cookies are `secure`; HSTS and CSP sent for a non-localhost host; no error logs |
| Production image with no reachable database (`Database__MigrateOnStartup=false`) | `/health/live` returns `Healthy` |

`HostingTests` runs its own app copies against fresh databases: startup on an empty database applies every
migration, creates both views and the four roles, and repeats safely; an idle app opens **zero** database
connections over six simulated hours (twice: after startup and after the queue drains), liveness opens none,
readiness does; an approval is delivered immediately via the signal, its 503 retry fires on schedule, and cleanup
runs once per interval.

## Deployment — VERIFIED (2026-12-15)

- **URL:** https://siteroof.onrender.com
- **Web service:** Render free web service `siteroof`, region Frankfurt (from the `render.yaml` Blueprint), Docker,
  health check `/health/live`, auto-deploy on every commit to `main`. Responses come through Render's proxy
  (`x-render-origin-server: Kestrel`, `rndr-id` headers).
- **Database:** Azure SQL Database free offer, server `siteroof-sql-ved.database.windows.net`, database
  `siteroof`, region Sweden Central (DNS resolves to `cr7.swedencentral1-a.control.database.windows.net`).
- Secrets (`ConnectionStrings__SiteRoof`, `Erp__ApiKey`) are set only in Render's dashboard.

Checks run against the live URL on 2026-12-15:

| Check | Result |
| --- | --- |
| `GET /health/live` | 200 `Healthy` (0.25 s) |
| `GET /health/ready` | 200 `Healthy` (database reachable, 0.68 s) |
| `GET /` | 200, `Content-Security-Policy` and `Strict-Transport-Security: max-age=2592000` present |
| `GET /api/auth/me` | 200; `siteroof.af` and `XSRF-TOKEN` cookies are `secure` |
| `E2E_BASE_URL=https://siteroof.onrender.com npx playwright test --project=chromium demo-scenario` | **1 passed** (57 s): guided scenario end to end on the hosted app, including the ERP 503 and successful retry |

Not measured on the hosted environment: latency under load, cold-start time and database resume time. The
service had been woken by the checks above, so none of these numbers include a cold start.

## Known issues and limitations

- On Render free, the first visit after 15 idle minutes waits for the container to start and the database to
  resume (about a minute).
- Data-protection keys are not persisted: a container restart signs visitors out (they start a new demo).
- Rate limiting is in memory, per instance.
- Dependabot's `open-pull-requests-limit: 2` applies per ecosystem (GitHub has no global cap).
- Running the full Playwright suite against the container or a hosted URL needs a higher demo provisioning
  limit (`DEMO_PROVISION_PERMITS` / `Demo__ProvisionPermitsPerWindow`), because each spec creates a workspace.
- Material form fields in the work-order, project and material dialogs keep their own outline style; all other
  app forms use the shared labelled fields.
- The optional language-model summary provider is an interface only; no provider is implemented or configured.

## Owner-only next steps

None required. Optional: watch whether unrelated visitors share the demo rate limit behind Render's proxy
(`ForwardedHeaders__ForwardLimit`, see `docs/DEPLOYMENT.md` §3), and keep an eye on the monthly free vCore
allowance in the Azure portal.

Done: GitHub repository with `ci-ok` required (§1); Azure SQL free-offer database (§2); Render service from the
Blueprint with the secrets and firewall rules (§3); smoke test (§4, results above).

## How to resume

Read `docs/PROJECT_SPEC.md` and this file. Start the stack with `docker compose up -d db` and `./scripts/dev-api.ps1`, then
run the verification commands above before changing anything.
