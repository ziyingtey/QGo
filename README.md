# QGo — Queue Management System

Bank branch queue system (FYP): unified per-lane queue for **online bookings** and **walk-ins**, live updates over **SignalR**, and an **ML-assisted wait-time ETA**.

## Architecture

| Part | Path | Port | Notes |
|------|------|------|-------|
| API (.NET 8) | `src/QMS.Api` | **5154** | REST + SignalR hub `/hubs/queue`, JWT + RBAC, background jobs. Swagger at `/swagger`. |
| Domain / logic / EF | `src/QMS.Domain`, `src/QMS.Application`, `src/QMS.Infrastructure` | – | Entities, capacity + dispatch + formula estimator, `QmsDbContext`. |
| ML sidecar (Python) | `ml/` | **5099** | `serve_wait_model.py` serving `wait_model.joblib`. **Auto-started by the API** (`MlSidecarHostedService`). |
| Staff web (Vite + React) | `apps/staff-web` | 5173 | Staff Deck (`/`), Manager (`/manager`), public walk-in page (`/walk-in`), printable branch QR (`/walk-in-qr`, staff login). |
| Customer app (Expo) | `apps/customer` | Expo | Booking, geofenced check-in, Track. |
| SQL scripts | `database/` | – | Schema and seed inserts (branches, services, counters, staff). |

## How walk-in works

Walk-in tickets are **not** taken in the customer app.

1. **QR scan (public):** staff open `/walk-in-qr` (calls `GET /api/branches/{branchId}/walk-in-link`, Staff policy) and display/print the branch QR. It links to the public `/walk-in` page with a **daily HMAC token** (`WalkIn:TokenSecret`; HMAC-SHA256 of branch + branch-local date, 8 chars; yesterday's token stays valid for `GraceMinutesAfterMidnight`, default 30 min). The page refreshes the token every 5 min.
2. Customers scan the QR, pick a service, and get a ticket via `POST /api/queue/walk-in` — **anonymous, no capacity/daily limit**. The only limit is a global chained rate limiter applied to that POST endpoint only: **30 requests / 10 min per IP** AND **3 requests / 10 min per `X-Device-Id`** (both always applied; staff/manager bypass both). `GET /api/queue/walk-in/mine` and `POST walk-in/staff` are not rate-limited.
3. **Staff-issued:** staff can issue a walk-in at the counter from the Staff Deck (`POST /api/queue/walk-in/staff`, no token, no rate limit).

Set `WalkIn:PublicWebBaseUrl` to the staff-web public origin so QR URLs point to the right host (otherwise the request origin is used).

## Customer app scope

- **Booking** of service slots (branch search, map/distance, saved branches).
- **Check-in** for a booking, **geofenced**: the device location must be within the branch `GeofenceMeters` (default **80 m**; GPS accuracy tolerance up to 100 m is applied server-side).
- **Track**: live position / ETA / now serving (SignalR + poll backup), notifications.

## Wait-time ETA

Shared by Track, Staff and Manager (`QmsQueueService`):

- **Counter simulation** (`CounterSimulationEstimator`) — simulates active counters serving the lane.
- **ML** — HTTP call to the sidecar (`MlWait:BaseUrl`, default `http://127.0.0.1:5099`) with a hard **400 ms timeout** (`MlWait:TimeoutMs`).
- **Formula** (`FormulaWaitTimeEstimator`) — baseline / fallback.

Priority: if ML answers, its value is used after a **sanity clamp** (between 0.5× formula and 1.5× simulation, or 2.5× formula if no simulation); otherwise the simulation value; otherwise the formula. Set `MlWait:Enabled=false` to disable ML.

## Manager queue-pressure alert

Manager dashboard → Alerts (`GET` manager insights → `ManagerQueuePressure`). Same rule as the simulator's reactive manager: a lane alerts when queue-eligible waiting tickets per Active counter serving it ≥ `ManagerAlerts:QueuePerCounterThreshold` (default 4), or the longest current wait ≥ `ManagerAlerts:LongestWaitMinutesThreshold` (default 25 min). The alert suggests a Closed counter to open, or the idle/least-busy Active counter to add the service to. Nothing is changed automatically.

## Database

- `ConnectionStrings:Default` set → **SQL Server**; schema created with `EnsureCreated()` on startup (no migrations applied automatically).
- Connection string **empty** → **EF InMemory** database (demo, data lost on restart).
- **Breaking schema change:** `QueueEntries.ServiceDay` was added (unique index on `BranchId, ServiceDay, TicketNumber`). `EnsureCreated` does not alter an existing DB — **drop and recreate** the database (then reload seed data from `database/`), or add the column/index with a manual migration.
- **ML training schema v4:** `ML_TRAINING_DATA.IdleListeningCounters` / `CounterSimEtaMinutes` (27-feature model; `BranchCode` is stored but not a feature). Existing DBs: run `database/migrations/005_ml_training_v4_features.sql` (after 004); the API also adds the two nullable columns at startup if they are missing (`MlTrainingSchemaEnsure`). Training reads `FeatureSchemaVersion = 'v4'` rows only.
- No demo data is inserted on startup. Load branches/services/counters/staff via `database/*.sql`; customers register through the app (`POST /api/auth/register`).

## Run locally

### 1. ML environment (once)

```bash
cd ml
python3 -m venv .venv
source .venv/bin/activate
pip install -r requirements.txt   # wait_model.joblib was trained with scikit-learn 1.6.1
pip install scikit-learn==1.6.1   # pin to match the saved model
```

The API looks for `ml/.venv/bin/python` (then `python3` on PATH) and starts the sidecar itself. If it can't, ETA falls back to simulation/formula. To run it manually: `python serve_wait_model.py --port 5099`.

### 2. API

```bash
cd src/QMS.Api
ASPNETCORE_ENVIRONMENT=Development dotnet run --urls "http://0.0.0.0:5154"
```

Binding to `0.0.0.0` makes it reachable from phones on the same LAN. Configure `ConnectionStrings:Default`, `WalkIn:TokenSecret`, `Smtp`, `MlWait` in `appsettings*.json` / user secrets.

### 3. Staff web

```bash
cd apps/staff-web
npm install
npm run dev -- --host     # --host exposes Vite on the LAN (test /walk-in from a phone)
```

Point it at the API with `VITE_API_URL` or the Vite proxy (`VITE_DEV_USE_PROXY=true`, `VITE_DEV_API_PROXY_TARGET`) in `apps/staff-web/.env.local` (restart `npm run dev` afterwards). With the proxy the browser only talks to the Vite server, which avoids "Failed to fetch" when the API IP is not reachable from the browser; without it, set `VITE_API_URL=http://<API_HOST>:5154` and run the API with `--urls "http://0.0.0.0:5154"`. For phone testing, set `WalkIn:PublicWebBaseUrl` (or open `/walk-in-qr` via the LAN IP) so the QR points to `http://<LAN_IP>:5173/walk-in`.

### 4. Customer app (Expo)

```bash
cd apps/customer
npm install
cp .env.example .env      # set EXPO_PUBLIC_API_URL=http://<LAN_IP>:5154 for a physical device
npx expo start
```

Android emulator: `EXPO_PUBLIC_API_URL=http://10.0.2.2:5154`. Allow location to check in.

## Local secrets

`appsettings.Development.json` is tracked in git, so real passwords live in [.NET User Secrets](https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets) (stored outside the repo; loaded automatically when `ASPNETCORE_ENVIRONMENT=Development`). Set them once per dev machine:

| Key | Description |
|-----|-------------|
| `ConnectionStrings:Default` | SQL Server connection string (if empty, the API falls back to EF Core InMemory for quick demos) |
| `WalkIn:TokenSecret` | HMAC-SHA256 secret for walk-in QR tokens (any string of 16+ chars) |
| `Smtp:User` / `Smtp:Password` | SMTP username and password (Gmail: your address + a 16-character app password) |

```bash
dotnet user-secrets set "ConnectionStrings:Default" "Server=localhost,1433;Database=QMS;User Id=sa;Password=<YOUR_PASSWORD>;TrustServerCertificate=True;MultipleActiveResultSets=true" --project src/QMS.Api
dotnet user-secrets set "WalkIn:TokenSecret" "<YOUR_WALKIN_SECRET>" --project src/QMS.Api
dotnet user-secrets set "Smtp:User" "<YOUR_SMTP_USER>" --project src/QMS.Api
dotnet user-secrets set "Smtp:Password" "<YOUR_SMTP_PASSWORD>" --project src/QMS.Api
```

In Docker or CI use environment variables with the `__` separator instead, e.g. `ConnectionStrings__Default`, `WalkIn__TokenSecret`, `Smtp__User`, `Smtp__Password`.

## Email (SMTP)

Registration and password reset send a 6-digit OTP by email; the customer app verifies it with `POST /api/auth/verify-otp`. Configure the `Smtp` section (`Host`, `FromEmail`, `User`, `Password`). With `Smtp:DryRun: true` the API logs the code instead of sending mail. For Gmail, enable 2-step verification, create an App password, and use it as `Smtp:Password`. `PublicUrls:ApiPublicBaseUrl` is only needed for the legacy `GET /api/auth/verify-email` link.

## Key endpoints

- Auth: `POST /api/auth/login|register|verify-otp|resend-verification|forgot-password|reset-password`, `GET /api/auth/verify-email`
- Branches: `GET /api/branches`, `GET /api/branches/{b}/services/{s}/summary`, `GET /api/branches/{b}/services/{s}/slots?day=`, `GET /api/branches/{b}/walk-in-link` (staff)
- Bookings: `POST /api/bookings`, `POST /api/bookings/{id}/check-in` (`{latitude, longitude, accuracy}`), `PATCH .../reschedule`, `POST .../cancel`
- Queue: `POST /api/queue/walk-in?t=` (public), `GET /api/queue/walk-in/mine`, `POST /api/queue/walk-in/staff`, `GET /api/queue/status?branchId=&ticket=`
- Staff: `POST /api/staff/call-next|start-service|end-service`, `GET /api/staff/my-counter`
- Manager: `/api/manager/branches/{b}/counters…`, `operational-settings`, `insights`; dashboard `GET /api/branches/{b}/dashboard/live`

Check Swagger for exact request shapes.

## Queue rules (summary)

- Each ticket belongs to a service lane; **Call next** only considers **Active** counters allowed for that lane.
- Call Next uses **FIFO** ordering across all eligible tickets in the counter's allowed lanes (earliest `CreatedAt` first, then `Id` tiebreak).
- Background jobs: booking lifecycle (late → `LateDegraded`, no check-in → `NoShow`), daily queue rollover per branch, after-hours counter close, ML snapshot collection.

SignalR hub `/hubs/queue` is anonymous; clients call `WatchBranch(branchId)` and receive `QueueUpdated`, `TicketCalled`, `CountersUpdated`.
