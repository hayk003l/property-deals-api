# Property Deals API

A production-style ASP.NET Core API for real estate transactions ("deals"), from listing to closing: properties,
deal participants with roles, documents, status changes and a full activity history. It will be deployed to AWS
with least-privilege access: IAM roles instead of static keys, temporary STS credentials, and every resource
created by Terraform.

## Architecture

Clean Architecture with four layers. Dependencies point inward only:

```
Api  ──►  Infrastructure  ──►  Application  ──►  Domain
```

| Layer | Contains |
|---|---|
| **Domain** | Entities, value objects (`Money`, `Address`, `Email`), domain events, domain exceptions with stable error codes. References nothing. |
| **Application** | Use cases as commands and queries (MediatR), one folder per use case with its validator, and the interfaces they need, such as `IAppDbContext`, `ICurrentUser` and `IFileStorage`. References only Domain. |
| **Infrastructure** | EF Core with PostgreSQL, entity configurations, migrations, indexes, the transactional outbox, development seed data, password hashing, JWT creation and S3 file storage. Writes the activity log from domain events when changes are saved. |
| **Api** | Versioned controllers, JWT bearer authentication, authorization policies, rate limiting, error handling (Problem Details), OpenAPI and Swagger UI. |

Every request goes through the same path:

```
Controller → MediatR → logging → validation (FluentValidation) → handler → domain entity → SaveChanges
                                                                                  └→ activity log rows from domain events
```

Business rules live inside the entities. For example, a deal moves only through its state machine:

```
Draft → Active → UnderContract → Closing → Closed
  (any status except Closed can move to Cancelled)
```

## Tech stack

- .NET 10, ASP.NET Core, EF Core 10
- PostgreSQL 17 in Docker Compose
- MediatR (CQRS with pipeline behaviors), FluentValidation
- Asp.Versioning (URL-segment versioning), OpenAPI with Swagger UI
- RFC 9457 Problem Details for every error
- JWT bearer access tokens with rotating refresh tokens; passwords hashed with ASP.NET Core Identity's `PasswordHasher`
- ASP.NET Core rate limiting on the authentication endpoints
- Amazon S3 for documents through pre-signed URLs (AWS SDK for .NET); LocalStack 4.12 as local S3
- xUnit; integration tests with `WebApplicationFactory` and Testcontainers (PostgreSQL, LocalStack)
- Planned: Redis, RabbitMQ, GitHub Actions, Terraform on AWS

## Getting started

Prerequisites: [.NET 10 SDK](https://dotnet.microsoft.com/download) and [Docker Desktop](https://www.docker.com/products/docker-desktop/).

1. Create your local environment file and choose a password:
   ```
   cp .env.example .env
   ```
2. Start PostgreSQL (port **5433**) and LocalStack, a local stand-in for S3 (port **4566**). A one-time
   `localstack-init` container creates the private bucket `property-deals-documents` and then exits:
   ```
   docker compose up -d
   ```
   The S3 settings for LocalStack are in `appsettings.Development.json` and need no secrets.
3. Restore the local tools (`dotnet-ef`):
   ```
   dotnet tool restore
   ```
4. Store the connection string in user secrets. The password must be the same as in `.env`:
   ```
   dotnet user-secrets set "ConnectionStrings:PropertyDeals" "Host=localhost;Port=5433;Database=property_deals;Username=property_deals_app;Password=<password from .env>" --project src/PropertyDeals.API
   ```
   Store a random JWT signing key the same way (Git Bash; at least 64 characters). The API refuses to start
   without it:
   ```
   dotnet user-secrets set "Jwt:SigningKey" "$(openssl rand -base64 64 | tr -d '\n')" --project src/PropertyDeals.API
   ```
5. Create the database schema:
   ```
   dotnet ef database update --project src/PropertyDeals.Infrastructure --startup-project src/PropertyDeals.API
   ```
6. Run the API. In Development it fills an empty database with demo data (users, properties, deals in every status,
   documents and activity history):
   ```
   dotnet run --project src/PropertyDeals.API
   ```

To start again from an empty database: `docker compose down -v`, then repeat steps 2, 5 and 6.

The free edition of LocalStack keeps files only in memory: they are lost when its container restarts. In
Development the API recreates the bucket at startup if it is missing. The seeded documents exist only as database
rows, so their download links point to files that are not there; upload a new document to try downloads.

MediatR is commercially licensed. Without a key it still runs and only logs a licence warning; if you have one,
store it in user secrets:
```
dotnet user-secrets set "MediatR:LicenseKey" "<your key>" --project src/PropertyDeals.API
```

## Trying the API

With the API running in Development, open **http://localhost:5030/swagger**.

1. Call `POST /api/v1/auth/login` with a seeded user. Every seeded user has the password `Password123!`:

   | User | Role | Can do |
   |---|---|---|
   | `admin@example.com` | Admin | Read every deal; create properties |
   | `olivia.carter@example.com` (and 7 other agents) | Agent | Create properties and deals; manage deals where they are the listing agent |
   | `james.walker@example.com` (and 29 other clients) | Client | Read properties and the deals they take part in |

2. Copy `accessToken` from the response, click **Authorize** and paste it.

Or with curl:
```
curl -X POST http://localhost:5030/api/v1/auth/login -H "Content-Type: application/json" \
     -d '{"email":"olivia.carter@example.com","password":"Password123!"}'
curl -H "Authorization: Bearer <accessToken>" http://localhost:5030/api/v1/deals
```

### Authentication

- **Access token:** a JWT valid for 15 minutes. Send it as `Authorization: Bearer <token>`.
- **Refresh token:** valid for 7 days and usable once. `POST /auth/refresh` returns a new pair and retires the old
  refresh token. Presenting a retired refresh token again ends that whole session, because it means the token was
  copied.
- **Logout:** `POST /auth/logout` ends the session of the given refresh token. An access token already issued stays
  valid until it expires.
- **Register:** always creates a Client account.
- The `/auth` endpoints allow 10 requests per minute per IP address.

### Endpoints

All routes start with `/api/v1`. Every route except `/auth/*` needs an access token. "Participant" means any user
on the deal; "listing agent" means the agent who created it.

| Method | Route | Who | Notes |
|---|---|---|---|
| POST | `/auth/register` | anyone | `{ email, password }`, password 8–128 characters; returns tokens |
| POST | `/auth/login` | anyone | `{ email, password }`; returns tokens |
| POST | `/auth/refresh` | anyone | `{ refreshToken }`; returns a new pair |
| POST | `/auth/logout` | anyone | `{ refreshToken }`; 204 |
| GET | `/me` | any user | The current user's id and role |
| GET | `/properties` | any user | Filters: `city`, `country`, `type`, `minBedrooms`, `minPrice`/`maxPrice` (with `currency`); `sort`: `price`, `-price`, `bedrooms`, `-bedrooms`; paged |
| GET | `/properties/{id}` | any user | |
| POST | `/properties` | agent, admin | 201 with `Location` |
| GET | `/deals` | participant, admin | Only your deals (admins: all), with your role on each; filter by `status`; paged |
| GET | `/deals/{id}` | participant, admin | Includes participants |
| POST | `/deals` | agent | The creator becomes the listing agent; one open deal per property |
| PATCH | `/deals/{id}/status` | listing agent | Change status; `closingDate` is required for `UnderContract` |
| POST | `/deals/{id}/participants` | listing agent | Add a buyer agent, buyer or seller; 204 |
| DELETE | `/deals/{id}/participants/{userId}` | listing agent | The listing agent cannot be removed |
| GET | `/deals/{id}/activity` | participant, admin | Full history, newest first; paged |
| POST | `/deals/{id}/documents` | participant | `{ fileName }`; 201 with a pre-signed upload URL; not on Closed or Cancelled deals |
| POST | `/deals/{id}/documents/{docId}/complete` | the uploader | Confirms the upload; the API reads the size from S3; 204 |
| GET | `/deals/{id}/documents` | participant, admin | Uploaded documents, newest first |
| GET | `/deals/{id}/documents/{docId}` | participant, admin | A pre-signed download URL |
| DELETE | `/deals/{id}/documents/{docId}` | the uploader, listing agent | 204; not on Closed or Cancelled deals |

Paged endpoints take `page` (default 1) and `pageSize` (default 20, at most 100) and return
`{ items, page, pageSize, totalCount, totalPages }`.

### Documents

Files never pass through the API. It hands out short-lived pre-signed URLs, and the client talks to S3 directly:

```
1. POST /deals/{id}/documents { "fileName": "Offer.pdf" }      → { documentId, uploadUrl, contentType, expiresOnUtc }
2. PUT  <uploadUrl>  with header Content-Type: <contentType>   → the file goes straight to S3
3. POST /deals/{id}/documents/{documentId}/complete            → the document becomes "Uploaded"
4. GET  /deals/{id}/documents/{documentId}                     → { downloadUrl, expiresOnUtc }
5. GET  <downloadUrl>                                          → the file, as a download with its original name
```

- Allowed types: `.pdf`, `.doc`, `.docx`, `.jpg`, `.jpeg`, `.png`, up to 10 MB.
- Both URLs expire after 5 minutes. The upload URL is signed for the given `contentType`; an upload with any other
  `Content-Type` header is rejected by S3.
- With curl, step 2 is `curl -X PUT -H "Content-Type: application/pdf" --data-binary @Offer.pdf "<uploadUrl>"`.

### Errors

Every error is an [RFC 9457](https://www.rfc-editor.org/rfc/rfc9457) Problem Details object with a stable `code`
that clients can rely on:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.10",
  "title": "Business rule violated.",
  "status": 409,
  "detail": "A deal cannot move from Draft to Closed.",
  "code": "deal.invalid_status_transition",
  "traceId": "00-…"
}
```

| Status | When | Example `code` |
|---|---|---|
| 400 | Invalid input; `errors` lists messages per camelCase field; a file type that is not allowed; an uploaded file that is empty or over 10 MB | `validation.failed`, `domain.validation`, `document.invalid_size` |
| 401 | Missing, invalid or expired access token; wrong login; unusable refresh token | `auth.invalid_credentials`, `auth.invalid_refresh_token` |
| 403 | Your role does not allow the action, or you can see the deal but your role on it does not allow the change | `auth.forbidden`, `deal.forbidden`, `document.forbidden` |
| 404 | The resource does not exist, **or** it is a deal you are not part of | `deal.not_found`, `document.not_found` |
| 409 | A business rule, a duplicate, or a concurrent update | `deal.property_has_open_deal`, `deal.not_editable`, `document.not_uploaded`, `user.email_taken`, `conflict.concurrent_update` |
| 429 | Too many requests to `/auth` | `auth.too_many_requests` |

A deal you are not part of returns the same 404 as a deal that does not exist, so the API never confirms that
someone else's deal exists.

## Running tests

```
dotnet test PropertyDeals.slnx
```

| Project | Covers | Needs |
|---|---|---|
| `PropertyDeals.Domain.Tests` | Entities, value objects, the deal state machine, error codes | nothing |
| `PropertyDeals.Infrastructure.Tests` | Password hashing, JWT creation, the outbox | nothing |
| `PropertyDeals.Application.Tests` | Auth and document handlers and validators, on EF Core's in-memory provider with a fake file storage | nothing |
| `PropertyDeals.Api.IntegrationTests` | The whole API over HTTP with real tokens: who can read and change a deal, 401 and 403 cases, refresh-token rotation, rate limiting, database rules, S3 storage, and uploading and downloading documents through pre-signed URLs | Docker running |

The integration tests start their own PostgreSQL and LocalStack containers with Testcontainers and apply the
migrations; they do not touch the development database or bucket.

## Status

- [x] Phase 0 – Setup
- [x] Phase 1 – Domain layer
- [x] Phase 2 – Persistence (EF Core, migrations, seed data)
- [x] Phase 3 – Application layer and API
- [x] Phase 4 – Authentication and authorization
- [x] Phase 5 – Documents with S3
- [ ] Phase 6 – Cache, events and idempotency
- [ ] Phase 7 – Testing and CI
- [ ] Phase 8 – AWS infrastructure with Terraform
- [ ] Phase 9 – Deployment and polish

## Decisions

Every design decision, the alternative and the reason are recorded in [DECISIONS.md](DECISIONS.md).
