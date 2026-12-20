# Productivity Suite — Self-Hosted, One Command

A full-stack productivity app (calendar, task scheduler, Pomodoro timer, quick notes) that runs entirely on your own machine. One Docker Compose file, one command, one port — or run the pieces by hand while developing.

The React UI covers the full backend surface: a task editor modal (subtasks, recurrence, reminders, tags), month/week/day calendar views with drag-to-reschedule, conflicts and free slots, markdown notes with preview and task linking, and the live Pomodoro timer — in light or dark mode (follows your OS preference, toggle persisted, no flash on load).

Built as a microservices system to mirror real-world distributed architecture patterns, while still being trivially self-hostable on a laptop, a NUC, or a small VPS.

## Quick start

**Prerequisite:** [Docker](https://docs.docker.com/get-docker/) with the compose plugin. That's it — the .NET SDK is only needed for development.

```bash
./scripts/install.sh   # generates secrets into .env (first run), builds, starts, waits for health
```

Then open **http://localhost:5000** — register an account and you're in.

- Data lives in a single Docker volume (`pgdata`); back it up with `scripts/backup.sh`
- Stop with `docker compose down` (data is kept), wipe with `docker compose down -v`
- Change the public port: set `GATEWAY_PORT` in `.env`
- Prefer doing it manually? `docker compose up -d --build` works too — without a `.env` it uses clearly-marked dev defaults

## Architecture

Each feature is an independently deployable ASP.NET Core Web API microservice, with its own database. The web UI is a React SPA served by the gateway; in production everything comes from one origin (no CORS, no separate static host).

```
  Browser ──► ApiGateway :5000 ── React SPA (static files) + /api/* + /hubs/*
                 │   JWT check at the edge, rate limiting, aggregated /health
                 ▼
   ┌──────────┬─────────┼───────────┬─────────┬─────────────┐
   ▼          ▼         ▼           ▼         ▼             ▼
 Auth      Tasks    Calendar      Notes   Pomodoro ── SignalR live timer
   │          │          ▲          │         │
   └──────────┴──────────┴──────────┴─────────┘
              One PostgreSQL instance, one database per service
```

| Service | Port (host dev) | Responsibility |
|---|---|---|
| **ApiGateway** | 5000 | Serves the SPA, routes `/api/*` and `/hubs/*` (YARP), edge JWT validation, CORS, rate limiting, aggregated `/health`, one Scalar page for every API; security headers (`nosniff`, `DENY` framing, referrer policy), JSON 404s for unknown backend paths, immutable caching for hashed `/assets/*` and `no-cache` for the HTML shell |
| **AuthService** | 5001 | Register, login (with lockout), JWT access tokens, rotating refresh tokens, logout / logout-all, profile, change password. Passwords need 8+ chars with upper, lower and a digit — no mandatory symbol |
| **TaskService** | 5002 | Tasks with priority, status, start/due dates, recurrence, reminders, subtasks, tags, archive; filtering, sorting, paging, today/upcoming/overdue views, stats. Publishes task events |
| **CalendarService** | 5003 | Calendar events with recurrence, range/agenda views, conflict detection, free-slot finder. **Mirrors scheduled tasks automatically** from TaskService events |
| **NotesService** | 5004 | Markdown notes with colours, tags, pinning, archive, trash (30-day auto purge), Postgres full-text search, optional task link |
| **PomodoroService** | 5005 | Server-side timer (start/pause/resume/complete/cancel), per-user settings, focus → short/long break cycle, auto-completion and auto-start, stats and streaks, **SignalR** live updates across devices |

Shared code lives in `shared/BuildingBlocks` (JWT validation, service defaults, event contracts).

### Communication

- **Synchronous:** the SPA calls REST endpoints through the gateway; service-to-service calls are authenticated with a shared internal token.
- **Asynchronous:** TaskService writes events (`TaskCreated`, `TaskUpdated`, `TaskRescheduled`, `TaskCompleted`, `TaskDeleted`) to an **outbox table** in the same transaction as the change. A background publisher **POSTs them to CalendarService's internal endpoint** (`/internal/task-events`, shared-secret header). CalendarService applies them idempotently. Delivery is at-least-once: if CalendarService is down, events wait in the outbox and are delivered once it's back.
  - Consumers are idempotent and tolerate out-of-order delivery: each calendar entry stores the timestamp of the last applied event, and older events are ignored.
  - No external broker required — works on a single machine with zero extra infrastructure. The outbox pattern keeps the door open for a real broker later.

### Auth flow

AuthService issues HS256 JWTs (`sub` = user id) valid for 60 minutes, plus a 14-day refresh token.
- **Refresh tokens:** stored only as SHA-256 hashes and rotated on every use. Presenting a token that was already rotated revokes all of that user's sessions.
- **Validation:** every service, and the gateway, validates JWTs with the same key, issuer and audience.
- **SignalR:** the client passes the token as `?access_token=` (`/hubs/pomodoro`).
- **SPA session:** the SPA keeps tokens in `localStorage`, refreshes transparently on 401 (single-flight), and signs out on unrecoverable auth failure.
- **Password policy:** 8+ characters with upper and lower case and a digit; no mandatory symbol (NIST-friendly). Registration errors surface the actual per-field messages, not a generic validation title.

### Frontend (the SPA)

React 18 + TypeScript + Vite, served by the gateway from `wwwroot` in production (Vite dev server on :5173 proxies `/api` and `/hubs` to the gateway when developing). Every backend capability is reachable from the UI:

- **Tasks** (`/tasks`): All / Today / Upcoming / Overdue / Done tabs, quick-add, and a full edit modal on click — title, description, priority, status, start/due dates, tags, reminder, recurrence (daily–yearly with interval and end date), and a subtask checklist (add/toggle/delete). Duplicate, delete confirmation, 🔗/🔔/🔁 badges for linked notes, reminders and recurrence; completing a recurring task toasts about the next auto-created occurrence.
- **Calendar** (`/calendar`): Month, week and day views. Week/day use an hour grid with overlap-aware layout and an all-day strip; month is droppable too. Drag a manual event to reschedule it (synced task entries and recurring series prompt you to edit the source instead). Today/prev/next navigation, a conflict banner from `/conflicts`, and a free-slot panel in day view that prefills the event form.
- **Notes** (`/notes`): Active / Archived / Trash views, search, colours, tags, pin/unpin, archive, restore, permanent delete. Write/Preview toggle renders markdown (`marked` + DOMPurify sanitisation). Notes can link to an open task (dropdown in the editor); linked notes show in the task editor and open via deep link `/notes?note=<id>`.
- **Pomodoro** (`/pomodoro`): Timer ring with start/pause/resume/complete/cancel, per-user settings, stats, daily-goal progress, 7-day chart and streaks; live updates over SignalR across devices.
- **Theme & polish:** Light/dark via CSS custom properties — OS preference on first visit, manual sidebar toggle persisted to `localStorage` (`ps.theme`), applied before first paint by an inline script in `index.html` (no flash). Self-hosted Roboto (400/500/700 via `@fontsource/roboto`, no external requests) and a Material-style touch ripple on buttons, nav items, tabs and calendar chips (`frontend/src/ripple.ts`). A global `ErrorBoundary` shows a recovery screen instead of a blank page if rendering ever throws.

---

## Tech Stack

- **Frontend:** React 18 + TypeScript, Vite, React Router 7, SignalR client, `marked` + DOMPurify (markdown notes), self-hosted Roboto via `@fontsource/roboto`; light/dark themes with CSS custom properties
- **Backend:** ASP.NET Core (.NET 10), EF Core 10 + Npgsql, ASP.NET Core Identity, JWT bearer auth, SignalR, YARP
- **Database:** PostgreSQL 16 — a single instance with one database per service
- **API docs:** OpenAPI + [Scalar](https://scalar.com), aggregated at the gateway (Development only)
- **Containers:** one multi-stage `Dockerfile` for everything (`node` stage builds the SPA, `aspnet` runtime serves it — with `libgssapi-krb5` baked in so Npgsql startup logs stay clean), `docker-compose.yaml` for the whole stack
- **CI-ready:** `scripts/smoke-test.sh` runs 42 end-to-end checks through the gateway

---

## Running it

### Quick start (single device)

```bash
./scripts/install.sh
```

This creates `.env` with freshly generated secrets (JWT key, internal service token, Postgres passwords) on first run, builds the images, starts the stack and waits for `/health`. Open **http://localhost:5000**.

Useful commands:

```bash
docker compose logs -f        # follow logs
docker compose ps             # status
scripts/backup.sh             # pg_dumpall into ./backups/
docker compose down           # stop, keep data
docker compose down -v        # stop and DELETE all data
```

Migrations run automatically on startup (`Database__MigrateOnStartup=true`).

### Developing (services on the host, database in Docker)

**Prerequisites:** .NET 10 SDK, Docker, Node.js 22 (for the frontend), `curl` + `jq` for the smoke test.

```bash
docker compose -f docker-compose.yaml -f docker-compose.dev.yaml up -d db   # Postgres on localhost:5432
for s in AuthService TaskService CalendarService NotesService PomodoroService; do
  dotnet ef database update --project services/$s
done
scripts/run-all.sh            # starts all 6 services, waits for /health (logs in .logs/)
scripts/run-all.sh stop
```

For frontend work with hot reload, run Vite alongside the backend — it proxies `/api` and `/hubs` to the gateway on :5000:

```bash
cd frontend && npm install && npm run dev   # http://localhost:5173
```

The SPA is also built into the gateway image, so `http://localhost:5000` serves it without any Node tooling.

### Verify

```bash
scripts/smoke-test.sh         # 42 end-to-end checks through the gateway, task → calendar sync included
```

`services/ApiGateway/ApiGateway.http` has ready-made requests for Rider/VS Code. In Development, Scalar docs are at `http://localhost:5000/scalar`.

### Configuration

All settings have development defaults; nothing secret needs to be set for a local run. For anything else, copy `.env.example` to `.env` (or run `scripts/install.sh`) and set:

| Variable | Purpose |
|---|---|
| `JWT_KEY` | HMAC key signing access tokens (32+ chars) |
| `INTERNAL_TOKEN` | Shared secret for TaskService → CalendarService calls |
| `POSTGRES_PASSWORD` + `*_DB_PASSWORD` | Postgres superuser and per-service database passwords |
| `GATEWAY_PORT` | Host port the UI/API is published on (default 5000) |

| Service | Container port | Host port (dev profile only) |
|---|---|---|
| PostgreSQL (all databases) | 5432 | 5432 with `docker-compose.dev.yaml` |
| api-gateway | 8080 | 5000 |

---

## API overview

All routes go through the gateway at `http://localhost:5000`. Everything except `/api/auth/register|login|refresh|logout` needs `Authorization: Bearer <token>`, and each user only ever sees their own data. Time zone parameters (`tz`) take IANA ids such as `Asia/Kathmandu` and default to UTC.

<details>
<summary><b>Auth</b>: <code>/api/auth</code></summary>

| Method | Route | |
|---|---|---|
| POST | `/register`, `/login` | Returns `token`, `expiresAt`, `refreshToken`, `user`. Passwords: 8+ chars with upper, lower and a digit (no mandatory symbol). 5 failed logins → 5-minute lockout (423) |
| POST | `/refresh` | Rotates the refresh token |
| POST | `/logout` · `/logout-all` | Revoke one / every refresh token |
| GET / PUT | `/me` | Profile |
| POST | `/change-password` | Also signs out every other session |
</details>

<details>
<summary><b>Tasks</b>: <code>/api/tasks</code></summary>

| Method | Route | |
|---|---|---|
| GET | `/` | Filters: `status`, `priority`, `tag`, `search`, `dueFrom`, `dueTo`, `overdue`, `includeArchived`, `includeCompleted`; `sortBy` (dueDate/priority/createdAt/updatedAt/title), `descending`, `page`, `pageSize` |
| GET | `/{id}` · `/today?tz=` · `/upcoming?days=&tz=` · `/overdue` · `/stats?tz=` · `/tags` | |
| POST · PUT · DELETE | `/` · `/{id}` · `/{id}` | Create (tags, subtasks, recurrence, reminder), replace, delete |
| PATCH | `/{id}/status` · `/{id}/schedule` | Change status · move dates (the reminder moves with them) |
| POST | `/{id}/complete` · `/reopen` · `/archive` · `/unarchive` · `/duplicate` | Completing a recurring task creates the next occurrence |
| POST · PATCH · DELETE | `/{id}/subtasks[/{subTaskId}]` | Checklist items |
</details>

<details>
<summary><b>Calendar</b>: <code>/api/calendar</code></summary>

| Method | Route | |
|---|---|---|
| GET | `/events?from=&to=&includeTasks=` | Occurrences in range (max 366 days), recurring events expanded, synced tasks included |
| GET | `/events/{id}` · `/agenda?days=&tz=` | Event · next N days grouped by local date |
| GET | `/conflicts?from=&to=` | Overlapping timed events |
| GET | `/free-slots?date=&durationMinutes=&dayStart=&dayEnd=&tz=` | Free gaps in the working day (default 09:00 to 17:00) |
| POST · PUT · DELETE | `/events` · `/events/{id}` | Manual events. Synced task entries return 409 (reschedule the task instead) |
</details>

<details>
<summary><b>Notes</b>: <code>/api/notes</code></summary>

| Method | Route | |
|---|---|---|
| GET | `/?view=Active\|Archived\|Trash\|All&search=&tag=&color=&pinned=&taskId=` | Pinned first, then most recent; search is ranked full-text |
| GET | `/{id}` · `/tags` | |
| POST · PUT | `/` · `/{id}` | Title or content required |
| POST | `/{id}/pin` · `/unpin` · `/archive` · `/unarchive` · `/duplicate` · `/restore` | |
| DELETE | `/{id}[?permanent=true]` · `/trash` | Move to trash (deleted for good after 30 days) · empty trash |
</details>

<details>
<summary><b>Pomodoro</b>: <code>/api/pomodoro</code> + hub <code>/hubs/pomodoro</code></summary>

| Method | Route | |
|---|---|---|
| GET · PUT | `/settings` | Focus/break lengths, long break every N, auto-start, daily goal |
| GET | `/current` · `/next` | Running/paused session (204 when idle) · suggested next session |
| POST | `/start` · `/pause` · `/resume` · `/complete` · `/cancel` | One active session per user (409 otherwise) |
| GET · DELETE | `/sessions` · `/sessions/{id}` | History with filters and paging |
| GET | `/stats?tz=` | Today, goal progress, last 7 days, streak, top tasks |

Hub messages (server → client): `TimerUpdated` (session or `null`) and `SessionCompleted`.
</details>

---

## Repo structure

```
productivity_cloud/
├── ProductivitySuite.slnx
├── Dockerfile                  # builds every service; the gateway image also bakes in the SPA
├── docker-compose.yaml         # the whole stack: db + 6 services; docker compose up -d
├── docker-compose.dev.yaml     # dev override: publishes Postgres on localhost:5432
├── docker/postgres/init.sh     # creates the per-service databases and roles
├── .env.example                # secret template (install.sh generates a real .env)
├── frontend/                   # React + TypeScript SPA (Vite)
│   ├── index.html              # pre-paint theme script (saved/OS preference, no flash)
│   └── src/
│       ├── pages/              # Login, Tasks, Calendar (month/week/day + drag), Notes, Pomodoro
│       ├── components/         # Layout (sidebar + theme toggle), TaskEditModal, Markdown, ErrorBoundary
│       ├── api/                # typed client (transparent 401 refresh) + DTO types
│       ├── auth/AuthContext.tsx
│       ├── theme.ts            # light/dark helpers (localStorage `ps.theme`)
│       └── ripple.ts           # Material-style touch ripple for buttons/nav/tabs/calendar chips
├── scripts/
│   ├── install.sh              # one-command install (secrets, build, up, health wait)
│   ├── backup.sh               # pg_dumpall → ./backups/
│   ├── run-all.sh              # run every service locally without Docker
│   └── smoke-test.sh           # 42 end-to-end checks through the gateway
├── shared/BuildingBlocks/      # JWT, service defaults, task event contracts
└── services/
    ├── ApiGateway/             # YARP config in appsettings.json, serves the SPA from wwwroot
    ├── AuthService/            # Identity, TokenService, refresh tokens
    ├── TaskService/            # TaskItemService, OutboxPublisher (HTTP delivery)
    ├── CalendarService/        # EventService, TaskEventHandler, /internal/task-events
    ├── NotesService/           # NoteService, TrashPurger
    └── PomodoroService/        # TimerService, StatsService, SessionCompleter, PomodoroHub
```

---

## Roadmap

1. ~~Scaffold all 6 microservices~~
2. ~~AuthService: registration, login, JWT~~ (plus refresh tokens, profile, lockout)
3. ~~TaskService: full CRUD, own database~~
4. ~~API Gateway~~
5. ~~NotesService~~
6. ~~Event bus wiring between Task → Calendar~~ (now a transactional outbox with HTTP delivery — no broker needed)
7. ~~CalendarService: CRUD + task sync~~
8. ~~PomodoroService: session tracking, live timer via SignalR~~
9. ~~React frontend: auth flow + UI for all four features~~ (served by the gateway)
10. ~~Dockerize everything~~ — single-compose, single-volume, one-command install
11. ~~Harden gateway & fix UI crashes~~ — security headers, JSON 404s, asset caching, global `ErrorBoundary`, fixed Overdue tab (`PagedResult` handling); 42/42 smoke + load/outage checks verified
12. ~~Dark mode~~ — OS-preference detection, manual toggle, persisted, applied before first paint
13. ~~Surface backend capabilities in the UI~~ — task edit modal (subtasks/recurrence/reminders), calendar week/day views with drag-to-reschedule, conflict banner and free slots, markdown note preview with task linking
14. ~~Material polish~~ — self-hosted Roboto, touch ripple on interactive elements
15. Deploy to a real VPS / ECS (same images) — anything that runs Docker works

**Known gaps before real-world exposure:**
- Terminate TLS in front (Caddy, Traefik, nginx, or your cloud LB); the stack speaks plain HTTP.
- No automated unit/integration test projects yet; only `scripts/smoke-test.sh`.
- Reminders are stored but nothing sends notifications.
- Deleting a user doesn't yet remove their data in the other services (needs a `UserDeleted` event).
- Calendar recurrence has no per-occurrence exceptions ("edit just this one").
- `OutboxPublisher` and `SessionCompleter` assume one instance per service. Scaling out needs row locking (`FOR UPDATE SKIP LOCKED`) or leader election.
- The single Postgres instance is a single point of failure — fine for one machine; use managed Postgres or a standby if it matters to you.

---

## Why Microservices for a Productivity App?

This project deliberately over-engineers a "simple" productivity app into a distributed system to practice patterns directly relevant to cloud/DevOps roles: service isolation, independent databases, async event-driven communication and container-based deployment — the same patterns used in production systems at scale, applied to a small, understandable domain. It runs comfortably on one machine, but nothing stops you putting each piece behind a load balancer later.
