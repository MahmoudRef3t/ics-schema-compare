#!/usr/bin/env bash
# Loads one generated schema file into the SQL Server container and prints a short,
# readable error block when sqlcmd fails. One step per file so a failure names the file.
set -uo pipefail
f="$1"
cid=$(docker ps --filter "ancestor=mcr.microsoft.com/mssql/server:2022-latest" --format '{{.ID}}' | head -1)
echo "container: $cid  file: $f"
docker exec "$cid" mkdir -p /tmp/sql
docker cp /tmp/sql/. "$cid:/tmp/sql" > /dev/null
out=$(docker exec "$cid" /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "$ICS_TEST_SQL_PASSWORD" -C -b -t 1800 -i "/tmp/sql/$f.sql" 2>&1)
code=$?
echo "exit=$code"
if [ $code -ne 0 ]; then
  echo "---- error ----"
  echo "$out" | grep -i -B2 -A6 "msg \|error\|invalid\|incorrect\|cannot" | head -40
  echo "---- tail ----"
  echo "$out" | tail -8
  exit 1
fi
echo "$out" | tail -2
