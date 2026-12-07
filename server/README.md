# Sanctuary API (server)

ASP.NET Core (.NET 10) backend for Sanctuary of the Wild Guardians.

| Project | What it holds |
|---|---|
| `src/Sanctuary.Domain` | Game entities and rules (plain C#) |
| `src/Sanctuary.Data` | EF Core `DbContext` and migrations (SQL Server / Azure SQL) |
| `src/Sanctuary.Api` | HTTP endpoints, Twitch sign-in, session tokens |
| `tests/Sanctuary.Tests` | Unit tests + integration tests (real API against a throwaway LocalDB database) |

## One-time setup

Requires the .NET 10 SDK and SQL Server LocalDB (installed with Visual Studio).

```powershell
cd server
dotnet tool restore
dotnet dev-certs https --trust
# Session-token signing key (any random string of 32+ characters). Stored outside the repo.
dotnet user-secrets set "Jwt:SigningKey" "<random 32+ character string>" --project src/Sanctuary.Api
```

If the Twitch app is registered as a **Confidential** client, also set its secret (never commit it):

```powershell
dotnet user-secrets set "Twitch:ClientSecret" "<secret>" --project src/Sanctuary.Api
```

## Run

```powershell
dotnet run --project src/Sanctuary.Api --launch-profile https
```

The API listens on `https://localhost:7193`. In Development it creates/updates the local `SanctuaryDev` LocalDB database automatically.

- `GET /health` → database status
- `POST /auth/twitch/device` `{ "rememberDevice": true }` → starts a Twitch sign-in, returns a Twitch link
- `POST /auth/twitch/device/poll` `{ "loginId": "..." }` → `pending` until the player approves, then `complete` with a session token (1 hour) and a refresh token
- `POST /auth/refresh` `{ "refreshToken": "..." }` → new session + new refresh token (each refresh token works once)
- `POST /auth/logout` (Bearer) → signs this device out
- `GET /me` (with `Authorization: Bearer <session token>`) → the signed-in player

**Sessions:** with "Remember this device" the session lasts 30 days since the player last played (sliding);
without it, 12 hours and nothing is saved on the device. Only a SHA-256 hash of each refresh token is stored.
If an already-used refresh token shows up again, the session is revoked (protects against copied tokens).
Lifetimes are configurable under `Jwt` in `appsettings.json`.

## Test

```powershell
dotnet test
```

Integration tests create a uniquely named LocalDB database, run migrations, and delete it afterwards.

## How sign-in works

The game never handles a Twitch token. The server runs Twitch's
[device code flow](https://dev.twitch.tv/docs/authentication/getting-tokens-oauth/#device-code-grant-flow):
it starts the flow, the player approves on twitch.tv, the server receives the Twitch token, validates it
(including that it was issued to our client id), reads the user's id and name, **revokes the token**, and
issues the game's own session (see Sessions above). Because no Twitch token is kept, there's no ongoing
Twitch session to re-validate hourly.

## Game data

Buildings, species, missions, gear and tuning rules live in `server/content/*.json` (comments allowed).
They're copied next to the app on build and validated at startup: a typo (say, a mission dropping a species
that doesn't exist) stops the server with a message listing every problem. Edit, restart, done.

## Game endpoints (all need a session token)

| Method | Path | What it does |
| --- | --- | --- |
| GET | `/sanctuary` | Wallet, buildings, animals, guardian gear (created with the starter kit on first visit) |
| POST | `/sanctuary/buildings/{id}/upgrade` | Pay and start a real-time upgrade |
| POST | `/sanctuary/animals/{id}/admit` | Move a waiting animal into a clinic pen (pays care cost) |
| POST | `/sanctuary/animals/{id}/release` | Release a healed animal or companion for its reward |
| POST | `/sanctuary/animals/{id}/keep` | Move a healed animal to the Companion Grove; body `{ "swapOutAnimalId": "..." }` when full |
| POST | `/sanctuary/gear/{id}/equip`, `/unequip`, `/upgrade` | Manage the guardian's gear |
| GET | `/sanctuary/missions` | Today's Daily Solo Missions |
| POST | `/sanctuary/missions/daily/{missionId}/start` | Send the guardian on one |
| POST | `/sanctuary/missions/runs/{runId}/claim` | Collect the rewards of a finished mission |
| POST | `/sanctuary/dev/rescue`, `/sanctuary/dev/gear` | **Development only**: add an animal or item for testing |

Rule violations (not enough resources, pens full...) return 409 with `{ code, message, shortfall }`.

## Database migrations

```powershell
dotnet ef migrations add <Name> --project src/Sanctuary.Data --startup-project src/Sanctuary.Api --output-dir Migrations
```
