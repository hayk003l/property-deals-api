# Property Deals API

![CI](https://github.com/hayk003l/property-deals-api/actions/workflows/ci.yml/badge.svg)
![Deploy](https://github.com/hayk003l/property-deals-api/actions/workflows/deploy.yml/badge.svg)

A production-style ASP.NET Core API for real estate transactions ("deals"), from listing to closing: properties,
deal participants with roles, documents, status changes and a full activity history. It runs on AWS with
least-privilege access: IAM roles instead of static keys, temporary STS credentials, every resource created by
Terraform, and a deploy on every merge to `main`.

```mermaid
flowchart LR
    client([Client]) -- HTTPS --> caddy

    subgraph aws[AWS eu-north-1]
        subgraph vpc[VPC]
            subgraph public[Public subnet: EC2 t3.small, Docker Compose]
                caddy[Caddy<br/>TLS from Let's Encrypt] --> api[API]
                api --> redis[(Redis)]
                api --> rabbit[[RabbitMQ]]
                rabbit --> worker[NotificationWorker]
                worker --> redis
            end
            subgraph private[Private subnets]
                rds[(RDS PostgreSQL 17)]
            end
            api -- TLS --> rds
        end
        s3[(S3 documents)]
        ssm[SSM Parameter Store]
        ecr[ECR]
        logs[CloudWatch Logs]
    end

    client -. pre-signed URL .-> s3
    api -- instance role --> s3
    public -- read secrets at deploy --> ssm
    public -- pull images --> ecr
    public -- awslogs driver --> logs

    gh[GitHub Actions] -- OIDC role --> ecr
    gh -- SSM Run Command --> public
```

## Architecture

Clean Architecture with four layers. Dependencies point inward only:

```
Api  ──►  Infrastructure  ──►  Application  ──►  Domain
```

| Layer | Contains |
|---|---|
| **Domain** | Entities, value objects (`Money`, `Address`, `Email`), domain events, domain exceptions with stable error codes. References nothing. |
| **Application** | Use cases as commands and queries (MediatR), one folder per use case with its validator, and the interfaces they need, such as `IAppDbContext`, `ICurrentUser`, `IFileStorage`, `ICache` and `IIdempotencyStore`. References only Domain. |
| **Infrastructure** | EF Core with PostgreSQL, entity configurations, migrations, indexes, the transactional outbox and its RabbitMQ publisher, the Redis cache and idempotency store, development seed data, password hashing, JWT creation and S3 file storage. Writes the activity log and outbox messages from domain events when changes are saved. |
| **Api** | Versioned controllers, JWT bearer authentication, authorization policies, rate limiting, the `Idempotency-Key` filter, error handling (Problem Details), OpenAPI and Swagger UI. |

Two more projects sit beside the layers:

| Project | Contains |
|---|---|
| **Contracts** | Integration events and messaging names shared by the API and the worker. References nothing. |
| **NotificationWorker** | A separate process that consumes deal status changes from RabbitMQ and sends notifications (for now, a log line). |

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

A status change reaches other services through a transactional outbox:

```
PATCH /deals/{id}/status
  └→ one transaction: deal row + activity log row + outbox row
       └→ outbox job (every 2 s): publish to RabbitMQ, wait for the broker's confirm, mark the row sent
            └→ exchange property-deals.events ─ deal.status_changed ─→ queue notifications.deal-status-changed
                 └→ NotificationWorker: skip if already handled (Redis) → send → remember for 7 days → ack
                      failing 6 times, or unreadable → notifications.deal-status-changed.dead-letter
```

If RabbitMQ is down, the outbox keeps the message and retries after 2, 4, 8 … seconds (at most 5 minutes) until it
is delivered.

## Tech stack

- .NET 10, ASP.NET Core, EF Core 10
- PostgreSQL 17 in Docker Compose
- MediatR (CQRS with pipeline behaviors), FluentValidation
- Asp.Versioning (URL-segment versioning), OpenAPI with Swagger UI
- RFC 9457 Problem Details for every error
- JWT bearer access tokens with rotating refresh tokens; passwords hashed with ASP.NET Core Identity's `PasswordHasher`
- ASP.NET Core rate limiting on the authentication endpoints
- Amazon S3 for documents through pre-signed URLs (AWS SDK for .NET); LocalStack 4.12 as local S3
- Redis 7.4 (StackExchange.Redis) for the property cache, idempotency keys and the worker's duplicate check
- RabbitMQ 4.1 (RabbitMQ.Client 7) with a transactional outbox, publisher confirms, quorum queues and a dead-letter queue
- A .NET Worker Service for notifications
- xUnit and Moq; integration tests with `WebApplicationFactory` and Testcontainers (PostgreSQL, LocalStack, Redis, RabbitMQ)
- Docker: multi-stage Alpine images running as a non-root user; EF Core migration bundle; the whole system in Docker Compose
- Structured JSON logs with a correlation ID on every line, from the request through the outbox to the worker
- GitHub Actions: build, test and build the images on every push and pull request; push to ECR and deploy on every merge to `main`
- Terraform on AWS: VPC, EC2, RDS PostgreSQL, S3, ECR, SSM Parameter Store, CloudWatch Logs, CloudTrail, IAM roles with GitHub OIDC
- Caddy in front of the API with automatic HTTPS certificates from Let's Encrypt

## Getting started

Prerequisites: [.NET 10 SDK](https://dotnet.microsoft.com/download) and [Docker Desktop](https://www.docker.com/products/docker-desktop/).

1. Create your local environment file and choose the PostgreSQL and RabbitMQ passwords:
   ```
   cp .env.example .env
   ```
2. Start the services:
   ```
   docker compose up -d
   ```
   | Service | Port | Notes |
   |---|---|---|
   | PostgreSQL | **5433** | |
   | LocalStack (local S3) | **4566** | A one-time `localstack-init` container creates the private bucket `property-deals-documents` and exits |
   | Redis | **6379** | |
   | RabbitMQ | **5673**, management UI **15673** | Not the standard 5672/15672, which a local RabbitMQ service may already use; log in to the UI with the user and password from `.env` |

   The LocalStack, Redis and RabbitMQ host settings are in `appsettings.Development.json` and need no secrets.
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
   Store the RabbitMQ password from `.env` for both the API and the worker:
   ```
   dotnet user-secrets set "RabbitMq:Password" "<RABBITMQ_PASSWORD from .env>" --project src/PropertyDeals.API
   dotnet user-secrets set "RabbitMq:Password" "<RABBITMQ_PASSWORD from .env>" --project src/PropertyDeals.NotificationWorker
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
7. In a second terminal, run the notification worker. It creates its queues on startup and logs a line for every
   deal status change:
   ```
   dotnet run --project src/PropertyDeals.NotificationWorker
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

## Running the whole system in Docker

No .NET SDK is needed for this, only Docker. In `.env`, set `JWT_SIGNING_KEY` to a random value of at least 64
characters (Git Bash: `openssl rand -base64 64 | tr -d '\n'`), then:
```
docker compose --profile app up -d --build
```

This builds the images and starts everything in order:

| Service | What it does |
|---|---|
| `postgres`, `localstack`, `redis`, `rabbitmq` | The dependencies, as in Getting started |
| `localstack-init` | Creates the bucket, then exits |
| `migrate` | Applies the database migrations with an EF Core migration bundle, then exits; the API starts only if it succeeds |
| `api` | The API on **http://localhost:8080** (Swagger at `/swagger`), in Development mode with demo data |
| `worker` | The notification worker; `docker compose logs -f worker` shows a line for every status change |

- If port 8080 is taken on your machine, set `API_PORT` in `.env` (for example `API_PORT=8081`).
- `docker compose --profile app ps` shows `api` as `healthy` once it answers. The API has two health endpoints
  without authentication: `/health/live` (the process answers) and `/health/ready` (it can reach PostgreSQL).
- Pre-signed document URLs point to `http://localhost.localstack.cloud:4566`, a name that resolves to your own
  machine and, inside Compose, to the LocalStack container, so the same URL works for the API and your browser.
- Stop the API and the worker with `docker compose --profile app stop api worker`, or everything with
  `docker compose --profile app down`. `docker compose up -d` without the profile still starts only the dependencies,
  for running the API from your IDE.

## Trying the API

With the API running in Development, open **http://localhost:5030/swagger** (or **http://localhost:8080/swagger**
when it runs in Docker).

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
| POST | `/deals` | agent | The creator becomes the listing agent; one open deal per property; accepts `Idempotency-Key` |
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

### Idempotent deal creation

`POST /deals` accepts an optional `Idempotency-Key` header, such as a new GUID per deal the client wants to
create. Sending the same request again with the same key does not create a second deal:

| Repeat request | Response |
|---|---|
| The first one succeeded | The saved response: same status, body and `Location`, plus `Idempotency-Replayed: true` |
| The first one is still running | 409 `idempotency.in_progress` with `Retry-After: 1` |
| Same key, different body | 422 `idempotency.key_reused` |
| The first one failed | Runs normally; failed requests are not saved |

Keys belong to the user who sent them, are 1–100 characters, and are kept for 24 hours.

### Caching

Property details are cached in Redis for 10 minutes and property lists for 2 minutes. Creating a property makes
every cached list out of date at once, so a new property appears in the next list request. Deals are never cached,
because each user sees different deals. If Redis is unavailable, requests go to the database as before.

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
  "traceId": "00-…",
  "correlationId": "4f9c2b7e1d0a4c3b8e6f5a2d9c1b7e30"
}
```

| Status | When | Example `code` |
|---|---|---|
| 400 | Invalid input; `errors` lists messages per camelCase field; a file type that is not allowed; an uploaded file that is empty or over 10 MB; an invalid `Idempotency-Key` | `validation.failed`, `domain.validation`, `document.invalid_size`, `idempotency.invalid_key` |
| 401 | Missing, invalid or expired access token; wrong login; unusable refresh token | `auth.invalid_credentials`, `auth.invalid_refresh_token` |
| 403 | Your role does not allow the action, or you can see the deal but your role on it does not allow the change | `auth.forbidden`, `deal.forbidden`, `document.forbidden` |
| 404 | The resource does not exist, **or** it is a deal you are not part of | `deal.not_found`, `document.not_found` |
| 409 | A business rule, a duplicate, a concurrent update, or a request with the same `Idempotency-Key` still running | `deal.property_has_open_deal`, `deal.not_editable`, `document.not_uploaded`, `user.email_taken`, `conflict.concurrent_update`, `idempotency.in_progress` |
| 422 | An `Idempotency-Key` reused for a different request | `idempotency.key_reused` |
| 429 | Too many requests to `/auth` | `auth.too_many_requests` |

A deal you are not part of returns the same 404 as a deal that does not exist, so the API never confirms that
someone else's deal exists.

### Logs and correlation IDs

Every request has a correlation ID. A client can send its own in the `X-Correlation-Id` header (1–64 letters,
digits, `.`, `_` or `-`); otherwise the API creates one. The API returns it in the `X-Correlation-Id` response
header and in every error body, and adds it to every log line written while handling the request.

The ID also travels with the event. A status change stores it on the outbox row, the publisher sends it as the
RabbitMQ message's `correlation_id`, and the worker logs with it. On AWS, searching CloudWatch Logs for
`"p9-live-trace-2"` across `/property-deals/api` and `/property-deals/worker` returned (shortened):

```
api     LoggingBehavior            "Handled ChangeDealStatusCommand in 266 ms"                          CorrelationId: p9-live-trace-2
api     RabbitMqPublisher          "Connected to RabbitMQ at rabbitmq:5672."                            CorrelationId: p9-live-trace-2
worker  LoggingNotificationSender  "Notification: deal 42 changed from Active to Cancelled by user 2."  CorrelationId: p9-live-trace-2
```

Each line is one JSON object:

```json
{"Timestamp":"2026-12-21T10:49:57.989Z","LogLevel":"Information","Category":"PropertyDeals.NotificationWorker.Notifications.LoggingNotificationSender","Message":"Notification: deal 42 changed from Draft to Active by user 2.","State":{"DealId":42,"OldStatus":"Draft","NewStatus":"Active","ChangedBy":2},"Scopes":[{"Message":"CorrelationId:p9-live-trace-1","CorrelationId":"p9-live-trace-1"}]}
```

In CloudWatch Logs Insights: `fields @timestamp, Message | filter @message like "p9-live-trace-2" | sort @timestamp`.

Outside Development the logs are one JSON object per line (the built-in `json` console formatter, no extra
package); in Development they stay as readable single lines.

## Running tests

```
dotnet test PropertyDeals.slnx
```

| Project | Covers | Needs |
|---|---|---|
| `PropertyDeals.Domain.Tests` | Entities, value objects, the deal state machine, error codes | nothing |
| `PropertyDeals.Infrastructure.Tests` | Password hashing, JWT creation, the outbox | nothing |
| `PropertyDeals.Application.Tests` | Every handler and validator. Moq stands in for the current user, the cache and file storage. Commands run on EF Core's in-memory provider, so the tests also see the activity log and outbox rows they write; queries that read property addresses run on a mocked `IAppDbContext` (MockQueryable). Property cache keys | nothing |
| `PropertyDeals.Api.IntegrationTests` | The whole API over HTTP with real tokens: who can read and change a deal, 401 and 403 cases, refresh-token rotation, rate limiting, database rules, S3 storage, documents through pre-signed URLs, property caching, `Idempotency-Key`, correlation IDs from the request to the outbox and RabbitMQ, the RabbitMQ publisher, and a status change published exactly once while RabbitMQ is briefly down | Docker running |
| `PropertyDeals.NotificationWorker.Tests` | The real consumer against RabbitMQ and Redis: one notification per message, duplicates skipped, retries, and dead-lettering | Docker running |

The integration and worker tests start their own PostgreSQL, LocalStack, Redis and RabbitMQ containers with
Testcontainers and apply the migrations; they do not touch the development services.

## Continuous integration

`.github/workflows/ci.yml` runs on every push to any branch and on every pull request:

| Job | Steps |
|---|---|
| `build-and-test` | Restore (fails if a package has a known vulnerability), build in Release (warnings are errors), run all five test projects; the `.trx` results are uploaded as the `test-results` artifact, also when tests fail |
| `docker-images` | Runs only if `build-and-test` passed; builds the API, migrations and worker images without pushing them |

The workflow's token can only read the repository. A ruleset on `main` requires a pull request and both checks to
pass, so a failing test blocks the merge.

## Deployment

`.github/workflows/deploy.yml` runs after CI passes on a push to `main` (a merged pull request), or by hand from the
Actions tab:

```
CI passes on main
  └→ push-images: sign in to AWS with OIDC (no stored keys) → build the 3 images → push them to ECR,
     tagged with the commit SHA (tags are immutable, so an image that is already there is skipped)
       └→ deploy: find the running instance tagged App=property-deals
            ├→ none (the demo is off): stop here, successfully
            └→ SSM Run Command (AWS-RunShellScript) with the files from deploy/ → deploy.sh <sha> on the instance
```

`deploy/deploy.sh` runs on the instance as root and:

1. Reads its region, public IP and account from the instance metadata (IMDSv2) and STS.
2. Reads every setting and secret under `/property-deals` from SSM Parameter Store. The values exist only as
   environment variables of the deploy process and its containers; nothing is written to disk.
3. Signs in to ECR with the instance role and pulls the images for that SHA.
4. `db-init`: as the RDS admin, creates or updates two database users, `property_deals_migrator` (owns the schema)
   and `property_deals_app` (can only read and write rows).
5. `migrate`: applies the EF Core migration bundle as `property_deals_migrator`.
6. Starts or updates Caddy, the API, the worker, Redis and RabbitMQ with `docker compose up --wait`.
7. Waits until `https://<public-ip>.sslip.io/health/ready` answers, so a broken release fails the workflow.

| Container | Image | Logs to CloudWatch group |
|---|---|---|
| `caddy` | `caddy:2.11-alpine`; HTTPS with a Let's Encrypt certificate for `<ip-with-dashes>.sslip.io` | `/property-deals/platform` |
| `api` | `property-deals/api:<sha>`, not published on any host port; only Caddy reaches it | `/property-deals/api` |
| `worker` | `property-deals/worker:<sha>` | `/property-deals/worker` |
| `redis`, `rabbitmq` | `redis:7.4-alpine`, `rabbitmq:4.1-alpine`, with Docker volumes | `/property-deals/platform` |
| `db-init`, `migrate` | `postgres:17-alpine` (`psql`), `property-deals/migrations:<sha>`; run once per deploy | `/property-deals/api` |

Docker's `awslogs` driver sends each container's output straight to CloudWatch, using the instance role; each
container gets its own log stream. The database connection uses `SSL Mode=Require`.

The workflow needs two repository variables (Settings → Secrets and variables → Actions → Variables); neither is a
secret:

| Variable | Value |
|---|---|
| `AWS_REGION` | `eu-north-1` |
| `AWS_DEPLOY_ROLE_ARN` | `terraform output github_deploy_role_arn` in `infra/main` |

## Infrastructure on AWS

Everything in AWS is created by Terraform in `infra/`; nothing is created by hand in the console. The account is in
`eu-north-1` (Stockholm).

```
eu-north-1
├── VPC 10.20.0.0/16
│   ├── public subnet  ── EC2 t3.small (Docker: Caddy, API, worker, Redis, RabbitMQ) + Elastic IP   [demo only]
│   │                     security group: in 443/80 from anywhere, no 22; out 443/80, 5432 to the database
│   └── private subnets (2 zones, no internet route) ── RDS PostgreSQL 17, encrypted, not public   [demo only]
│                         security group: in 5432 from the app security group only; no outbound
├── S3: documents (private, encrypted, TLS only) · Terraform state · CloudTrail logs
├── ECR: property-deals/api, property-deals/migrations, property-deals/worker (immutable tags, scan on push)
├── SSM Parameter Store /property-deals/*: database passwords, JWT key, RabbitMQ password (SecureString);
│                         database host, name and admin user, documents bucket name (String)
├── CloudWatch Logs: /property-deals/api, /property-deals/worker, /property-deals/platform (14 days)
└── CloudTrail: all regions, log file validation, own bucket
```

| Folder | Contains | Lifetime |
|---|---|---|
| `infra/bootstrap` | The Terraform state bucket and CloudTrail | Created once and kept; the state bucket cannot be destroyed by Terraform |
| `infra/main` | Network, documents bucket, ECR, secrets, log groups, IAM roles, and the demo-only instance and database | `terraform destroy` removes it completely; `terraform apply` rebuilds it from zero |
| `infra/modules` | `network`, `documents-bucket`, `registry`, `secrets`, `database`, `app-server`, `github-deploy-role` | Used by `infra/main` |

### Access without long-lived keys

There are no IAM users and no access keys in the account. Every identity gets temporary STS credentials:

| Identity | How it gets credentials | Allowed (and nothing else) |
|---|---|---|
| Root user | — | Has no password and no keys; root sign-in is switched off for the account |
| You | AWS sign-in with MFA, then `aws login`; Terraform uses the same session | The account's full-access role, inside the organization's guardrails (only allowed regions) |
| EC2 instance role | Instance profile; IMDSv2 only | S3 get/put/delete on `documents/deals/*`; read SSM parameters under `/property-deals`; pull from the 3 ECR repositories; write to the 3 log groups; the SSM agent's own actions for Run Command and Session Manager |
| GitHub Actions deploy role | OIDC; only for `repo:hayk003l@167113307/property-deals-api@1468495309:ref:refs/heads/main` (owner and repository with their GitHub IDs), sessions of at most 1 hour | Push to the 3 ECR repositories; find instances (`ec2:DescribeInstances`); `ssm:SendCommand` with `AWS-RunShellScript` only on instances tagged `App=property-deals`; read the command results |

Inside PostgreSQL there are three users, one per job:

| Database user | Used by | Can |
|---|---|---|
| `pd_admin` | `db-init` only | The RDS admin; creates the other two users and their grants |
| `property_deals_migrator` | `migrate` | Create and change tables in the `public` schema |
| `property_deals_app` | The API | `SELECT`, `INSERT`, `UPDATE`, `DELETE` on rows; no schema changes |

Guardrails: buckets block all public access and deny requests without TLS; storage, the database and the
instance disk are encrypted; the instance has no SSH port and no key pair (shell access is through SSM); the
monthly spend limit is 20 USD with alerts and automatic cost controls.

### Running a demo

The instance and the database are billed by the hour, so they exist only during a demo:
```
aws login --profile property-deals
$env:AWS_PROFILE = "property-deals"
cd infra/main
terraform apply -var demo_enabled=true    # about 6 minutes, mostly the database
terraform apply                           # afterwards: removes the instance, its IP and the database
```
After the demo is on, run the Deploy workflow from the Actions tab (or merge to `main`). It prints the address,
such as `https://13-48-0-10.sslip.io/swagger`. The same deploy also works from your machine with Git Bash:
`bash deploy/send-deploy.sh <image-tag>`. If every Run Command ends as `AccessDenied`, your `aws login` session is
older than the role's 12-hour limit: run `aws login` again.

Each demo starts with a new database filled with the same demo data as Development (see [Trying the API](#trying-the-api);
every demo user has the password `Password123!`). The data is fake and is deleted with the database when the demo
ends. Everything else (secrets, repositories, log groups, roles) stays and costs
almost nothing. The first setup of a new account is `infra/bootstrap` (`terraform init`, `terraform apply`), then
`infra/main`.

## What I would do in v2

v1 is built to be cheap (one small instance, only while demoing) and easy to explain. With real users I would change:

| Area | v1 | v2 |
|---|---|---|
| Compute | One EC2 instance with Docker Compose, deployed with SSM Run Command | ECS on Fargate: one service each for the API and the worker, rolling deploys with health checks, no servers to patch |
| Entry point | Caddy on the instance, an `sslip.io` name, one Availability Zone | An Application Load Balancer with an ACM certificate for a real domain in Route 53, and AWS WAF in front |
| Redis, RabbitMQ | Containers with local volumes on the same instance | ElastiCache for Redis and Amazon MQ for RabbitMQ, Multi-AZ |
| Database | Single-AZ `db.t4g.micro`, no backups, recreated for each demo | Multi-AZ, automated backups and point-in-time recovery, deletion protection, `SSL Mode=VerifyFull` with the RDS CA bundle, RDS Proxy |
| Private network | The instance sits in the public subnet so it can reach AWS APIs without a NAT gateway | Tasks in private subnets with VPC endpoints for ECR, S3, SSM and CloudWatch Logs, so no traffic leaves AWS |
| Secrets | Read from SSM at deploy time into environment variables | Secrets Manager with automatic rotation of the database passwords, injected by ECS |
| Observability | JSON logs with correlation IDs in CloudWatch | OpenTelemetry traces and metrics (W3C trace context instead of a custom header), CloudWatch alarms on errors and latency, dashboards |
| Delivery | Deploy straight to the only environment | A staging environment, manual approval for production, image signing and vulnerability gates in the pipeline |
| Notifications | A log line | Real e-mail with Amazon SES, user preferences, and templates |

## Status

- [x] Phase 0 – Setup
- [x] Phase 1 – Domain layer
- [x] Phase 2 – Persistence (EF Core, migrations, seed data)
- [x] Phase 3 – Application layer and API
- [x] Phase 4 – Authentication and authorization
- [x] Phase 5 – Documents with S3
- [x] Phase 6 – Cache, events and idempotency
- [x] Phase 7 – Testing and CI
- [x] Phase 8 – AWS infrastructure with Terraform
- [x] Phase 9 – Deployment and polish

## Decisions

Every design decision, the alternative and the reason are recorded in [DECISIONS.md](DECISIONS.md).
