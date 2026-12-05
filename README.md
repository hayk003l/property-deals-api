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
| **Application** | Use cases as commands and queries (MediatR), one folder per use case with its validator, and the interfaces they need, such as `IAppDbContext` and `ICurrentUser`. References only Domain. |
| **Infrastructure** | EF Core with PostgreSQL, entity configurations, migrations, indexes, the transactional outbox, development seed data. Writes the activity log from domain events when changes are saved. |
| **Api** | Versioned controllers, authentication, error handling (Problem Details), OpenAPI and Swagger UI. |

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
- xUnit for tests
- Planned: JWT, Redis, RabbitMQ, Amazon S3, GitHub Actions, Terraform on AWS

## Getting started

Prerequisites: [.NET 10 SDK](https://dotnet.microsoft.com/download) and [Docker Desktop](https://www.docker.com/products/docker-desktop/).

1. Create your local environment file and choose a password:
   ```
   cp .env.example .env
   ```
2. Start PostgreSQL (it listens on port **5433**):
   ```
   docker compose up -d
   ```
3. Restore the local tools (`dotnet-ef`):
   ```
   dotnet tool restore
   ```
4. Store the connection string in user secrets. The password must be the same as in `.env`:
   ```
   dotnet user-secrets set "ConnectionStrings:PropertyDeals" "Host=localhost;Port=5433;Database=property_deals;Username=property_deals_app;Password=<password from .env>" --project src/PropertyDeals.API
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

MediatR is commercially licensed. Without a key it still runs and only logs a licence warning; if you have one,
store it in user secrets:
```
dotnet user-secrets set "MediatR:LicenseKey" "<your key>" --project src/PropertyDeals.API
```

## Trying the API

With the API running in Development, open **http://localhost:5030/swagger**.

Authentication is temporary until Phase 4 adds JWT: the API reads the user id from an `X-User-Id` header, checks
that the user exists, and takes their role from the database. In Swagger UI, click **Authorize** and enter the id
of a seeded user:

| Ids | Role | Can do |
|---|---|---|
| 1 | Admin | Read every deal |
| 2–9 | Agent | Create properties and deals; manage deals where they are the listing agent |
| 10–39 | Client | Read properties and the deals they take part in |

Or with curl:
```
curl -H "X-User-Id: 2" http://localhost:5030/api/v1/deals
```

### Endpoints

All routes start with `/api/v1` and need the header. "Participant" means any user on the deal; "listing agent"
means the agent who created it.

| Method | Route | Who | Notes |
|---|---|---|---|
| GET | `/me` | anyone | The current user's id and role |
| GET | `/properties` | anyone | Filters: `city`, `country`, `type`, `minBedrooms`, `minPrice`/`maxPrice` (with `currency`); `sort`: `price`, `-price`, `bedrooms`, `-bedrooms`; paged |
| GET | `/properties/{id}` | anyone | |
| POST | `/properties` | agent | 201 with `Location` |
| GET | `/deals` | participant, admin | Only your deals (admins: all), with your role on each; filter by `status`; paged |
| GET | `/deals/{id}` | participant, admin | Includes participants |
| POST | `/deals` | agent | The creator becomes the listing agent; one open deal per property |
| PATCH | `/deals/{id}/status` | listing agent | Change status; `closingDate` is required for `UnderContract` |
| POST | `/deals/{id}/participants` | listing agent | Add a buyer agent, buyer or seller; 204 |
| DELETE | `/deals/{id}/participants/{userId}` | listing agent | The listing agent cannot be removed |
| GET | `/deals/{id}/activity` | participant, admin | Full history, newest first; paged |

Paged endpoints take `page` (default 1) and `pageSize` (default 20, at most 100) and return
`{ items, page, pageSize, totalCount, totalPages }`.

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
| 400 | Invalid input; `errors` lists messages per camelCase field | `validation.failed` |
| 401 | Missing or unknown `X-User-Id` | |
| 403 | You can see the deal but your role on it does not allow the change | `deal.forbidden` |
| 404 | The resource does not exist, **or** it is a deal you are not part of | `deal.not_found` |
| 409 | A business rule, a duplicate, or a concurrent update | `deal.property_has_open_deal`, `conflict.concurrent_update` |

A deal you are not part of returns the same 404 as a deal that does not exist, so the API never confirms that
someone else's deal exists.

## Running tests

```
dotnet test PropertyDeals.slnx
```

The domain rules are covered by fast unit tests that need no database.

## Status

- [x] Phase 0 – Setup
- [x] Phase 1 – Domain layer
- [x] Phase 2 – Persistence (EF Core, migrations, seed data)
- [x] Phase 3 – Application layer and API
- [ ] Phase 4 – Authentication and authorization
- [ ] Phase 5 – Documents with S3
- [ ] Phase 6 – Cache, events and idempotency
- [ ] Phase 7 – Testing and CI
- [ ] Phase 8 – AWS infrastructure with Terraform
- [ ] Phase 9 – Deployment and polish

## Decisions

Every design decision, the alternative and the reason are recorded in [DECISIONS.md](DECISIONS.md).
