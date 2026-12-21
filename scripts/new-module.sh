#!/usr/bin/env bash
# Scaffold a new optional microservice module by copying WorkoutService's boilerplate.
#   scripts/new-module.sh <PascalCaseName> [hostPort]
# e.g. scripts/new-module.sh Reading 5008   ->  services/ReadingService/
# Then follow docs/ADDING_A_MODULE.md for the remaining wiring (DB, gateway, compose, UI).
set -euo pipefail
cd "$(dirname "$0")/.."

NAME="${1:?usage: scripts/new-module.sh <PascalCaseName> [hostPort]}"
PORT="${2:-5008}"
if [[ ! "$NAME" =~ ^[A-Z][A-Za-z0-9]*$ ]]; then
  echo "Name must be PascalCase letters/digits, e.g. Reading" >&2; exit 1
fi
SVC="${NAME}Service"
LOWER="$(printf '%s' "$NAME" | tr '[:upper:]' '[:lower:]')"
DEST="services/$SVC"
[[ -e "$DEST" ]] && { echo "$DEST already exists" >&2; exit 1; }

mkdir -p "$DEST/Data" "$DEST/Controllers" "$DEST/Models" "$DEST/DTOs" "$DEST/Services" "$DEST/Properties"
cp services/WorkoutService/WorkoutService.csproj "$DEST/$SVC.csproj"
cp services/WorkoutService/Properties/launchSettings.json "$DEST/Properties/launchSettings.json"
cp services/WorkoutService/appsettings.Development.json "$DEST/appsettings.Development.json" 2>/dev/null || true

sed -e "s/workoutservice_db/${LOWER}service_db/g" -e "s/workoutservice/${LOWER}service/g" \
  services/WorkoutService/appsettings.json > "$DEST/appsettings.json"
sed -i "s/http:\/\/localhost:5007/http:\/\/localhost:$PORT/g; s/https:\/\/localhost:7077/https:\/\/localhost:70${PORT}/g" \
  "$DEST/Properties/launchSettings.json"

# Program.cs: WorkoutService boilerplate with names swapped.
sed -e "s/WorkoutService/${SVC}/g" -e "s/WorkoutDbContext/${NAME}DbContext/g" \
    -e "s/WorkoutTrackerService/${NAME}TrackerService/g" \
  services/WorkoutService/Program.cs > "$DEST/Program.cs"

cat > "$DEST/Data/${NAME}DbContext.cs" <<EOF
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;

namespace ${SVC}.Data;

public class ${NAME}DbContext(DbContextOptions<${NAME}DbContext> options) : DbContext(options),
    IOutboxDbContext
{
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    DbSet<OutboxMessage> IOutboxDbContext.OutboxMessages => OutboxMessages;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // TODO: your entities here (see services/WorkoutService/Data/WorkoutDbContext.cs).
        OutboxModel.Configure(modelBuilder);
    }
}
EOF

cat > "$DEST/Services/${NAME}TrackerService.cs" <<EOF
using ${SVC}.Data;

namespace ${SVC}.Services;

// TODO: domain logic. Publish calendar mirrors via ${NAME}DbContext.OutboxMessages
// (BuildingBlocks.Contracts.CalendarSyncPayload) — see StudyService/WorkoutService.
public class ${NAME}TrackerService(${NAME}DbContext db, TimeProvider time)
{
    private DateTimeOffset Now => time.GetUtcNow();
    public ${NAME}DbContext Db => db;
}
EOF

echo "Created $DEST (host port $PORT)"
echo
echo "Next steps — see docs/ADDING_A_MODULE.md:"
echo "  1. Add models/DTOs/controller/service logic under $DEST"
echo "  2. dotnet ef migrations add InitialCreate --project $DEST"
echo "  3. Wire DB in docker/postgres/init.sh + docker-compose.yaml (new profile) + .env.example"
echo "  4. Add gateway route/cluster/OpenAPI doc + Health:OptionalClusters entry"
echo "  5. Add the page + one entry in frontend/src/modules/registry.tsx"
echo "  6. Add $SVC to ProductivitySuite.slnx and scripts/run-all.sh"
