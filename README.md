# Productivity Suite — Cloud-Native Microservices
 
A full-stack productivity application (calendar, task scheduler, Pomodoro timer, quick notes) built as a **cloud-native microservices system**, designed to mirror real-world distributed architecture patterns rather than a single monolithic app.
 
This project is being built incrementally and documented as part of an active learning process in ASP.NET Core, distributed systems, and AWS deployment patterns (via [Floci](https://github.com/floci-io/floci), a local AWS emulator).
 
---
 
## Architecture
 
Each feature is an independently deployable ASP.NET Core Web API microservice, with its own database — no service reaches into another's data directly.
 
| Service | Responsibility | Status |
|---|---|---|
| **AuthService** | User registration, login, JWT issuing | ✅ Working — register/login tested and confirmed |
| **TaskService** | Task CRUD (title, due date, priority, status) | 🔲 Scaffolded, not built |
| **CalendarService** | Calendar events, task-to-date linking | 🔲 Scaffolded, not built |
| **NotesService** | Quick notes CRUD | 🔲 Scaffolded, not built |
| **PomodoroService** | Focus session tracking, timer state | 🔲 Scaffolded, not built |
| **ApiGateway** | Routes frontend requests to the correct service | 🔲 Scaffolded, no routing logic yet |
 
**Communication pattern (planned):**
- **Synchronous** (REST) for direct frontend → service requests via the API Gateway
- **Asynchronous** (event bus, emulated via Floci's SNS/SQS) for cross-service side effects — e.g. TaskService publishes `TaskCreated`, CalendarService consumes it to auto-place the task on the calendar
---
 
## Tech Stack
 
- **Backend:** ASP.NET Core Web API (.NET 10), Entity Framework Core, ASP.NET Identity, JWT auth
- **Database:** PostgreSQL (one instance per service, containerized)
- **Frontend:** React + TypeScript (planned, not yet started)
- **Infrastructure emulation:** [Floci](https://github.com/floci-io/floci) for local AWS services (SNS/SQS for events, ECR/ECS for eventual container deployment)
- **Containerization:** Docker (Postgres containers running now; app containerization planned for deployment phase)
---
 
## Current Status
 
**Working today:**
- All 6 services scaffolded as independent ASP.NET Core Web API projects in a single `.slnx` solution
- AuthService fully functional: user registration with hashed passwords (via ASP.NET Identity), login, JWT token issuing — verified via direct API testing
- PostgreSQL running in Docker for AuthService, with EF Core migrations applied
**In progress:**
- Verifying OpenAPI/Scalar documentation generation for AuthService
---
 
## Roadmap
 
1. ~~Scaffold all 6 microservices~~
2. ~~AuthService: registration, login, JWT~~
3. TaskService: full CRUD, own database
4. API Gateway: route requests to Auth/Task services
5. NotesService: full CRUD
6. Event bus wiring (Floci SNS/SQS) between Task → Calendar
7. CalendarService: CRUD + event-driven task sync
8. PomodoroService: session tracking, live timer (possibly via SignalR)
9. React frontend: auth flow + UI for all four features
10. Dockerize all services
11. Deploy via ECR → ECS → ALB pattern (same pipeline used in [Airwriting](https://github.com/bhagwanprasai/Airwriting))
---
 
## Local Development
 
**Prerequisites:** .NET 10 SDK, Docker
 
```bash
# Start AuthService's database
docker compose up -d authservice-db
 
# Apply migrations
cd services/AuthService
dotnet ef database update
 
# Run all services (or individually via Rider run configs)
dotnet build
```
 
Repo structure:
```
productivity_cloud/
├── ProductivitySuite.slnx
├── docker-compose.yml
└── services/
    ├── AuthService/
    ├── TaskService/
    ├── CalendarService/
    ├── NotesService/
    ├── PomodoroService/
    └── ApiGateway/
```
 
---
 
## Why Microservices for a Productivity App?
 
This project intentionally over-engineers a "simple" productivity app into a distributed system to practice patterns directly relevant to cloud/DevOps roles: service isolation, independent databases, async event-driven communication, and container-based deployment — the same patterns used in production systems at scale, just applied to a smaller, understandable domain.
 
