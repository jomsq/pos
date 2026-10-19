---
name: docker
description: How this project runs in Docker (PostgreSQL, .NET API, Blazor WebAssembly web app) and how the desktop app connects to it. Use when changing Dockerfiles, docker-compose, environment variables, or when running the app.
---
# Docker Setup

## Services (docker-compose.yml)
- db:  postgres:16, port 5432, data in the "pgdata" volume, has a healthcheck
- api: built from docker/api.Dockerfile, http://localhost:5000 (container port 8080), waits for db to be healthy
- web: Blazor WebAssembly published by docker/web.Dockerfile and served by unprivileged nginx,
       http://localhost:3000 (container port 8080)
- The desktop app is NOT a Docker service. It runs on the laptop and calls the api on port 5000.

## Build context
- Both images build from the repo root (context: .) because Web and Api need src/Contracts.
- Root .dockerignore excludes bin/obj, tests, src/Desktop, and .env files.

## Web runtime config
- nginx renders docker/web-nginx.conf.template at startup and serves /appsettings.json from the API_URL env var.
- Changing API_URL needs only a container restart, not a rebuild.

## Commands
- Start everything: `docker compose up -d --build`
- Backend only (for desktop work): `docker compose up -d db api`
- Status: `docker compose ps`
- Logs: `docker compose logs -f api`
- Stop: `docker compose down`
- Reset the database (deletes data): `docker compose down -v`
- Database shell: `docker compose exec db psql -U postgres -d appdb`

## Environment
- Copy .env.example to .env and fill in values. .env is never committed.
- .NET reads nested config with double underscores: Mailtrap__ApiToken, Jwt__Key, ConnectionStrings__Default.
- Inside Docker the database host is "db"; from your machine it is "localhost".

## Migrations
- Run from your machine against the Docker database (port 5432 is published):
  `dotnet ef database update --project src/Infrastructure --startup-project src/Api`

## Fast development (hot reload)
- Run only the database in Docker: `docker compose up -d db`
- Run the API and Web with `dotnet watch` on your machine.

## Rules
- Multi-stage builds, non-root users, small base images.
- Never put secrets in Dockerfiles or docker-compose.yml; use ${VARIABLES} from .env.
- Do not publish the db port in production.
