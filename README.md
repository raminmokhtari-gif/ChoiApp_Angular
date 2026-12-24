# Choi AI Business Operations Platform

Angular frontend + ASP.NET Core (C#) backend + EF Core + SQL Server. One ASP.NET Core service serves the built Angular app (`ChoiApp.Server/wwwroot`) and the REST API (`/api/*`).

## Project layout

- `ChoiApp.Server/` – ASP.NET Core 10 Web API, EF Core 10, SQL Server database `Choi_AI_Operations`
  - `Models/Entities.cs` – all tables (32 from the spec + `RolePermissions`, `Customers`)
  - `Data/AppDbContext.cs`, `Data/DbSeeder.cs` – schema and startup seed (roles, permissions, 15 agents, 7 workflows / 82 steps)
  - `Services/` – `QwenClient` (one shared Qwen3 4B model service), `VoiceService` (STT/TTS proxy), `WorkflowEngine`, `AssistantService`, `AuditService`, `TokenService`, `PasswordHasher`
  - `Controllers/` – Auth, Dashboard, Agents, Workflows/Cases, Approvals, Customers, Reports, Settings, Assistant, Voice, Knowledge
  - `Migrations/` – EF Core migration `InitialCreate`
- `choiapp.client/` – Angular 22 standalone app (landing, login, dashboard pages, assistant, voice). Builds to `ChoiApp.Server/wwwroot`.
- `Dockerfile`, `railway.json`, `docker-compose.yml`, `.env.example` – deployment.

## Local development (Windows)

1. Start SQL Server (local instance, Windows auth) and confirm `sqlcmd -S localhost -E -C -Q "SELECT 1"` works.
2. Backend (Development uses the dev bootstrap defaults `owner / ChoiLocal2026!` and a `client / ChoiClient2026!` contact with the CLIENT role):

   ```bash
   cd ChoiApp.Server
   dotnet run   # http://localhost:5268, applies migrations and seeds on startup
   ```

3. Frontend dev server (optional; the built app is also served directly by the backend at http://localhost:5268):

   ```bash
   cd choiapp.client
   npm install
   npm start    # ng serve on http://localhost:62113 with /api proxy to :5268
   ```

4. Rebuild the client into the server:

   ```bash
   cd choiapp.client && npx ng build   # output: ChoiApp.Server/wwwroot
   ```

## Configuration (environment variables)

| Variable | Purpose |
| --- | --- |
| `ConnectionStrings__Default` | SQL Server connection string for `Choi_AI_Operations` |
| `Jwt__Key` | JWT signing key, 32+ characters (required in Production) |
| `CHOI_BOOTSTRAP_USER` / `CHOI_BOOTSTRAP_PASSWORD` | First owner user, created on first startup |
| `CHOI_BOOTSTRAP_CLIENT_USER` / `CHOI_BOOTSTRAP_CLIENT_PASSWORD` | Optional CLIENT-role contact user (needed to decide CLIENT approval gates) |
| `Bootstrap__AllowDevDefault` | `true` only in local Development; must be `false` in Production |
| `Ai__Qwen__BaseUrl`, `Ai__Qwen__Model`, `Ai__Qwen__ApiKey`, `Ai__Qwen__Enabled`, `Ai__Qwen__TimeoutSeconds` | Shared Qwen3 4B service (Ollama-compatible `POST {BaseUrl}/api/chat`) |
| `Voice__Stt__BaseUrl`, `Voice__Stt__ApiKey`, `Voice__Stt__Model`, `Voice__Stt__Language` | Speech-to-text (OpenAI-compatible `/audio/transcriptions`) |
| `Voice__Tts__BaseUrl`, `Voice__Tts__ApiKey`, `Voice__Tts__Model`, `Voice__Tts__Voice` | Text-to-speech (OpenAI-compatible `/audio/speech`) |
| `OAuth__Google__ClientId`, `OAuth__Google__ClientSecret` | Google OAuth 2.0 / OpenID Connect web client (secret stays on the server) |
| `OAuth__Microsoft__ClientId`, `OAuth__Microsoft__ClientSecret` | Microsoft Entra ID app registration (secret stays on the server) |
| `OAuth__Microsoft__TenantId` | Optional Microsoft tenant: `common` (default), `organizations`, `consumers` or a tenant ID |
| `OAuth__RedirectBaseUrl` | Optional public base URL for the OAuth callback (default: request scheme + host) |

No credentials are stored in the repository. See `.env.example`.

## Social sign-in (Google and Microsoft) and Sign Up

- **Endpoints** (ASP.NET Core, server-side authorization code flow with PKCE, state and nonce):
  - `GET /api/auth/oauth/{google|microsoft}/start` – creates the protected HttpOnly state cookie and redirects to the provider.
  - `GET /api/auth/oauth/{provider}/callback` – validates state, exchanges the code on the server with the client secret, validates the ID token signature, audience, issuer, lifetime and nonce, links or creates one account, and redirects to `/?oauth_code=...`.
  - `POST /api/auth/oauth/exchange` – the SPA swaps the one-time code (2-minute lifetime) for the normal JWT session.
  - `POST /api/auth/register` – creates one new account (full name, company name, email, username, password of 10+ characters) with the `CLIENT` role and returns the normal JWT session.
- **Sign-up page:** click **Sign Up** on the login card. It uses the same view architecture as the login page (no duplicate registration screen). Username and email are unique (case-insensitive); duplicates return HTTP 409.
- **OAuth accounts:** an existing account with the same verified email is linked to the provider (no duplicate account). A new verified-email user gets one `CLIENT`-role account. Google accounts must have `email_verified=true`.
- **Redirect URIs to register with the providers** (must match exactly):
  - Google Cloud Console → APIs & Services → Credentials → OAuth client ID (Web application): `https://<your-host>/api/auth/oauth/google/callback` (local: `http://localhost:5268/api/auth/oauth/google/callback`).
  - Microsoft Entra admin center → App registrations → Web platform → Redirect URI: `https://<your-host>/api/auth/oauth/microsoft/callback` (local: `http://localhost:5268/api/auth/oauth/microsoft/callback`). Microsoft accepts only `https://` or `http://localhost`, not `http://127.0.0.1`.
- **One callback host:** set `OAuth__RedirectBaseUrl` (local: `http://localhost:5268`; production: `https://<your-host>`). The OAuth start moves to that host first, so the callback URL and the protected state cookie always use the same address. Development sets `http://localhost:5268` in `appsettings.Development.json`. Open the app at `http://localhost:5268` or `http://127.0.0.1:5268`; the provider callback always returns to `http://localhost:5268`. Register only the `localhost` URI for local development.
- **Without credentials:** the buttons stay on the login card. Clicking one returns to the login page with a clear message that the provider is not configured yet. No fake sign-in is shown.
- **Secrets:** keep both client secrets only in server environment variables or server-side configuration. The Angular client never receives them.

## Real behaviour and limits (no simulated results)

- Agent steps call the configured Qwen service. If it is not configured or not reachable, the step fails with a clear error and the case status becomes `Failed`. No fake output is written.
- Assistant and voice endpoints return HTTP 503 with an explanation when the model / STT / TTS service is not configured.
- Approval gates need a user with the named role (`CEO` or `CLIENT`) **and** the `approvals.decide` permission. A decision from the wrong role is rejected with 403. Gates never auto-approve.
- Manual steps need a human note. The record is stored as `USER_RECORDED_NOT_INDEPENDENTLY_VERIFIED` and is not formal acceptance.
- Fee step (`calculate_explicit_fee` in WF-04) calculates `fee_percent % × trade_value` from case inputs when present; otherwise it waits as a manual step.
- Every login, workflow change, approval, manual step, task assignment, customer change and agent change is written to `AuditLogs`. Unexpected errors are written to `ErrorLogs`.

## Railway deployment

1. Push this repository to GitHub and create a Railway project from it. `railway.json` uses the `Dockerfile` builder and health check `/health`.
2. Add a SQL Server database service with a persistent volume mounted at `/var/opt/mssql` (Railway does not offer managed SQL Server; attach a SQL Server image service with that volume, or use an external SQL Server). Use Railway private networking for the connection string (`Server=<sql-service>.railway.internal,1433;Database=Choi_AI_Operations;User Id=sa;Password=...;TrustServerCertificate=True;Encrypt=False`).
3. Set the app service variables from `.env.example`: `ConnectionStrings__Default`, `Jwt__Key`, `CHOI_BOOTSTRAP_USER`, `CHOI_BOOTSTRAP_PASSWORD`, `Bootstrap__AllowDevDefault=false`, `Ai__Qwen__*`, `Voice__*`, `OAuth__*`. Never commit secrets. Set the Qwen URL to a separately hosted Qwen3 4B service (for example an Ollama container with `qwen3:4b` and a volume).
4. Deploy. On startup the app runs EF Core migrations and seeds roles, permissions, agents, workflows and the owner user.
5. Liveness health check: `GET /health`. Detailed status: `GET /api/reports/health` (database, Qwen, STT and TTS).

Alternative single-host deployment with Docker Compose (SQL Server + app, volume `mssql-data` at `/var/opt/mssql`):

```bash
MSSQL_SA_PASSWORD='...' JWT_KEY='...' CHOI_BOOTSTRAP_PASSWORD='...' docker compose up -d --build
```

## Database backup and restore

- Full backup to a file:

  ```bash
  sqlcmd -S <server> -U sa -P '<pwd>' -C -Q "BACKUP DATABASE [Choi_AI_Operations] TO DISK = N'/var/opt/mssql/backup/Choi_AI_Operations.bak' WITH INIT, COMPRESSION"
  ```

  In Docker: `docker compose exec sqlserver mkdir -p /var/opt/mssql/backup` first. The backup sits on the persistent volume `/var/opt/mssql`.
- Restore:

  ```bash
  sqlcmd -S <server> -U sa -P '<pwd>' -C -Q "RESTORE DATABASE [Choi_AI_Operations] FROM DISK = N'/var/opt/mssql/backup/Choi_AI_Operations.bak' WITH REPLACE"
  ```

- Copy the `.bak` file off the volume to external storage on a schedule (for example a daily `cron` job in the SQL Server container or a Railway cron service).
- Schema changes use EF Core migrations: `dotnet ef migrations add <Name> --output-dir Migrations` then `dotnet ef database update` (or let the app migrate on startup).

## Verification done in this build

- `dotnet build` succeeds; EF migration `InitialCreate` applies to SQL Server; startup seed creates 17 roles, 17 permissions, 15 agents, 7 workflows, 82 steps and the owner/client users.
- API checks (against the running server): login/roles/permissions, agents list and detail, workflows list (7 workflows, 82 steps), dashboard, reports, settings, knowledge base create/add/delete, customers CRUD + search + validation + duplicate check, cases list/start/cancel, task assignment, assistant conversation history, honest 503 errors for missing Qwen model / voice.
- Workflow mechanics were tested in full with a local test stub for the `/api/chat` contract (not part of the product): WF-04 ran through 3 CEO approval gates, 6 manual steps, the fee step (5% × 100000 = 5000) to `Completed` with 6 evidence records; WF-03 waited at its CLIENT gate, refused the owner's decision (403), accepted the client's rejection and closed as `Rejected`.
- **Not verified end-to-end against the real model or real speech services**: no `qwen3:4b` model was available locally (Ollama had no models and the model download was too slow), and no STT/TTS provider credentials were configured. Set `Ai__Qwen__BaseUrl` to a running Qwen3 4B service and `Voice__Stt__*` / `Voice__Tts__*` to test those paths.
- The Angular production build succeeds and the server serves `index.html`, JS and CSS. The UI was not viewed in a browser in this session.
