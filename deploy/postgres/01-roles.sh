#!/usr/bin/env bash
# Roles and database-level privileges (data-model.md section 7).
#
# The postgres image runs this once, as the superuser, on an empty data volume. PostgresFixture
# runs it again with POSTGRES_DB set to another database to prepare an isolated test database,
# so every statement is safe to repeat.
#
# Passwords come from the environment and reach psql as variables. They are never written to a
# file. No `set -u` or `set -o pipefail` here: the image sources a script that isn't executable,
# and those options would then leak into its entrypoint shell.

: "${POSTGRES_USER:?POSTGRES_USER is not set}"
: "${POSTGRES_DB:?POSTGRES_DB is not set}"
: "${SCHEDULER_OWNER_PASSWORD:?SCHEDULER_OWNER_PASSWORD is not set}"
: "${SCHEDULER_APP_PASSWORD:?SCHEDULER_APP_PASSWORD is not set}"

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" \
  -v owner_password="$SCHEDULER_OWNER_PASSWORD" \
  -v app_password="$SCHEDULER_APP_PASSWORD" <<'SQL'

-- Roles are cluster-wide, so they are created only once. Neither is a superuser.
SELECT format('CREATE ROLE scheduler_owner LOGIN PASSWORD %L', :'owner_password')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'scheduler_owner')
\gexec

SELECT format('CREATE ROLE scheduler_app LOGIN PASSWORD %L', :'app_password')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'scheduler_app')
\gexec

ALTER ROLE scheduler_owner SET search_path = scheduler;
ALTER ROLE scheduler_app SET search_path = scheduler;

-- Nobody else may connect, create temporary tables or create objects in this database.
REVOKE ALL ON DATABASE :"DBNAME" FROM PUBLIC;
GRANT CONNECT ON DATABASE :"DBNAME" TO scheduler_owner, scheduler_app;
-- CREATE lets the owner install the trusted extension btree_gist (migration 0001).
GRANT CREATE ON DATABASE :"DBNAME" TO scheduler_owner;

CREATE SCHEMA IF NOT EXISTS scheduler AUTHORIZATION scheduler_owner;
SQL
