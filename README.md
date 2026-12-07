# Student Fee & Due Ledger

A web application for managing training-institute branches, programs, course
fees, student enrollment, fee payments, payment reversals, receipts, and daily
collection reports.

The project is being built in stages. The current repository contains the
backend and frontend starter scaffolds; fee-management workflows and database
integration have not been implemented yet.

## Technology

- Backend: C# / ASP.NET Core Web API on .NET 10
- Frontend: React 19, TypeScript, and Vite
- Planned database: PostgreSQL
- Optional cache: Redis (only if justified; see [DECISIONS.md](DECISIONS.md))

## Prerequisites

- .NET 10 SDK
- Node.js 20.19+ or 22.12+, with npm

## Run locally (Windows PowerShell)

### Backend

From the repository root:

```powershell
dotnet restore .\backend\backend.csproj
dotnet run --project .\backend\backend.csproj --launch-profile http
```

The starter API health check is at <http://localhost:8080/health>. OpenAPI is
available in Development at <http://localhost:8080/openapi/v1.json>.

### Frontend

In a second terminal, from the repository root:

```powershell
Set-Location .\frontend
npm.cmd install
npm.cmd run dev
```

Open the local URL printed by Vite (normally <http://localhost:5173>).

The frontend backend URL will be configured with `VITE_API_BASE_URL` when API
integration is added. PostgreSQL and Redis environment variable names and setup
will be documented when those integrations are implemented; they are not
required to run the current scaffold.

## Validation

From the repository root:

```powershell
dotnet build .\backend\backend.csproj
npm.cmd --prefix .\frontend run build
npm.cmd --prefix .\frontend run lint
```

There are no automated test projects in the starter scaffold yet. Add focused
backend and frontend tests with the related application features, then document
their commands here.

## Project structure

```text
backend/       ASP.NET Core API
frontend/      React + TypeScript web app
DECISIONS.md   Scope, assumptions, and trade-offs
AI_USAGE.md    AI tools used and review notes
README.md      Setup and validation instructions
```
