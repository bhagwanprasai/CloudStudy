# Adding a module

Modules are optional microservices that plug into the core platform (Auth, Gateway,
Tasks, Calendar, Notes, Pomodoro). Each module is independently deployable, owns its
database, and — for things that belong on a calendar — mirrors entries into
CalendarService through the outbox pattern. StudyService and WorkoutService are the
worked examples; this guide is the checklist used to build them.

```bash
scripts/new-module.sh Reading 5008   # PascalCase name + a free host port
```

## 1. Backend service (`services/<Name>Service/`)

The scaffold copies WorkoutService's boilerplate: `Program.cs` (service defaults,
Postgres, JWT), the generic outbox publisher, and an outbox-only `DbContext`.

- **Models** in `Models/` — owned per user via the JWT `sub` claim (`UserId` string,
  no cross-service FKs). Enums serialize as strings (`HasConversion<string>()`).
- **DbContext** in `Data/` — implement `IOutboxDbContext`, call
  `OutboxModel.Configure(modelBuilder)`, index by `{ UserId, ... }`.
- **Service** in `Services/<Name>TrackerService.cs` (avoid naming the class exactly
  like the project — it collides with the root namespace).
- **Controller** in `Controllers/` with `[Route("api/<name>")]` and `[Authorize]`;
  get the user via `User.GetUserId()` (BuildingBlocks.Auth).
- **Migration:** `dotnet ef migrations add InitialCreate --project services/<Name>Service`
  (if `dotnet ef` wants .NET 10 on a .NET 11 host: `DOTNET_ROLL_FORWARD=LatestMajor dotnet ef ...`).
- **Calendar mirroring (optional but recommended for scheduled things):** in the same
  transaction as your change, add an `OutboxMessage` whose payload is a
  `BuildingBlocks.Contracts.CalendarSyncPayload` (`SourceKind` = your module name,
  e.g. `"Study"`, `"Workout"`), type = `CalendarEventTypes.Scheduled/Updated/Completed/Cancelled`.
  The shared `OutboxPublisher<TContext>` delivers at-least-once to
  CalendarService's `/internal/calendar-events`; the receiver is idempotent and
  order-tolerant. Mirrored entries are read-only in the calendar (409) — editing
  happens in the owning module. Add your kind to CalendarService's `EventSource` enum.
- **appsettings.json** — connection string (`<name>service_db`), `Peers:Calendar:BaseUrl`,
  `Internal:Token`. Program.cs registers the `outbox-calendar` HttpClient with the token header.

## 2. Database provisioning

- `docker/postgres/init.sh`: add the user + database (note: this runs only on an
  empty volume — for an existing deployment, create them manually, e.g.
  `CREATE USER <name>service WITH PASSWORD '...'; CREATE DATABASE <name>service_db OWNER <name>service;`).
- `docker-compose.yaml` db environment + `.env.example`: `<NAME>_DB_PASSWORD`.

## 3. Gateway

In `services/ApiGateway/appsettings.json`:

- Route `/api/<name>/{**catch-all}` (AuthorizationPolicy `default`) → cluster `<name>`.
- Matching `/openapi/<name>.json` route with the `PathSet` transform.
- Cluster destination: `http://localhost:<port>` for host dev; compose overrides it.
- Add `"<name>"` to `Health.OptionalClusters` so a stopped profile reports
  `Disabled` instead of degrading `/health`.
- Register the Scalar document in `services/ApiGateway/Program.cs`.

## 4. Compose profile (deployment-level on/off)

Add the service to `docker-compose.yaml` with `profiles: ["<pack>"]` (study →
`study`, fitness → `fitness`), its connection string, peer URLs, and
`depends_on` db healthy. Core services stay profile-less.

## 5. Frontend

- Page in `frontend/src/pages/<Name>Page.tsx` using the shared `api<T>()` client.
- DTO types in `frontend/src/api/types.ts`.
- One entry in `frontend/src/modules/registry.tsx` with `service: '<cluster id>'` —
  routes and nav derive from the registry, and the nav entry hides automatically
  when the gateway reports the cluster not Healthy.

## 6. Housekeeping

- `ProductivitySuite.slnx`, `scripts/run-all.sh` SERVICES list.
- Smoke checks in `scripts/smoke-test.sh` guarded by the cluster being Healthy
  (copy the Study/Workout blocks).
- README service table + repo structure.

## Conventions worth copying

- One Postgres instance, one database + role per service; migrations run on startup
  in compose (`Database__MigrateOnStartup=true`).
- Service-to-service calls use the shared `X-Internal-Token` header
  (`InternalTokenAuth` in BuildingBlocks) and are best-effort or outbox-backed —
  never let a peer outage block the user's own write.
- Per-user isolation everywhere: every query filters by the JWT `sub`.
