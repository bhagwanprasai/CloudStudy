#!/bin/bash
# Creates one database + one login role per service. Runs once on an empty data volume.
# Passwords come from the environment (set in docker-compose.yaml / .env).
set -euo pipefail

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname postgres \
  -v auth_pw="${AUTH_DB_PASSWORD:?Set AUTH_DB_PASSWORD}" \
  -v task_pw="${TASK_DB_PASSWORD:?Set TASK_DB_PASSWORD}" \
  -v calendar_pw="${CALENDAR_DB_PASSWORD:?Set CALENDAR_DB_PASSWORD}" \
  -v notes_pw="${NOTES_DB_PASSWORD:?Set NOTES_DB_PASSWORD}" \
  -v pomodoro_pw="${POMODORO_DB_PASSWORD:?Set POMODORO_DB_PASSWORD}" \
  -v study_pw="${STUDY_DB_PASSWORD:?Set STUDY_DB_PASSWORD}" \
  -v workout_pw="${WORKOUT_DB_PASSWORD:?Set WORKOUT_DB_PASSWORD}" <<'EOSQL'
CREATE USER authservice WITH PASSWORD :'auth_pw';
CREATE USER taskservice WITH PASSWORD :'task_pw';
CREATE USER calendarservice WITH PASSWORD :'calendar_pw';
CREATE USER notesservice WITH PASSWORD :'notes_pw';
CREATE USER pomodoroservice WITH PASSWORD :'pomodoro_pw';
CREATE USER studyservice WITH PASSWORD :'study_pw';
CREATE USER workoutservice WITH PASSWORD :'workout_pw';

CREATE DATABASE authservice_db OWNER authservice;
CREATE DATABASE taskservice_db OWNER taskservice;
CREATE DATABASE calendarservice_db OWNER calendarservice;
CREATE DATABASE notesservice_db OWNER notesservice;
CREATE DATABASE pomodoroservice_db OWNER pomodoroservice;
CREATE DATABASE studyservice_db OWNER studyservice;
CREATE DATABASE workoutservice_db OWNER workoutservice;
EOSQL
