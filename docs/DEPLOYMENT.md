# Deployment guide (owner steps)

> **Status: NOT DEPLOYED.** The repository is prepared for free hosting (`render.yaml`, Azure SQL settings), but
> nothing has been provisioned from it. The target is a **Render free web service in Frankfurt** built from the
> repository `Dockerfile`, and an **Azure SQL Database free-offer database in Sweden Central**. Both need the
> owner's own accounts; no credentials are stored in the repository.

## What gets deployed

One container (`Dockerfile`): the ASP.NET Core API plus the built Angular app, listening on `$PORT` (8080). On
startup it applies EF Core migrations to the database (creating the schema and the two T-SQL views in an empty
database) and creates the four base roles if missing. This is idempotent and safe on every restart. Guest demo
data is seeded per visitor when they start a demo; there is no shared seed to run.

| Piece | Where | Name |
| --- | --- | --- |
| Web service | Render, region **Frankfurt**, plan **Free** | `siteroof` (from `render.yaml`) |
| Database server | Azure SQL, region **Sweden Central** | `siteroof-sql-ved.database.windows.net` |
| Database | Azure SQL Database free offer (serverless) | `siteroof` |

## 1. GitHub repository

Done: https://github.com/ved-cmpt/SiteRoof, with `main` protected (pull request plus the `ci-ok` check). Render
deploys every commit to `main`, and every commit to `main` has passed CI.

## 2. Azure SQL Database (free offer)

1. Azure portal → **SQL databases** → **Create**.
2. Logical server `siteroof-sql-ved` in **Sweden Central**, **SQL authentication**, an admin login and a strong
   password (keep it in a password manager; it is entered only in Render's dashboard).
3. Database name `siteroof`. On *Basics* select **Apply offer** for the free Azure SQL Database offer (serverless
   General Purpose, 100,000 vCore seconds plus 32 GB of data per month). When the free amount is used up choose
   **Auto-pause the database until next month**, so it never bills. Leave auto-pause on.
4. *Networking*: **Public endpoint**. Firewall rules are added in step 3.4 below (Render's outbound addresses)
   plus, optionally, your own IP for a SQL client. Do **not** open 0.0.0.0–255.255.255.255.

### Connection string format

```
Server=tcp:siteroof-sql-ved.database.windows.net,1433;Initial Catalog=siteroof;Persist Security Info=False;User ID=<admin-login>;Password=<password>;MultipleActiveResultSets=False;Encrypt=True;TrustServerCertificate=False;Connection Timeout=60;
```

Replace `<admin-login>` and `<password>` only. In Production the app refuses a connection string with
`Encrypt=False`, and raises any `Connection Timeout` below 60 seconds to 60, because a paused database can
take that long to accept a login. EF Core retries transient errors (including "database is not currently
available" while it resumes) up to 6 times, with delays capped at 20 seconds.

Least privilege later (optional): run migrations once with the admin login
(`dotnet run --project api/SiteRoof.Api -- --migrate-only` with the connection string set locally), create a
contained database user with `db_datareader` and `db_datawriter`, use it in Render and set
`Database__MigrateOnStartup=false`.

## 3. Render web service (free, Blueprint)

1. render.com → **New** → **Blueprint** → connect the GitHub repository `ved-cmpt/SiteRoof`, branch `main`.
   Render reads `render.yaml`: one Docker web service `siteroof`, plan Free, region Frankfurt, health check
   `/health/live`, auto-deploy on every commit to `main`.
2. Render asks for the two values marked `sync: false`:

   | Key | Value |
   | --- | --- |
   | `ConnectionStrings__SiteRoof` | the connection string above, with the real login and password |
   | `Erp__ApiKey` | a random string (32+ characters recommended), e.g. from `openssl rand -hex 24` |

   Everything else is set by the Blueprint: `ASPNETCORE_ENVIRONMENT=Production`, `PORT=8080`,
   `ForwardedHeaders__Enabled=true`, `Security__SecureCookies=true`, `Database__MigrateOnStartup=true` and the
   normal demo limit `Demo__ProvisionPermitsPerWindow=6` (per client per 15 minutes).
3. Apply. The first build takes several minutes.
4. Render dashboard → service `siteroof` → **Connect** → **Outbound** → copy the outbound IP ranges and add each
   one as a firewall rule on the Azure SQL server (*Networking* → *Firewall rules*). If the first deploy failed
   because the database was unreachable, choose **Manual Deploy** → **Deploy latest commit**.

Behind Render's proxy: Render terminates TLS and forwards `X-Forwarded-Proto`/`X-Forwarded-For`, which the app
honours, so requests are seen as HTTPS, HSTS is sent and every cookie (auth, antiforgery, `XSRF-TOKEN`) is
`Secure`. Only the address Render's proxy appended is trusted (`ForwardedHeaders__ForwardLimit`, default 1), so
a client cannot spoof its address to get around the demo rate limit. Do not set `Security__SecureCookies=false`
in a hosted environment.

## Free-tier limits and what to expect

- **Render free web service sleeps after 15 minutes without traffic.** The next visit starts the container
  again (Render shows a loading page). Startup applies migrations, which also wakes the database.
- **The database auto-pauses when idle** and resumes on the next query. Resuming uses free vCore time, so the
  app avoids waking it: the health check Render calls (`/health/live`) never touches it, the outbox worker
  sleeps until an approval is committed or a retry is due, and expired-demo cleanup runs only when a visitor
  starts a demo (at most once an hour). There is no other scheduled database work; `HostingTests` checks that
  an idle app opens no database connection. `/health/ready` does query the database: use it by hand only.
  Pooled connections stay open for a few minutes after the last request, so the database pauses after that
  plus its auto-pause delay.
- **The first visit after a quiet period can take about a minute** (container start plus database resume).
  The app shows "Waking up the database, one moment…" when an API call takes longer than 2.5 seconds.
- Demo sessions do not survive a restart (data-protection keys are not persisted); visitors start a new demo.
- If the monthly free database allowance runs out, the database stays paused until the next month and the demo
  shows errors until then.

## 4. Smoke test (required before claiming it is live)

```powershell
$base = "https://<service>.onrender.com"
curl.exe -s "$base/health/live"       # 200 Healthy, without touching the database
curl.exe -s "$base/health/ready"      # 200 Healthy (wakes the database; can take up to a minute)
curl.exe -sI "$base/"                 # 200 with Content-Security-Policy and Strict-Transport-Security
curl.exe -sI "$base/api/auth/me"      # Set-Cookie XSRF-TOKEN ...; secure
# Full browser scenario against the hosted site (uses ~16 demo workspaces; raise
# Demo__ProvisionPermitsPerWindow temporarily or run specs individually):
cd tests/e2e; $env:E2E_BASE_URL = $base; npx playwright test --project=chromium
```

Record the date, URL and results in `docs/STATUS.md`, then update the README "Hosting status" line.

## 5. Rollback and operations

- Render keeps previous deploys: *Events* → select a deploy → **Rollback**.
- Logs are structured JSON (Render *Logs* tab). Each API request logs method, path, status, elapsed ms,
  user id and trace id; errors include the `traceId` returned in ProblemDetails.
- Guest tenants expire after 8 hours and are deleted by the next cleanup pass. There is no shared demo data to reset.

## Alternatives (not configured)

The same container runs on Azure App Service for Containers or Azure Container Apps with the same environment
variables. A separate static host for the Angular app is unnecessary because the API serves it from the same
origin, which keeps cookie auth simple and CORS unused.
