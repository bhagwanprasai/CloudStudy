#!/usr/bin/env bash
# End-to-end smoke test through the API gateway. Needs curl + jq and every service running.
#   scripts/smoke-test.sh [gateway-url]
set -uo pipefail
G=${1:-http://localhost:5000}
PASS=0; FAIL=0

check() { # check <description> <expected> <actual>
  if [[ "$2" == "$3" ]]; then PASS=$((PASS+1)); echo "  ✓ $1";
  else FAIL=$((FAIL+1)); echo "  ✗ $1 (expected '$2', got '$3')"; fi
}
code() { curl -s -o /dev/null -w "%{http_code}" "$@"; }

EMAIL="smoke$(date +%s)$RANDOM@example.com"; PASSWORD='Sm0ke-test!'
TOMORROW=$(date -u -d tomorrow +%Y-%m-%d)

echo "== Gateway"
check "aggregated health" "Healthy" "$(curl -s $G/health | jq -r .status)"
check "unauthenticated request rejected at the edge" "401" "$(code $G/api/tasks)"
check "openapi proxied" "200" "$(code $G/openapi/tasks.json)"

echo "== Auth"
REG=$(curl -s -X POST $G/api/auth/register -H 'Content-Type: application/json' \
  -d "{\"email\":\"$EMAIL\",\"password\":\"$PASSWORD\",\"displayName\":\"Smoke\"}")
TOKEN=$(echo "$REG" | jq -r .token); REFRESH=$(echo "$REG" | jq -r .refreshToken)
check "register returns tokens" "true" "$([[ $TOKEN != null && $REFRESH != null ]] && echo true)"
H=(-H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json')
check "weak password rejected" "400" "$(code -X POST $G/api/auth/register -H 'Content-Type: application/json' -d '{"email":"weak@example.com","password":"123"}')"
check "wrong password" "401" "$(code -X POST $G/api/auth/login -H 'Content-Type: application/json' -d "{\"email\":\"$EMAIL\",\"password\":\"nope\"}")"
check "me" "Smoke" "$(curl -s "${H[@]}" $G/api/auth/me | jq -r .displayName)"
check "update profile" "Smoke Tester" "$(curl -s "${H[@]}" -X PUT $G/api/auth/me -d '{"displayName":"Smoke Tester"}' | jq -r .displayName)"
NEW=$(curl -s -X POST $G/api/auth/refresh -H 'Content-Type: application/json' -d "{\"refreshToken\":\"$REFRESH\"}")
check "refresh rotates token" "true" "$([[ $(echo "$NEW" | jq -r .refreshToken) != "$REFRESH" ]] && echo true)"
check "old refresh token rejected after rotation" "401" "$(code -X POST $G/api/auth/refresh -H 'Content-Type: application/json' -d "{\"refreshToken\":\"$REFRESH\"}")"
check "reuse of rotated token revoked the family" "401" "$(code -X POST $G/api/auth/refresh -H 'Content-Type: application/json' -d "{\"refreshToken\":\"$(echo "$NEW" | jq -r .refreshToken)\"}")"

echo "== Tasks"
TASK=$(curl -s "${H[@]}" -X POST $G/api/tasks -d "{\"title\":\"Smoke task\",\"priority\":\"High\",\"startDate\":\"${TOMORROW}T09:00:00Z\",\"dueDate\":\"${TOMORROW}T10:00:00Z\",\"tags\":[\"smoke\"]}")
TASK_ID=$(echo "$TASK" | jq -r .id)
check "create task" "High" "$(echo "$TASK" | jq -r .priority)"
check "list tasks" "1" "$(curl -s "${H[@]}" "$G/api/tasks?tag=smoke" | jq -r .totalCount)"
check "upcoming" "Smoke task" "$(curl -s "${H[@]}" "$G/api/tasks/upcoming?days=3" | jq -r '.[0].title')"

echo "== Task -> Calendar sync (HTTP outbox)"
RANGE="from=${TOMORROW}T00:00:00Z&to=${TOMORROW}T23:59:59Z"
synced() { curl -s "${H[@]}" "$G/api/calendar/events?$RANGE" | jq -r "$1"; }
wait_for() { for _ in $(seq 1 20); do [[ "$(synced "$1")" == "$2" ]] && break; sleep 0.5; done; synced "$1"; }
check "task appears on calendar" "Smoke task" "$(wait_for '[.[]|select(.source=="Task")][0].title' 'Smoke task')"
curl -s "${H[@]}" -X PATCH "$G/api/tasks/$TASK_ID/schedule" -d "{\"startDate\":\"${TOMORROW}T14:00:00Z\",\"dueDate\":\"${TOMORROW}T15:30:00Z\"}" > /dev/null
check "reschedule moves calendar entry" "${TOMORROW}T14:00:00+00:00" "$(wait_for '[.[]|select(.source=="Task")][0].start' "${TOMORROW}T14:00:00+00:00")"
curl -s "${H[@]}" -X POST "$G/api/tasks/$TASK_ID/complete" > /dev/null
check "completion status synced" "Done" "$(wait_for '[.[]|select(.source=="Task")][0].taskStatus' 'Done')"
CAL_TASK_EVENT=$(synced '[.[]|select(.source=="Task")][0].eventId')
check "task entries are read-only in calendar" "409" "$(code "${H[@]}" -X DELETE $G/api/calendar/events/$CAL_TASK_EVENT)"

echo "== Calendar"
EV=$(curl -s "${H[@]}" -X POST $G/api/calendar/events -d "{\"title\":\"Standup\",\"start\":\"${TOMORROW}T14:30:00Z\",\"end\":\"${TOMORROW}T14:45:00Z\",\"recurrence\":\"Daily\"}")
check "create recurring event" "Daily" "$(echo "$EV" | jq -r .recurrence)"
WEEK="from=${TOMORROW}T00:00:00Z&to=$(date -u -d '+8 days' +%Y-%m-%d)T00:00:00Z&includeTasks=false"
check "recurring event expanded over a week" "7" "$(curl -s "${H[@]}" "$G/api/calendar/events?$WEEK" | jq length)"
check "conflict with the synced task detected" "1" "$(curl -s "${H[@]}" "$G/api/calendar/conflicts?$RANGE" | jq length)"
check "free slots" "true" "$(curl -s "${H[@]}" "$G/api/calendar/free-slots?date=$TOMORROW&durationMinutes=60" | jq 'length > 0')"
check "invalid range rejected" "400" "$(code "${H[@]}" "$G/api/calendar/events?from=${TOMORROW}T10:00:00Z&to=${TOMORROW}T09:00:00Z")"

curl -s "${H[@]}" -X DELETE "$G/api/tasks/$TASK_ID" > /dev/null
check "deleted task removed from calendar" "0" "$(wait_for '[.[]|select(.source=="Task")]|length' '0')"

echo "== Notes"
NOTE=$(curl -s "${H[@]}" -X POST $G/api/notes -d '{"title":"Meeting notes","content":"Discussed the quarterly roadmap","tags":["Work"],"color":"Yellow"}')
NOTE_ID=$(echo "$NOTE" | jq -r .id)
check "create note" "work" "$(echo "$NOTE" | jq -r '.tags[0]')"
check "empty note rejected" "400" "$(code "${H[@]}" -X POST $G/api/notes -d '{}')"
check "full-text search (stemmed)" "Meeting notes" "$(curl -s "${H[@]}" "$G/api/notes?search=roadmaps" | jq -r '.items[0].title')"
check "pin" "true" "$(curl -s "${H[@]}" -X POST $G/api/notes/$NOTE_ID/pin | jq -r .isPinned)"
check "move to trash" "204" "$(code "${H[@]}" -X DELETE $G/api/notes/$NOTE_ID)"
check "trash view" "1" "$(curl -s "${H[@]}" "$G/api/notes?view=Trash" | jq -r .totalCount)"
check "restore" "null" "$(curl -s "${H[@]}" -X POST $G/api/notes/$NOTE_ID/restore | jq -r .deletedAt)"

echo "== Pomodoro"
check "idle timer" "204" "$(code "${H[@]}" $G/api/pomodoro/current)"
check "suggests focus first" "Focus" "$(curl -s "${H[@]}" $G/api/pomodoro/next | jq -r .type)"
check "start" "Running" "$(curl -s "${H[@]}" -X POST $G/api/pomodoro/start -d '{"minutes":25,"taskTitle":"Smoke task"}' | jq -r .status)"
check "second start conflicts" "409" "$(code "${H[@]}" -X POST $G/api/pomodoro/start -d '{}')"
check "pause" "Paused" "$(curl -s "${H[@]}" -X POST $G/api/pomodoro/pause | jq -r .status)"
check "resume" "Running" "$(curl -s "${H[@]}" -X POST $G/api/pomodoro/resume | jq -r .status)"
check "complete" "Completed" "$(curl -s "${H[@]}" -X POST $G/api/pomodoro/complete -d '{}' | jq -r .status)"
check "suggests a break next" "ShortBreak" "$(curl -s "${H[@]}" $G/api/pomodoro/next | jq -r .type)"
check "stats count the session" "1" "$(curl -s "${H[@]}" $G/api/pomodoro/stats | jq -r .todayFocusSessions)"
check "SignalR negotiate through gateway" "200" "$(code -X POST "$G/hubs/pomodoro/negotiate?negotiateVersion=1&access_token=$TOKEN")"

echo "== Isolation"
OTHER=$(curl -s -X POST $G/api/auth/register -H 'Content-Type: application/json' -d "{\"email\":\"other$EMAIL\",\"password\":\"$PASSWORD\"}" | jq -r .token)
check "other user can't read the note" "404" "$(code -H "Authorization: Bearer $OTHER" $G/api/notes/$NOTE_ID)"

echo
echo "Passed: $PASS  Failed: $FAIL"
[[ $FAIL -eq 0 ]]
