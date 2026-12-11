# Productivity Suite — Cloud-Native Microservices

A full-stack productivity application (calendar, task scheduler, Pomodoro timer, quick notes) built as a **cloud-native microservices system**, designed to mirror real-world distributed architecture patterns rather than a single monolithic app.

This project is being built incrementally and documented as part of an active learning process in ASP.NET Core, distributed systems, and AWS deployment patterns (via [Floci](https://github.com/floci-io/floci), a local AWS emulator).

---

## Architecture

Each feature is an independently deployable ASP.NET Core Web API microservice, with its own database — no service reaches into another's data directly.

```
                         ┌─────────────────────────────────────────┐
  React frontend ──────► │ ApiGateway (YARP)  :5000                │  JWT check, CORS, rate limits,
  (planned)              │ /api/* routes · /hubs/* WebSockets      │  correlation ids, health, docs
                         └──┬──────────┬──────────┬────────┬──────┬┘
                            ▼          ▼          ▼        ▼      ▼
                          Auth       Tasks    Calendar   Notes  Pomodoro ── SignalR live timer
                           │          │  ▲       ▲  │       │      │
                        Postgres  Postgres│      │ Postgres Postgres Postgres
                                      │   │      │
                              outbox ─┘   └ SNS ─┴ SQS  (Floci: task-events → calendar-task-events)
```

| Service | Port | Responsibility |
|---|---|---|
| **ApiGateway** | 5000 | Single entry point (YARP reverse proxy): routing, edge JWT validation, CORS, rate limiting, aggregated `/health`, one Scalar page for every API |
| **AuthService** | 5001 | Register, login (with lockout), JWT access tokens, rotating refresh tokens, logout / logout-all, profile, change password |
| **TaskService** | 5002 | Tasks with priority, status, start/due dates, recurrence, reminders, subtasks, tags, archive; filtering, sorting, paging, today/upcoming/overdue views, stats. Publishes task events |
| **CalendarService** | 5003 | Calendar events with recurrence, range/agenda views, conflict detection, free-slot finder. **Mirrors scheduled tasks automatically** from TaskService events |
| **NotesService** | 5004 | Markdown notes with colours, tags, pinning, archive, trash (30-day auto purge), Postgres full-text search, optional task link |
| **PomodoroService** | 5005 | Server-side timer (start/pause/resume/complete/cancel), per-user settings, focus → short/long break cycle, auto-completion and auto-start, stats and streaks, **SignalR** live updates across devices |

Shared code lives in `shared/BuildingBlocks` (JWT validation, service defaults, AWS messaging setup, event contracts).

### Communication

- **Synchronous:** the frontend calls REST endpoints through the gateway.
- **Asynchronous:** TaskService writes events (`TaskCreated`, `TaskUpdated`, `TaskRescheduled`, `TaskCompleted`, `TaskDeleted`) to an **outbox table** in the same transaction as the change. A background publisher sends them to the `task-events` **SNS** topic. CalendarService consumes them from its **SQS** queue (with a dead-letter queue after 5 failures) and places, moves or hides the task on the calendar.
  - Delivery is at-least-once, and the consumer is idempotent and tolerates messages arriving out of order: each entry stores the timestamp of the last event applied, and older events are ignored.
  - If Floci is down, events wait in the outbox and are delivered once it comes back.

### Auth flow

AuthService issues HS256 JWTs (`sub` = user id) valid for 60 minutes, plus a 14-day refresh token.
- **Refresh tokens:** stored only as SHA-256 hashes and rotated on every use. Presenting a token that was already rotated revokes all of that user's sessions.
- **Validation:** every service, and the gateway, validates JWTs with the same key, issuer and audience.
- **SignalR:** the client passes the token as `?access_token=` (`/hubs/pomodoro`).

---

## Tech Stack

- **Backend:** ASP.NET Core (.NET 10), EF Core 10 + Npgsql, ASP.NET Core Identity, JWT bearer auth, SignalR, YARP
- **Database:** PostgreSQL 16, one per service
- **Messaging:** AWS SNS + SQS (AWS SDK v4), emulated locally with [Floci](https://github.com/floci-io/floci)
- **API docs:** OpenAPI + [Scalar](https://scalar.com), aggregated at the gateway
- **Containers:** one multi-stage `Dockerfile` for all services, `docker-compose.yaml` for the whole stack
- **Frontend:** React + TypeScript (planned)

---

## Running it

**Prerequisites:** .NET 10 SDK, Docker, and `curl` + `jq` for the smoke test.

### Option A: everything in Docker

```bash
docker compose --profile apps up -d --build
# Gateway:  http://localhost:5000      Docs: http://localhost:5000/scalar
```

Migrations run automatically on startup (`Database__MigrateOnStartup=true`).

### Option B: infrastructure in Docker, services with `dotnet run` (best for debugging in Rider)

```bash
docker compose up -d          # 5 Postgres databases + Floci
for s in AuthService TaskService CalendarService NotesService PomodoroService; do
  dotnet ef database update --project services/$s
done
scripts/run-all.sh            # starts all 6 services, waits for /health (logs in .logs/)
scripts/run-all.sh stop
```

### Verify

```bash
scripts/smoke-test.sh         # 42 end-to-end checks through the gateway, task → calendar sync included
```

`services/ApiGateway/ApiGateway.http` has ready-made requests for Rider/VS Code.

| Container | Host port |
|---|---|
| authservice-db / taskservice-db / calendarservice-db / notesservice-db / pomodoroservice-db | 5432 / 5433 / 5434 / 5435 / 5436 |
| floci (SNS/SQS) | 4566 (conflicts with another Floci on the same port, so stop that one first) |
| api-gateway (apps profile) | 5000 |

---

## API overview

All routes go through the gateway at `http://localhost:5000`. Everything except `/api/auth/register|login|refresh|logout` needs `Authorization: Bearer <token>`, and each user only ever sees their own data. Time zone parameters (`tz`) take IANA ids such as `Asia/Kathmandu` and default to UTC.

<details>
<summary><b>Auth</b>: <code>/api/auth</code></summary>

| Method | Route | |
|---|---|---|
| POST | `/register`, `/login` | Returns `token`, `expiresAt`, `refreshToken`, `user`. 5 failed logins → 5-minute lockout (423) |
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
├── Dockerfile                  # builds any service: --build-arg SERVICE=TaskService
├── docker-compose.yaml         # DBs + Floci; --profile apps adds every service
├── scripts/
│   ├── run-all.sh              # run every service locally
│   └── smoke-test.sh           # end-to-end checks through the gateway
├── shared/BuildingBlocks/      # JWT, service defaults, AWS messaging, event contracts
└── services/
    ├── ApiGateway/             # YARP config in appsettings.json
    ├── AuthService/            # Identity, TokenService, refresh tokens
    ├── TaskService/            # TaskItemService, OutboxPublisher
    ├── CalendarService/        # EventService, TaskEventConsumer/Handler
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
6. ~~Event bus wiring (Floci SNS/SQS) between Task → Calendar~~
7. ~~CalendarService: CRUD + event-driven task sync~~
8. ~~PomodoroService: session tracking, live timer via SignalR~~
9. React frontend: auth flow + UI for all four features
10. ~~Dockerize all services~~
11. Deploy via ECR → ECS → ALB pattern (same pipeline used in [Airwriting](https://github.com/bhagwanprasai/Airwriting))

**Known gaps before production:**
- Secrets (DB passwords, `Jwt:Key`) are dev placeholders in `appsettings.json`. Move them to user-secrets locally and to Secrets Manager or env vars on ECS.
- No automated unit or integration test projects yet; only `scripts/smoke-test.sh`.
- Reminders are stored but nothing sends notifications.
- Deleting a user doesn't yet remove their data in the other services (needs a `UserDeleted` event).
- Calendar recurrence has no per-occurrence exceptions ("edit just this one").
- `OutboxPublisher` and `SessionCompleter` assume one instance per service. Scaling out needs row locking (`FOR UPDATE SKIP LOCKED`) or leader election.

---

## Why Microservices for a Productivity App?

This project intentionally over-engineers a "simple" productivity app into a distributed system to practice patterns directly relevant to cloud/DevOps roles: service isolation, independent databases, async event-driven communication, and container-based deployment — the same patterns used in production systems at scale, just applied to a smaller, understandable domain.
