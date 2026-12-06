# YUI Import frontend

A React + TypeScript operations dashboard for the YUI Import API.

## Features

- JWT sign-in and role-aware navigation (Admin, Importer, Reader)
- CSV upload with an `Idempotency-Key`
- Import history, status filters, and automatic refresh while jobs are active
- Job progress and separate success, validation-error, and duplicate counters
- Paginated error inspection, error-code/field filters, and CSV error export
- Retry and cancellation actions when the API reports that they are available
- Customer search for Admin and Reader roles
- Aggregate report cards for Admin and Reader roles

## Run locally

Start the API and PostgreSQL from the repository root first:

```powershell
docker compose up --build
```

In a second terminal:

```powershell
cd frontend
npm install
npm run dev
```

Open `http://localhost:5173`. Sign in with one of the accounts configured in the root `.env` file. The Vite development server proxies `/api` and `/health` requests to `http://localhost:8080`; no API CORS configuration is needed for local development.

## Production deployment

Build the static frontend with:

```powershell
npm run build
```

The output is written to `frontend/dist`. Serve those static files from a web server/reverse proxy that forwards `/api` and `/health` to the ASP.NET Core API over the intended secure network path. Configure the API's trusted reverse proxy and HTTPS settings as described in the root documentation. The Vite proxy is development-only.

## API compatibility

The UI uses the existing endpoints documented in [`../docs/API.md`](../docs/API.md). It does not add endpoints or change the backend. The API currently exposes numeric `ImportJobStatus` values (0–4); the UI maps those values to their display labels.
