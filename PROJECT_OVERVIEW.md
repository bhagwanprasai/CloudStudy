> **Update (2026-12-12):** this file is the original snapshot. Since then: the AWS/Floci SNS+SQS bus was replaced by a transactional outbox with direct HTTP delivery to CalendarService (no broker required), the single-machine Docker Compose stack was consolidated to one Postgres instance, a React SPA now ships and is served by the gateway, and `scripts/install.sh` provides one-command install. See README.md for the current picture.

# Productivity Suite: Project Overview

This document is based on reading every file in the repository (snapshot taken 2026-10-13, at commit `5d4b201`, *"Initial commit: microservices scaffold, working AuthService"*). It covers what the project is for, what the development environment looks like, what exists so far, and the gaps between the plan and the code.

---

## 1. What the project will do

**Productivity Suite** is a full-stack productivity app with four user-facing features:

| Feature | What it does |
|---|---|
| **Tasks** | Task scheduler: create, edit and delete tasks with title, due date, priority and status |
| **Calendar** | Calendar events, with tasks placed on dates automatically |
| **Pomodoro** | Focus timer that tracks sessions and timer state (a live timer may use SignalR) |
| **Notes** | Quick notes: create, edit and delete |

The app is **deliberately over-engineered** as a cloud-native **microservices** system rather than a single monolith. The real goal is to learn, and show, patterns that matter for cloud and DevOps roles:

- **Service isolation:** each feature is its own independently deployable ASP.NET Core Web API.
- **Database per service:** each service owns its own PostgreSQL database, and no service reads another's data directly.
- **API Gateway:** a single entry point that routes frontend requests to the right service.
- **Event-driven communication:** cross-service side effects go through an async event bus. For example, TaskService publishes `TaskCreated` and CalendarService consumes it to put the task on the calendar.
- **Container-based deployment:** Docker images go to ECR, run on ECS and sit behind an ALB. This is the same pipeline used in the author's earlier [Airwriting](https://github.com/bhagwanprasai/Airwriting) project.

AWS services are **emulated locally with [Floci](https://github.com/floci-io/floci)**, so SNS/SQS and ECR/ECS can be used without a real AWS account.

### Target architecture

```
                    ┌────────────────────┐
  React + TS  ───►  │     ApiGateway     │   (sync REST)
  frontend          └─────────┬──────────┘
                              │
     ┌────────────┬───────────┼────────────┬───────────────┐
     ▼            ▼           ▼            ▼               ▼
 AuthService  TaskService  CalendarSvc  NotesService  PomodoroService
     │            │           ▲            │               │
  Postgres     Postgres       │         Postgres        Postgres
                  │           │
                  └── TaskCreated ──► SNS/SQS (Floci) ──┘   (async events)
```

---

## 2. Development environment

### Toolchain

| Component | Details |
|---|---|
| OS / shell | Linux (CachyOS), fish shell |
| .NET SDK | **10.0.112** installed; every project targets `net10.0` |
| IDE | **JetBrains Rider 2026.2** (`.idea/.idea.ProductivitySuite/`; `.idea/` is git-ignored) |
| Solution format | New XML **`.slnx`** format: `ProductivitySuite.slnx` groups all 6 projects under a `/services/` folder |
| Database | PostgreSQL 16 in Docker (only AuthService so far) |
| ORM | Entity Framework Core 10 + Npgsql provider |
| API docs | Built-in OpenAPI (`Microsoft.AspNetCore.OpenApi`) + **Scalar** UI (`Scalar.AspNetCore` 2.17.3) |
| AI tooling | Claude Code (`.claude/settings.local.json` runs Rider's quality-check hook after every edit) and Codex (`.codex/config.toml` points at Rider's MCP server on `127.0.0.1:64482`) |

### Repository-wide config

- **`Directory.Build.props`** sets `AllowMissingPrunePackageData=true` for every project. This works around a .NET 10 SDK package-pruning warning or error.
- **`.gitignore`** covers .NET build output, Rider/VS Code files, OS junk, secrets (`appsettings.Development.json`, `.env`, `*.pfx`), future frontend artifacts (`node_modules/`, `dist/`), local DBs and logs.

### Service ports (from `Properties/launchSettings.json`)

| Service | `http` profile | `https` profile |
|---|---|---|
| AuthService | `http://localhost:5001` | `https://localhost:7020` + `:5001` |
| TaskService | `http://localhost:5002` | `https://localhost:7184` + `:5207` |
| CalendarService | `http://localhost:5003` | `https://localhost:7241` + `:5039` |
| NotesService | `http://localhost:5004` | `https://localhost:7293` + `:5087` |
| PomodoroService | `http://localhost:5005` | `https://localhost:7057` + `:5190` |
| ApiGateway | `http://localhost:5189` | `https://localhost:7145` + `:5189` |

Every profile sets `ASPNETCORE_ENVIRONMENT=Development` and `launchBrowser=false`.

### Running locally

```bash
# 1. Start AuthService's Postgres (compose file lives inside the service folder)
cd services/AuthService
docker compose up -d authservice-db

# 2. Apply EF Core migrations (needs the dotnet-ef tool)
dotnet ef database update

# 3. Run a service
dotnet run --launch-profile http        # AuthService on :5001
# Scalar UI (Development only): http://localhost:5001/scalar
```

---

## 3. What exists today (updated 2026-10-13)

The whole backend is now built: all six services, the shared `BuildingBlocks` library, the SNS/SQS event bus, Dockerfiles and a root `docker-compose.yaml`. The **README** is the up-to-date reference for the architecture, how to run it and every endpoint.

Verified end to end, both with `dotnet run` and fully containerized:
- `scripts/smoke-test.sh` passes all 42 checks through the gateway (auth and refresh-token rotation, tasks, task → calendar sync over Floci SNS/SQS, calendar recurrence, conflicts and free slots, notes full-text search and trash, the Pomodoro timer, and per-user isolation).
- A real SignalR client over WebSockets through the gateway received `TimerUpdated` and `SessionCompleted` when the server auto-completed a session.

## 4. Status of the gaps listed in the first version of this document

| Earlier observation | Status |
|---|---|
| JWTs issued but never validated | Fixed: every service and the gateway validate them (`BuildingBlocks.Auth`); AuthService uses `AddIdentityCore`, so there is no cookie default |
| Dev secrets committed | **Still open:** placeholders in `appsettings.json`; compose reads `JWT_KEY` from the environment |
| README paths wrong | Fixed: one root `docker-compose.yaml` |
| `.http` files were template leftovers | Fixed: `services/ApiGateway/ApiGateway.http` + `services/TaskService/TaskService.http` |
| `http`/`https` launch profiles used different ports | Fixed: ports 5000 to 5005 everywhere |
| Mixed package versions | Centralised in `BuildingBlocks` (OpenApi 10.0.11 is the latest 10.0.x of that package) |
| No tests | Partly addressed: end-to-end smoke test script; unit/integration test projects still to do |

Remaining known gaps are listed under "Known gaps before production" in the README.
