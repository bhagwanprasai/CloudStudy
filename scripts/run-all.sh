#!/usr/bin/env bash
# Run every service locally with `dotnet run` (infrastructure must be up: docker compose up -d).
#   scripts/run-all.sh          start all services, logs in .logs/
#   scripts/run-all.sh stop     stop them
set -euo pipefail
cd "$(dirname "$0")/.."

SERVICES=(AuthService TaskService CalendarService NotesService PomodoroService StudyService WorkoutService ApiGateway)
LOG_DIR=.logs
PID_FILE=$LOG_DIR/pids

stop() {
  [[ -f $PID_FILE ]] || { echo "Nothing running"; return; }
  while read -r pid; do kill "$pid" 2>/dev/null || true; done < "$PID_FILE"
  rm -f "$PID_FILE"
  echo "Stopped"
}

if [[ ${1:-} == stop ]]; then stop; exit 0; fi
[[ -f $PID_FILE ]] && stop

mkdir -p "$LOG_DIR"
dotnet build ProductivitySuite.slnx -v q -nologo

for s in "${SERVICES[@]}"; do
  dotnet run --project "services/$s" --launch-profile http --no-build > "$LOG_DIR/$s.log" 2>&1 &
  echo $! >> "$PID_FILE"
done

echo "Waiting for the gateway health check..."
for _ in $(seq 1 60); do
  if curl -sf http://localhost:5000/health > /dev/null; then
    curl -s http://localhost:5000/health; echo
    echo "All services up. Gateway: http://localhost:5000  Docs: http://localhost:5000/scalar"
    exit 0
  fi
  sleep 1
done
echo "Gateway not healthy yet:"; curl -s http://localhost:5000/health; echo
echo "Check logs in $LOG_DIR/"
exit 1
