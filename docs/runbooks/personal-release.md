# Personal release and recovery (Windows)

This guide is for the single-owner local MVP. Install Docker Desktop with the WSL 2 engine and start it first.

## Start and verify

1. Copy `.env.example` to `.env`, set every required secret, and keep `.env` private.
2. In PowerShell at the repository root, run `docker compose up --build --detach --wait`.
3. Open `http://127.0.0.1:3100`, confirm health checks are healthy, sign in, and record the expected account and transaction counts.
4. Use `docker compose stop` for a safe stop that preserves volumes.

## Back up

Stop writes with `docker compose stop`. Back up both Docker volumes for `mongodb-data` and `keycloak-postgres-data` using Docker Desktop volume export or an approved volume-backup container. Record the application Git commit and backup time beside the archives.

Redis contains sessions only and is deliberately excluded; sign in again after restore.

## Restore test

Use a separate Docker Compose project name. Restore both volume archives to the same service mounts, check out the recorded application version, and run `docker compose up --build --detach --wait`. Sign in and verify the account and transaction counts match the backup record. Download the owner export and inspect `manifest.json` and CSV row counts.

Only after the isolated test succeeds should you stop the normal project and repeat the restore there.

> **Destructive warning:** `docker compose down --volumes` permanently removes project data volumes. Never run it against the personal project unless a verified backup exists and intentional deletion is the goal. Check the Compose project name before any destructive command.

## Recovery acceptance

- Health and readiness checks are healthy.
- Sign-in succeeds; prior Redis sessions are not expected to survive.
- Account and transaction counts match the backup.
- Monthly view, rules, and budget load.
- The owner ZIP opens and its manifest counts are plausible.
