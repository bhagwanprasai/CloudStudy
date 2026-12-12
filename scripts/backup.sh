#!/usr/bin/env bash
# Dump every database in the stack to ./backups/productivity-suite-<timestamp>.sql.gz
set -euo pipefail
cd "$(dirname "$0")/.."

mkdir -p backups
stamp=$(date -u +%Y%m%d-%H%M%S)
out="backups/productivity-suite-${stamp}.sql.gz"

docker compose exec -T db pg_dumpall -U postgres | gzip > "$out"
echo "Wrote $out ($(du -h "$out" | cut -f1))"
echo "Restore with: gunzip -c $out | docker compose exec -T db psql -U postgres"
