# Productivity Suite — Self-Hosted, One Command

A full-stack productivity app (calendar, task scheduler, Pomodoro timer, quick notes) that runs entirely on your own machine. One Docker Compose file, one command, one port — or run the pieces by hand while developing.

The React UI covers the full backend surface: a task editor modal (subtasks, recurrence, reminders, tags), month/week/day calendar views with drag-to-reschedule, conflicts and free slots, markdown notes with preview and task linking, and the live Pomodoro timer — in light or dark mode (follows your OS preference, toggle persisted, no flash on load).

Built as a microservices system to mirror real-world distributed architecture patterns, while still being trivially self-hostable on a laptop, a NUC, or a small VPS.

## Quick start

**Prerequisite:** [Docker](https://docs.docker.com/get-docker/) with the compose plugin. That's it — the .NET SDK is only needed for development.

```bash
./scripts/install.sh   # generates secrets into .env (first run), builds, starts, waits for health
```

Then open **http://localhost:5000** — you're straight in: single-deployment mode is on by default
(`SINGLE_USER=true`), so there's no login screen and you're signed in as the seeded local user.
Set `SINGLE_USER=false` in `.env` for multi-user deployments with real register/login accounts.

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
| **AuthService** | 5001 | Register, login (with lockout), JWT access tokens, rotating refresh tokens, logout / logout-all, profile, change password, and single-user session issuance (`POST /api/auth/single-user-session`, only when `SINGLE_USER=true`). Passwords need 8+ chars with upper, lower and a digit — no mandatory symbol |
| **TaskService** | 5002 | Tasks with priority, status, start/due dates, recurrence, reminders, subtasks, tags, archive, and **routine templates** that materialize one task per scheduled weekday (Notion-style dailies with streaks); filtering, sorting, paging, today/upcoming/overdue views, stats. Publishes task events |
| **CalendarService** | 5003 | Calendar events with recurrence, range/agenda views, conflict detection, free-slot finder. **Mirrors scheduled tasks automatically** from TaskService events |
| **NotesService** | 5004 | Markdown notes with colours, tags, pinning, archive, trash (30-day auto purge), Postgres full-text search, optional task link |
| **PomodoroService** | 5005 | Server-side timer (start/pause/resume/complete/cancel), per-user settings, focus → short/long break cycle, auto-completion and auto-start, stats and streaks, **SignalR** live updates across devices |
| **StudyService** *(optional, `--profile study`)* | 5006 | Subjects, spaced-repetition review cards (SM-2-lite: Again/Good/Easy), study session log. Due reviews become TaskService tasks and mirror onto the calendar |
| **WorkoutService** *(optional, `--profile fitness`)* | 5007 | Exercise library, workout templates and scheduled sessions with set logging, stats/streaks. Scheduled workouts mirror onto the calendar |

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

- **Tasks** (`/tasks`): All / Today / Upcoming / Overdue / Done / Routines tabs and a full composer at the top — due date with separate start/end times (or all-day), priority, duration, recurrence (daily–yearly with interval + end date) or Routine weekday schedule, reminder offsets, tags, and subtasks/checklist in one form with inline validation. Click any task row (or ✎) to edit it in the full modal — title, description, priority, status, dates, tags, reminder, recurrence, subtasks, linked notes. Duplicate, delete confirmation, 🔗/🔔/🔁/↻ badges; completing a recurring task toasts about the next auto-created occurrence.
- **Calendar** (`/calendar`): Month, week and day views. Week/day use an hour grid with overlap-aware layout and an all-day strip; month is droppable too. Drag a manual event to reschedule it (synced task entries and recurring series prompt you to edit the source instead). Today/prev/next navigation, a conflict banner from `/conflicts`, and a free-slot panel in day view that prefills the event form.
- **Notes** (`/notes`): Active / Archived / Trash views, search, colours, tags, pin/unpin, archive, restore, permanent delete. Write/Preview toggle renders markdown (`marked` + DOMPurify sanitisation). Notes can link to an open task (dropdown in the editor); linked notes show in the task editor and open via deep link `/notes?note=<id>`.
- **Pomodoro** (`/pomodoro`): Timer ring with start/pause/resume/complete/cancel, per-user settings, stats, daily-goal progress, 7-day chart and streaks; live updates over SignalR across devices.
- **Routines** (Tasks → Routines tab): routines are created from the task composer itself (tick **Routine**, pick weekdays — no separate form). Each scheduled day materializes a normal task in the template's time zone, with the ↻ Routine badge in lists; instances show in Today and on the Calendar, skip today with ⏭, pause/delete templates from the Routines tab. The tab separates routine templates + their instances from everyday tasks, with streaks and 30-day completion per routine.
- **Study** (`/study`, study profile): subjects, spaced-repetition cards due today (grade Again/Good/Easy to reschedule), upcoming reviews, and a session log. Each card's next review exists as a task and a calendar block.
- **Workout** (`/workout`, fitness profile): exercise library, templates (schedule one onto your calendar in a click), planned sessions with per-set reps/weight logging, completion history, stats and week streaks.
- **Home** (`/`): today's dashboard — greeting + day summary, today's calendar schedule, due/overdue tasks (complete them inline), focus today vs goal with a 7-day chart, study reviews due and next workout (when those profiles are on), and recent notes. It's the default landing page after login. A **Tomorrow** section previews tomorrow's calendar, tasks, reviews, workouts, and scheduled routines. The **weather** card (Open-Meteo, no API key; IP-based location by default, 📍 button for precise geolocation) shows current conditions plus tomorrow's outlook — it needs internet and hides itself offline.
- **Theme & polish:** Light/dark via CSS custom properties — OS preference on first visit, manual sidebar toggle persisted to `localStorage` (`ps.theme`), applied before first paint by an inline script in `index.html` (no flash). Self-hosted Roboto (400/500/700 via `@fontsource/roboto`, no external requests) and a Material-style touch ripple on buttons, nav items, tabs and calendar chips (`frontend/src/ripple.ts`). A global `ErrorBoundary` shows a recovery screen instead of a blank page if rendering ever throws.

### Optional modules (deployment profiles)

Study and Workout are deploy-time opt-ins, not core: they don't run (or appear in the
nav) unless their compose profile is enabled. The gateway reports them as `Disabled`
in `/health`, so the core stack stays Healthy either way.

```bash
docker compose --profile study up -d          # core + study pack
docker compose --profile fitness up -d        # core + workout module
docker compose --profile study --profile fitness up -d   # both
```

> **Existing volume?** `docker/postgres/init.sh` only runs on an empty volume. When
> enabling a profile on a deployment that already has data, create its database once:
> `docker compose exec db psql -U postgres -c "CREATE USER studyservice WITH PASSWORD '<pw>'; CREATE DATABASE studyservice_db OWNER studyservice;"`
> (same pattern for `workoutservice`). Migrations then run on service startup as usual.

Modules mirror scheduled items onto the main calendar through CalendarService's
generic `/internal/calendar-events` endpoint (same outbox guarantees as tasks):
study reviews show as 🎓 blocks, workouts as 🏋 blocks, read-only in the calendar —
edit them in their own module. Adding your own module is a checklist, not surgery:
`scripts/new-module.sh <Name> <port>` scaffolds the service, and
[`docs/ADDING_A_MODULE.md`](docs/ADDING_A_MODULE.md) walks through DB, gateway,
compose-profile, and frontend-registry wiring.

---

## Tech Stack

- **Frontend:** React 18 + TypeScript, Vite, React Router 7, SignalR client, `marked` + DOMPurify (markdown notes), self-hosted Roboto via `@fontsource/roboto`; light/dark themes with CSS custom properties
- **Backend:** ASP.NET Core (.NET 10), EF Core 10 + Npgsql, ASP.NET Core Identity, JWT bearer auth, SignalR, YARP
- **Database:** PostgreSQL 16 — a single instance with one database per service
- **API docs:** OpenAPI + [Scalar](https://scalar.com), aggregated at the gateway (Development only)
- **Containers:** one multi-stage `Dockerfile` for everything (`node` stage builds the SPA, `aspnet` runtime serves it — with `libgssapi-krb5` baked in so Npgsql startup logs stay clean), `docker-compose.yaml` for the whole stack
- **CI-ready:** `scripts/smoke-test.sh` runs 63 end-to-end checks through the gateway (core + routines/modules/ICS when those profiles are Healthy)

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
for s in AuthService TaskService CalendarService NotesService PomodoroService StudyService WorkoutService; do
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
scripts/smoke-test.sh         # 63 end-to-end checks through the gateway (core + routines/modules when up), task → calendar sync included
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
| `SINGLE_USER` | `true` (default): skip the login screen, seed and sign in as a local user. `false`: multi-user register/login |
| `GOOGLE_CLIENT_ID` / `GOOGLE_CLIENT_SECRET`, `MICROSOFT_CLIENT_ID` / `MICROSOFT_CLIENT_SECRET` | OAuth app credentials for calendar connections (Calendar → 🔗 Connections). Redirect URI to register: `https://<your-host>/api/calendar/connections/<google|microsoft>/callback`. Leave empty to disable that provider; CalDAV needs no credentials |

| Service | Container port | Host port (dev profile only) |
|---|---|---|
| PostgreSQL (all databases) | 5432 | 5432 with `docker-compose.dev.yaml` |
| api-gateway | 8080 | 5000 |

---

## API overview

All routes go through the gateway at `http://localhost:5000`. Everything except `/api/auth/register|login|refresh|logout|single-user-session` needs `Authorization: Bearer <token>`, and each user only ever sees their own data. Time zone parameters (`tz`) take IANA ids such as `Asia/Kathmandu` and default to UTC.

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
│       ├── modules/registry.tsx # module routes/nav (health-gated for optional modules)
│       ├── pages/              # Login, Tasks (+routines), Calendar, Notes, Pomodoro, Study, Workout
│       ├── components/         # Layout (sidebar + theme toggle), TaskEditModal, Markdown, ErrorBoundary
│       ├── api/                # typed client (transparent 401 refresh) + DTO types
│       ├── auth/AuthContext.tsx
│       ├── theme.ts            # light/dark helpers (localStorage `ps.theme`)
│       └── ripple.ts           # Material-style touch ripple for buttons/nav/tabs/calendar chips
├── scripts/
│   ├── install.sh              # one-command install (secrets, build, up, health wait)
│   ├── backup.sh               # pg_dumpall → ./backups/
│   ├── run-all.sh              # run every service locally without Docker
│   ├── new-module.sh          # scaffold a new optional module service
│   └── smoke-test.sh           # end-to-end checks through the gateway (63 with modules up)
├── docs/ADDING_A_MODULE.md     # how to add your own module (checklist + conventions)
├── shared/BuildingBlocks/      # JWT, service defaults, task/calendar event contracts, generic outbox
└── services/
    ├── ApiGateway/             # YARP config in appsettings.json, serves the SPA from wwwroot
    ├── AuthService/            # Identity, TokenService, refresh tokens
    ├── TaskService/            # TaskItemService, OutboxPublisher (HTTP delivery)
    ├── CalendarService/        # EventService, TaskEventHandler, /internal/task-events
    ├── NotesService/           # NoteService, TrashPurger
    ├── PomodoroService/        # TimerService, StatsService, SessionCompleter, PomodoroHub
    ├── StudyService/           # subjects, SM-2-lite review cards, session log (profile: study)
    └── WorkoutService/         # exercises, templates, sessions + set logs (profile: fitness)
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
15. ~~Daily routines~~ — Notion-style templates in TaskService materializing per-weekday tasks (idempotent, skip-safe, streaks)
16. ~~Foundation generalization + module packs~~ — generic calendar mirroring (`/internal/calendar-events`), shared outbox publisher, frontend module registry, compose profiles (`study`, `fitness`), optional-cluster health
17. ~~Study pack~~ — subjects, Pomodoro-era session log, spaced-repetition cards → tasks + calendar blocks
18. ~~Workout module + scaffold~~ — WorkoutService as the reference module, `scripts/new-module.sh`, `docs/ADDING_A_MODULE.md`
19. ~~Interactive calendar + dark-mode fixes~~ — clickable days/hours with a selected-day agenda, equal-height month cells, weekday headers in week/day views, full dark-theme coverage (sidebar included), workout set-log 500 fixed
20. ~~Single-deployment mode~~ — `SINGLE_USER=true` default: seeded local user, no login screen, self-healing sessions (`SINGLE_USER=false` for multi-user)
21. ~~Unified task composer~~ — one form for plain tasks, recurring tasks, and routines (weekday schedule inline); clickable/editable task rows; Routines tab differentiates templates + instances from normal tasks
22. ~~Home dashboard~~ — today summary (schedule, due/overdue, focus vs goal), tomorrow preview (tasks/calendar/reviews/workouts/routines), study + workout cards, recent notes, and weather (Open-Meteo, no API key)
23. ~~Design foundation + analytics + gamification~~ (Phase 1) — Inter/Newsreader type system, motion utilities, analytics series endpoints, custom SVG charts, weighted Productivity Score with S–F grades, Insights page, daily quote, XP/levels/badges
24. ~~De-formed editors + shell~~ (Phase B) — grouped sidebar + mobile bottom nav, smart composer (`tomorrow 9am #work !high` → chips), inline title editing, Ctrl/Cmd+K command palette
25. ~~Gamification surfaces~~ (Phase C) — level/XP curve, 8 badges with progress, estimated score-history sparkline on Insights
26. ~~Interop & install~~ (Phase D/E-lite) — PWA manifest (installable), browser-notification task reminders, iCalendar export (`/api/calendar/export.ics`, ⬇ .ics in the calendar)
27. ~~Calendar connections~~ — Google + Microsoft OAuth two-way sync (tokens encrypted at rest, periodic + manual sync, manual events push), CalDAV (any server, e.g. Radicale), public ICS subscription feed (`/feed/{token}.ics`), and .ics import with UID dedupe — see the Connections panel in Calendar
28. Local-AI module (next — see below)
29. Deploy to a real VPS / ECS (same images) — anything that runs Docker works

### Next up (things to do)

- **Local-AI module (`--profile ai`)**: an `AiService` facade speaking the OpenAI-compatible chat API, so the endpoint is bring-your-own — bundled Ollama sidecar (tiny default model, e.g. `qwen2.5:3b`, pulled into a volume on first run) or any local/cloud endpoint via `AI_BASE_URL`/`AI_API_KEY` + per-task model env vars (`AI_MODEL_DEFAULT`, `AI_MODEL_STRUCTURED`, …). First features, all draft-and-confirm: note summarize + extract action items → tasks, Feynman gap-check after Pomodoro sessions, quiz/flashcard generation from notes; embeddings-based semantic grading later. AI-off must degrade gracefully (buttons disabled, nothing breaks).
- **IntegrationsService** (`--profile integrations`): provider registry + per-user subscriptions, HMAC-signed outgoing webhooks with retry/delivery log, and notification channels (ntfy/Telegram/email/push) once a channel is chosen. Browser-notification reminders already ship on the Home page.
- **Import/export**: CSV/ICS task import, Anki flashcards, notes as Markdown zip.
- **OIDC login** for multi-user deployments (Authelia/Authentik/Google) and Web Push for notifications when the app is closed.
- **Flashcard decks in StudyService**: persisted decks/quiz history on top of today's review cards.
- **Unit/integration test projects** (xUnit per service) beyond the smoke script; CI wiring.
- **Reminder delivery**: reminders are stored today — send them (browser notifications first, then email/webhook).
- **Calendar per-occurrence exceptions** for recurring events ("edit just this one").
- **User-deletion cascade** (`UserDeleted` event) so other services drop a deleted user's data.
- **Horizontal scaling**: outbox/session-completer leader election or row locking before running >1 replica.

**Known gaps before real-world exposure:**
- Terminate TLS in front (Caddy, Traefik, nginx, or your cloud LB); the stack speaks plain HTTP.
- `SINGLE_USER=true` (the default) means no authentication at the door: anyone who can reach the instance is the local user. Keep it on a trusted network, or set `SINGLE_USER=false` for real accounts.
- No automated unit/integration test projects yet; only `scripts/smoke-test.sh`.
- Reminders are stored but nothing sends notifications.
- Deleting a user doesn't yet remove their data in the other services (needs a `UserDeleted` event).
- Calendar recurrence has no per-occurrence exceptions ("edit just this one").
- `OutboxPublisher` and `SessionCompleter` assume one instance per service. Scaling out needs row locking (`FOR UPDATE SKIP LOCKED`) or leader election.
- The single Postgres instance is a single point of failure — fine for one machine; use managed Postgres or a standby if it matters to you.

---

## Why Microservices for a Productivity App?

This project deliberately over-engineers a "simple" productivity app into a distributed system to practice patterns directly relevant to cloud/DevOps roles: service isolation, independent databases, async event-driven communication and container-based deployment — the same patterns used in production systems at scale, applied to a small, understandable domain. It runs comfortably on one machine, but nothing stops you putting each piece behind a load balancer later.
