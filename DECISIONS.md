# Decisions

Each entry: what was chosen, the alternative, and why.

## Phase 1 – Domain layer

### Rich domain model with private constructors and static `Create` methods
Entities have empty private constructors and are built only through `Create`, which validates input and sets state with object initializers. The alternative was public constructors or an anemic model with validation in services. With this design an invalid entity cannot exist, and EF Core can still use the private constructor.

### A deal's creator is always its listing agent
`Deal.Create` takes the listing agent's id and stores it as `CreatedBy`, and that agent is added as the first participant. The alternative was a separate creator who might not take part in the deal. Only agents create deals, and the agent who creates one is the one who lists it, so one id avoids a deal whose creator cannot see it.

### A property's price cannot change currency
`Property.ChangePrice` rejects a new price in a different currency. The alternative was to allow it and convert or simply overwrite. A currency change is almost always a data-entry mistake, and price-history events would compare amounts in different currencies, so the rule stays strict until a real use case appears.

### Rules that need other aggregates are enforced in handlers, not entities
`User.ChangeRole` does not know about deals, so it cannot block a role change for a user who is a participant in an open deal (rule 4a). That check belongs to the Application handler, which can query deals before calling `ChangeRole`. The alternative was loading deals into `User`, which would break aggregate boundaries.

### Exceptions per rule, each with a stable error code
Every broken rule throws its own exception (e.g. `InvalidDealStatusTransitionException`, code `deal.invalid_status_transition`), and plain input errors throw `DomainValidationException`. The alternative was one generic exception with a message. Stable codes let the API map errors to the right HTTP status (409, 400) and let clients rely on them; tests lock every code.

### Time is passed in, always UTC
Methods take `utcNow` instead of reading `DateTime.UtcNow`, and `Guard.EnsureUtc` rejects other kinds with `ArgumentException`. The alternative was reading the clock inside entities. Passing time in makes tests deterministic, and a non-UTC value is a programmer error, not user input, so it is not a domain validation error.

### S3 keys never contain the user's file name
Keys are `deals/{dealId}/{guid}{extension}` with a lower-case, allow-listed extension. The alternative was using the uploaded file name. User file names can collide, leak personal data, or contain path tricks; the original name is kept only as metadata.

### Domain events contain no secrets
`UserPasswordChangedEvent` carries only the user id, who changed it and when, never the hash. Events are written to the outbox and sent to RabbitMQ, so anything inside them leaves the database.

## Phase 2 – Persistence

### snake_case table and column names
`UseSnakeCaseNamingConvention` maps `ClosingDate` to `closing_date` and `Deals` to `deals`. The alternative was EF's default PascalCase names. PostgreSQL folds unquoted names to lower case, so PascalCase would force quotes around every name in raw SQL; snake_case is the PostgreSQL convention.

### Value objects as complex types
`Money` and `Address` are mapped with `ComplexProperty`, so their values become columns of the `properties` table (`price_amount`, `address_city`). The alternatives were owned types or separate tables. Value objects have no identity of their own, so they belong in their owner's row, and complex types keep value semantics without a hidden key.

### Enums stored as text
Enum columns store names such as `UnderContract`, limited to 32 characters. The alternative was storing integers. Text is readable in queries and logs, and reordering enum members can never silently change the meaning of existing rows.

### Delete behaviour follows aggregate boundaries
Only `participants → deals` cascades, because participants are part of the Deal aggregate. Every reference between aggregates (deal to property, document to deal, anything to user) is `Restrict`. The alternative was EF's default cascade on required relationships, which could delete history, such as activity logs, together with a deal.

### `DbSet` in the Application layer
`IAppDbContext` exposes `DbSet<T>`, so Application references EF Core. The alternative was a repository per aggregate. Handlers can then project queries straight to DTOs with `Select` and `AsNoTracking`, which the plan requires; a repository layer over EF would mostly forward calls.

### Outbox lives in Infrastructure
`OutboxMessage` moved from Domain to Infrastructure, and Application does not see it. The alternative was keeping it in Domain. The outbox is a delivery mechanism, not a business concept: Infrastructure will turn domain events into outbox rows when changes are saved.

### Migrations are applied by the CLI, never on application startup
Migrations run with `dotnet ef database update` locally, and later with a script or migration bundle in CI. The alternative was calling `Migrate()` when the API starts. That would require the app's database user to change the schema, while least privilege says the app user must not, and several instances starting at once could race.

### Development seed data goes through domain factories
`DevDataSeeder` builds users, properties, deals, documents and activity history with the same `Create` and state-machine methods the API uses, in one transaction, only in Development and only when the database is empty. The alternative was `HasData` in migrations, which needs fixed ids, bypasses domain rules and does not fit complex types. Seed data can therefore never break a business rule.

### SQL logging only in Development
SQL commands are logged at Information level, with parameter values, only in Development; production logs only EF warnings and errors. The alternative was the same logging everywhere. Parameter values include emails and password hashes, so they must never reach production logs.

## Phase 3 – Application layer and API

### Feature folders with CQRS through MediatR
Application code is grouped by feature (`Properties/`, `Deals/`), each use case in its own folder (`Commands/CreateDeal/` with command, handler and validator). Participants and activity live under `Deals/` because they belong to the Deal aggregate. The alternative was folders by kind (`Commands/`, `Handlers/`, `Validators/`). A change to one use case then touches one folder. MediatR pipeline behaviors add logging and validation to every request in one place; its licence key is read from user secrets, never committed.

### FluentValidation is the only source of input rules
Every command and query has a validator, run by a pipeline behavior before the handler. MVC's implicit `[Required]` on non-nullable reference types is switched off, so rules are not split between attributes and validators. Default messages are kept; custom messages are written only for `Must(...)` and conditional rules, where the default would be unclear. Validation checks the shape of input; business rules stay in the domain and are never repeated in handlers, so the two cannot drift apart.

### Every error is RFC 9457 Problem Details with a stable `code`
`GlobalExceptionHandler` maps exceptions to statuses: validation → 400, not found → 404, forbidden → 403, business rule or conflict → 409, unique violation → 409 `conflict.duplicate`, anything else → 500 `server.error` (logged, no details returned). Requests that fail before validation (unreadable JSON, a bad enum in the query string) use the same shape through `InvalidModelStateResponseFactory`, with camelCase keys and `code: "validation.failed"`, and System.Text.Json messages are not echoed because they contain internal type names. The alternative was ASP.NET's default responses, whose shape differs by where the error happened. Clients get one format and can switch on `code`.

### URL-segment API versioning
Routes are `api/v{version}/...`, with one OpenAPI document per version. The alternatives were a header or a query parameter. The version is visible in logs, links and Swagger, and caches treat versions as different URLs. `CreatedAtAction` passes both `id` and `version` so the `Location` header points to the same version.

### Identity comes from claims through `ICurrentUser`; a temporary header scheme fills them
Handlers read the user id and role from `ICurrentUser`, which reads claims. Until Phase 4, `DevHeaderAuthenticationHandler` builds those claims from an `X-User-Id` header after checking the user exists. The alternative was passing the user id in request bodies. Handlers never trust client-sent identity, and switching to JWT in Phase 4 changes only the authentication scheme, not one handler. Phase 4 did exactly that: the header scheme was removed, and no handler changed.

### Time comes from `TimeProvider`
Handlers take `TimeProvider` and pass `GetUtcNow().UtcDateTime` into the domain. `.DateTime` is never used: it has `Kind = Unspecified` and fails `Guard.EnsureUtc`. The alternative was `DateTime.UtcNow`. Tests can then use a fake clock.

### The activity log is written from domain events when changes are saved
`AppDbContext.SaveChangesAsync` collects domain events from tracked aggregates, saves, maps the events to `ActivityLog` rows, and saves again, inside one transaction (joining the caller's transaction if there is one). The alternative was each handler writing its own log rows. A handler cannot forget to log, a failed change writes no log row, and the history uses user ids, not personal data.

### A deal you cannot see returns 404; a deal you can see but not change returns 403
Non-participants and unknown ids get the same 404 body, so the API never confirms a deal exists to someone outside it. A participant who lacks the right role gets 403, because they already know the deal exists. The alternative was 403 for every permission failure, which leaks which deal ids exist.

### Admins can read every deal but cannot change them
Read visibility is defined once in `VisibleTo(ICurrentUser)`: admins see all deals, everyone else only deals they take part in. That is why `myRole` in the deal list is nullable. Changes go through `GetForListingAgentAsync`, which admins never pass because they are not participants. The alternative was admins having full write access, which would put changes in a deal's history from someone who is not part of it.

### Only the listing agent changes a deal; the check runs in the handler
Status changes and adding or removing participants are allowed only for the deal's listing agent, checked by `GetForListingAgentAsync` (404, then 403). The alternative was `[Authorize(Roles = "Agent")]`. Being an agent is not enough: the rule depends on the user's role in this particular deal, which only the handler can know.

### Adding a participant returns 204, not 201
`POST /deals/{id}/participants` returns 204. A 201 would need a `Location` header, and there is no endpoint for a single participant. The updated participant list is available from `GET /deals/{id}`.

### Activity of a hidden deal returns 404, not an empty page
`GET /deals/{id}/activity` first checks the deal is visible, then pages the log newest first, with `Id` as a tiebreaker for events saved at the same moment. Filtering the log by deal id alone would answer `200 []` for someone else's deal, which differs from the 404 that `GET /deals/{id}` returns.

### List queries: filter, sort with a tiebreaker, project, then page
Every list query filters, sorts with `Id` as the last sort key, projects to a DTO with `Select`, and pages with `Skip`/`Take` in SQL. Sorting is limited to an allowlist so an unknown value is a 400, not a 500, and price filters require a currency because amounts in different currencies cannot be compared. Without the tiebreaker, rows with equal sort values could appear on two pages or none.

### Sorting by an enum in SQL needs an explicit `CASE`
Enums are stored as text (Phase 2), so `OrderBy(p => p.Role)` sorts alphabetically in the database. Participants are ordered with a conditional expression that EF translates to `CASE`, keeping the domain order: ListingAgent, BuyerAgent, Buyer, Seller.

### One open deal per property is guaranteed by a partial unique index
`ux_deals_property_id_open` is unique on `property_id` only for rows whose status is not Closed or Cancelled. `CreateDealHandler` still checks first, so the normal case gets a clear message; the index is the guarantee when requests race. The alternative was the handler check alone, which two parallel requests can both pass: in a test with six parallel requests, five passed the check and only the index stopped them. A violation of this specific index is mapped to the same `deal.property_has_open_deal` code, so clients see one error either way. Closed and Cancelled are final states, so a deal can never re-open and break the index later. The plain `property_id` index is kept by name, because EF would otherwise treat the partial index as covering the foreign key and drop it.

### The case-insensitive city filter has an expression index created in the migration
The filter runs `WHERE lower(address_city) = @city`, which a normal index on `address_city` cannot serve. `ix_properties_lower_address_city` indexes `lower(address_city)` and is created with raw SQL in the migration, because EF's model cannot describe an expression index. The alternatives were a `citext` column or storing a lower-cased copy of the city. The expression index changes no data and no mapping; the cost is that the EF model does not know about it, so `PropertyConfiguration` points to the migration in a comment.

### Optimistic concurrency through PostgreSQL's `xmin`
`Deal` and `Property` map a `uint` row version to the `xmin` system column, which PostgreSQL changes on every update, so EF adds `WHERE xmin = @original` to each update and no column is added to the tables. A lost update becomes `DbUpdateConcurrencyException`, mapped to 409 `conflict.concurrent_update`; the client reloads and retries. The alternatives were last-write-wins, or a version column the application increments. Without it, two status changes made from the same loaded state would both succeed, and the second would skip the transition check against the real current status. The limit: adding or removing a participant only changes the `participants` table, not the deal row, so it does not change the deal's `xmin`; the unique `(user_id, deal_id)` index covers the race that matters there.

## Phase 4 – Authentication and authorization

### Short-lived JWT access tokens with rotating refresh tokens
Login returns a JWT access token valid for 15 minutes and a refresh token valid for 7 days. The alternatives were server-side sessions with a cookie, or one long-lived JWT. A JWT needs no database lookup per request, which suits an API used by other clients; keeping it short limits how long a stolen token works, because an access token cannot be revoked before it expires. The refresh token is the part that can be revoked, so a session can end without waiting days.

### Refresh tokens are stored only as SHA-256 hashes
The client gets 64 random bytes as Base64Url text; the `refresh_tokens` table stores only the SHA-256 hash in hex. The alternatives were storing the token itself, or hashing it with PBKDF2 like a password. A leaked table then contains nothing that can be used to log in. A fast hash is enough because the token has 512 random bits and cannot be guessed, and the hash must be deterministic so the stored row can be found by hashing what the client sends; a salted password hash would make that lookup impossible.

### Rotation with reuse detection by token family
Every refresh revokes the presented token, records which token replaced it, and issues a new one in the same family; each login starts a new family, so each device has its own session. Presenting a token that is already revoked means it was copied, so the whole family is revoked and a warning is logged with the user and family ids, never the token. The alternative was reusable refresh tokens, where a stolen token keeps working until it expires. Two parallel refreshes of the same token cannot both succeed: `xmin` on `refresh_tokens` makes the second save fail.

### Refresh failures look identical, and the user comes from the stored token
An unknown, revoked, reused or expired refresh token, or one whose user no longer exists, all return 401 `auth.invalid_refresh_token` with the same message. Different answers would tell an attacker which tokens were once valid. The refresh request has no user id: the user is always the one the stored token belongs to, and their current role is read again, so a role change reaches the next access token.

### Passwords use ASP.NET Core Identity's `PasswordHasher` behind `IPasswordHasher`
Only `PasswordHasher<TUser>` from `Microsoft.Extensions.Identity.Core` is used, not the rest of Identity: PBKDF2 with a versioned hash format. The alternatives were BCrypt or Argon2 through a third-party package. It is maintained by Microsoft, and because each hash records its own format, a hash made with older settings still verifies and is replaced by a new one at the next login. `IPasswordHasher` has its own result enum, so Application does not depend on Identity, and a corrupted hash means a failed login, not a 500. Registration requires 8–128 characters with no composition rules; login only requires a non-empty password up to 128 characters, so an older, shorter password gets "invalid credentials" instead of a lesson in the current rules.

### Login does not reveal which emails have accounts
A wrong password and an unknown email return the same 401 `auth.invalid_credentials` with the same message. For an unknown email the handler still verifies the password against a dummy hash, so both answers take the same time (about 65 ms each when measured). The alternative, answering "unknown email" quickly, lets anyone check which addresses are registered. Registration itself does reveal it through 409 `user.email_taken`; that is accepted because a sign-up form has to say so.

### Registration always creates a Client
The register request has no role field, and an extra `role` in the body is ignored. The alternative, choosing a role at sign-up, would let anyone make themselves an Agent or Admin. Agents and admins are created another way (for now, the seed data).

### Token validation is strict and shares its names with token creation
The API validates issuer, audience, signing key and lifetime, accepts only HS256 (so a token claiming `alg: none` or another algorithm is rejected), and allows 30 seconds of clock skew instead of the default 5 minutes, which would stretch a 15-minute token to 20. `MapInboundClaims` is off and `RoleClaimType` is `role`, so `[Authorize]` and `ICurrentUser` read the same `sub` and `role` claims that `TokenService` writes; both sides take the key from `JwtOptions.CreateSigningKey()` and the names from `JwtClaimNames`, so they cannot drift apart. The signing key comes from user secrets in development and from SSM Parameter Store in production (Phase 8), never from `appsettings.json`, and `JwtOptions` is validated at startup so a missing or short key stops the app instead of failing at the first login.

### Deny by default, with named policies
A fallback policy requires an authenticated user on every endpoint that does not say otherwise; only the `/auth` controller is `[AllowAnonymous]`, and the OpenAPI document is opened explicitly in Development. The alternative was relying on every controller to remember `[Authorize]`, where a forgotten attribute makes an endpoint public. Role rules are named policies (`CanCreateProperty`: Agent or Admin; `CanCreateDeal`: Agent) defined in one place instead of role strings in attributes, so changing who may do something does not touch controllers. Rules that depend on a particular deal stay in the handlers (Phase 3).

### A policy refusal is Problem Details with `auth.forbidden`
`ProblemDetailsAuthorizationResultHandler` turns a 403 from a policy into the same Problem Details shape as every other error, with `code: "auth.forbidden"`. The default was a bare "Forbidden" with no code. A missing or invalid token stays a plain 401 with `WWW-Authenticate: Bearer`, which already tells the client what to do.

### The authentication endpoints are rate limited
All four `/auth` endpoints share a fixed window of 10 requests per minute per IP address; the 11th gets 429 `auth.too_many_requests` with `Retry-After`. The alternative was no limit, which makes guessing passwords cheap. The limit is read from configuration so tests can change it. Behind a load balancer every request would appear to come from the balancer's address, so forwarded headers have to be configured when the API is deployed (Phase 8).

### Refresh tokens are deleted with their user
`refresh_tokens.user_id` cascades on delete, an exception to the Phase 2 rule that references to users are `Restrict`. That rule protects history such as deals and activity logs. Refresh tokens are not history but login credentials, and they must not outlive the account they belong to.

### The status change has its own route
`PATCH /deals/{id}` became `PATCH /deals/{id}/status`, as in the plan's endpoint table. The body only ever changes the status, so the route says what it does and leaves `PATCH /deals/{id}` free for other fields later. The old route now returns 405.

### Integration tests run against real PostgreSQL with Testcontainers
`PropertyDeals.Api.IntegrationTests` runs the whole API with `WebApplicationFactory` against a throwaway PostgreSQL container, with the real migrations applied by the test fixture. The alternative was EF Core's in-memory provider, which has no partial unique index, no `xmin`, no expression index and no transactions, so the rules most worth testing would not exist. Most tests create tokens directly through the app's `ITokenService` instead of logging in, which keeps them fast and away from the rate limit; login, refresh and logout have their own end-to-end tests. Each test creates its own users with unique emails, so tests do not depend on each other and no database reset is needed. The Application handler tests do use the in-memory provider, because they test handler logic, not database behaviour.

## Phase 5 – Documents with S3

### The API hands out pre-signed URLs and never streams files
Uploading and downloading go straight between the client and S3 through URLs the API signs; the API only keeps the metadata. The alternative was sending files through the API as multipart uploads and streamed downloads. That would hold large requests open, use the API's memory and bandwidth, and put file handling in the same process as everything else. `IFileStorage` has no method that takes or returns file bytes, so streaming through the API cannot be added by accident. Both URLs expire after 5 minutes.

### Upload is three steps: request, PUT, complete
The client asks for an upload URL, which creates the document as `PendingUpload`; puts the file to S3; then calls `complete`, where the API reads the object's real size from S3 and marks the document `Uploaded`, which writes the activity log row. The alternative was trusting the client to report a finished upload, or reacting to S3 event notifications. S3 does not tell the API that an upload finished, and the size reported by a client cannot be trusted; asking S3 directly is the only reliable source. Uploads that are started and never completed stay `PendingUpload`; cleaning them up (a background job or an S3 lifecycle rule) is left for later phases.

### The server chooses the key and the content type, and signs the content type into the upload URL
The S3 key is `deals/{dealId}/{guid}{extension}` (Phase 1), and the content type comes from an allow-list keyed by the extension (`.pdf` → `application/pdf`). The upload URL is signed for that content type, so S3 rejects a PUT with any other `Content-Type`; a "contract.pdf" cannot be stored as `text/html`. The alternative was accepting the content type the client sends. Download URLs override the response's `Content-Disposition` to `attachment` with the original file name (an ASCII fallback plus the RFC 6266 `filename*` form for any other characters), so browsers save files instead of displaying them.

### The size limit is checked when the upload is completed
A pre-signed PUT cannot limit the size of what is uploaded. `complete` reads the size from S3, and `Document.MarkUploaded` rejects an empty file or one over 10 MB with `document.invalid_size`, mapped to 400; the handler then deletes the object, so a rejected file does not stay in the bucket. The alternative was a pre-signed POST with a size condition, which needs a form upload instead of a plain PUT and a second signing scheme. A file over the limit can sit in the bucket until `complete` is called; that is accepted because the bucket is private and the abandoned-upload cleanup will remove it too.

### Deleting a document removes the row first, then the file
The document is marked `Deleted` and saved, which writes the activity row, and then the S3 object is deleted; if deleting the object fails, a warning is logged and the request still succeeds. The other order could leave a row that says `Uploaded` pointing at a file that no longer exists, which users would see as broken downloads. A leftover object with no row is invisible to users and can be cleaned up later.

### Who may do what with documents
Any participant may upload; only the uploader may complete their own upload; the uploader or the deal's listing agent may delete. Participants and admins may list and download, matching who can read the deal. Someone outside the deal gets 404 on every document endpoint, as for deals; a participant without the right gets 403 `document.forbidden`. Documents of Closed or Cancelled deals cannot be added or deleted (409 `deal.not_editable`): they are the record of a finished deal. Every lookup filters by both the document id and the deal id from the route, so changing the deal id cannot reach another deal's document. A pending or deleted document returns 404 on download.

### Document lists are not paged
`GET /deals/{id}/documents` returns all uploaded documents of the deal, newest first. A deal has a few dozen documents at most, so paging would add parameters without a benefit. This can change to the paged shape used elsewhere if deals ever carry many more files.

### LocalStack 4.12.0 is the local S3, pinned
The plan named MinIO or LocalStack. MinIO no longer publishes free container images (Docker Hub returns "repository does not exist"), and current LocalStack releases refuse to start without a paid licence token. LocalStack 4.12.0 is the last free release that runs S3 without a token, so it is pinned in Docker Compose and in the Testcontainers fixtures. `S3_SKIP_SIGNATURE_VALIDATION=0` makes it check signatures and expiry like real S3. Its limits are accepted for local use: it does not enforce bucket privacy (an unsigned request still succeeds), and it keeps no data across restarts, which is why a one-time container creates the bucket after `docker compose up` and the API creates it in Development if it is missing. Creating buckets is never part of `IFileStorage`; on AWS the bucket comes from Terraform with encryption and its policies (Phase 8).

### Access keys only for local S3; the instance role on AWS
`StorageOptions` accepts an access key and secret only as a pair, and only LocalStack's `test`/`test` is ever configured (in `appsettings.Development.json`, as it is not a secret). Without keys, the S3 client uses the AWS SDK's default credential chain, which on EC2 is the instance role with temporary credentials (Phase 8). The alternative, an IAM user's long-lived keys in configuration, is what the project's access-management design rules out. The client is built in one place, `AmazonS3ClientFactory`, which also sets path-style addressing and the signing region for a custom endpoint, and turns off the SDK's default request checksums, which would otherwise be part of a pre-signed PUT and break ordinary uploads.

### Existing document rows were filled in by the migration
Adding `content_type` and `created_on_utc` as required columns would have given existing rows an empty content type and the year 1. The migration fills the content type from the key's extension, sets the creation time (and the upload time of uploaded documents) to the moment of the migration, and leaves the size empty, because it was never measured. A migration must leave existing data valid, not only create the schema.

## Phase 6 – Cache, events and idempotency

### Integration events live in a dependency-free `Contracts` project
`DealStatusChangedIntegrationEvent`, its routing key `deal.status_changed` and the exchange name are in `PropertyDeals.Contracts`, which references nothing and is shared by the API and the notification worker. The domain event `DealStatusChangedEvent` stays inside the API; `OutboxMessageMapper` translates it into the integration event. The alternative was publishing domain events directly, which would make the worker depend on the Domain project and turn every change to a domain event into a breaking change for consumers. The integration event uses the domain event's id as its `EventId` and as the outbox row id, so one change has one id everywhere.

### Events are written to the outbox in the same transaction as the change
When a deal's status changes, `AppDbContext.SaveChangesAsync` saves the deal, then adds the activity log row and the outbox row in a second save inside the same transaction. Either all three are committed or none is. The alternative was publishing to RabbitMQ from the handler after saving, which loses the event if the process stops between the two steps, or publishes an event for a change that was then rolled back.

### The outbox publisher waits for confirms and retries with back-off
`OutboxBackgroundService` polls every 2 seconds and hands batches of 20 to `OutboxProcessor`, which locks them with `FOR UPDATE SKIP LOCKED` so several API instances never publish the same row. A row is marked processed only after RabbitMQ confirms it (publisher confirms), and messages are published as `mandatory` and persistent, so a message that no queue would receive counts as a failure. On the first failure the batch stops, keeping messages in order, and the row's next attempt is set to 2, 4, 8 … seconds later, up to 5 minutes. There is no maximum number of attempts: a broker outage of any length ends with the message delivered, not dropped. The publisher has automatic recovery turned off and reconnects on its next call, because the outbox already is the retry mechanism. Each message's `MessageId` is the outbox id.

### Delivery is at-least-once; the worker removes duplicates by message id
A crash between publishing and marking the row processed sends the message again, so consumers must expect duplicates. The worker stores `notifications:deal-status-changed:{messageId}` in Redis for 7 days after it has sent the notification, and skips any message whose id is already there. The key is written after sending, so a crash between the two sends the notification twice rather than never. An earlier design also took a short "processing" lock in Redis; it was dropped because a crash while holding the lock made every redelivery look like a duplicate in progress and pushed the message to the dead-letter queue.

### The worker's queue: quorum, a delivery limit, and a dead-letter queue
`notifications.deal-status-changed` is a durable quorum queue bound to the topic exchange `property-deals.events`. A failed message is returned to the queue (`nack` with requeue) and retried; `x-delivery-limit` is 5, which in RabbitMQ 4 counts redeliveries, so a message is tried 6 times and then moved to `notifications.deal-status-changed.dead-letter`. Dead-lettering is `at-least-once` (with `reject-publish` overflow, which that mode requires), so a message is not lost on its way to the dead-letter queue. A message that cannot be read, or has no message id, goes to the dead-letter queue at once instead of being retried 6 times. The worker takes 10 messages at a time (prefetch) and acknowledges manually. Its connection uses automatic recovery and keeps retrying every 5 seconds while RabbitMQ is unreachable at startup.

### RabbitMQ runs on ports 5673 and 15673 locally
A RabbitMQ Windows service on the development machine already holds the standard ports 5672 and 15672, so Docker Compose maps the container to 5673 (AMQP) and 15673 (management UI). The container has a fixed hostname, because RabbitMQ stores its data under the node name and would otherwise start empty after the container is recreated. The user name is in `.env`; the password is in `.env` for the container and in user secrets for the API and the worker.

### Property reads use cache-aside in Redis; deals are not cached
`GET /properties/{id}` and `GET /properties` read Redis first and fall back to the database, then store the result: details for 10 minutes, lists for 2 minutes. A property that does not exist is not cached, so a property created a moment later is found at once. Deals are not cached: each user sees only their own deals, and a shared cache entry could show one user's deals to another. Keys include `v1` so that a change to `PropertyDto` can switch to `v2` instead of reading old entries in the wrong shape. `ICache` is in the Application layer, `RedisCache` in Infrastructure.

### Lists are invalidated by a version number, not by deleting keys
A list can be cached under any combination of filters, sort and page, so there is no way to find "every cached list that contains this property". Each list key includes the value of `properties:list-version`, and creating a property increments it with Redis `INCR`; every later request builds keys with the new version, and the old entries expire on their own. The filters in the key are normalised the same way as the query (city in lower case, country and currency in upper case, a blank filter treated as none) and hashed with SHA-256, so `city=OSLO` and `city=oslo` share one entry. There is no property update or delete endpoint yet; when one is added it must remove the details key and increment the version.

### The cache never fails a request
Every `RedisCache` method catches Redis failures and timeouts, logs a warning, and acts as if the cache were empty; a value that is not valid JSON is treated the same way. The multiplexer is configured with `BacklogPolicy.FailFast` and 500 ms timeouts, so with Redis down a request goes to the database in milliseconds instead of waiting for a connection. The cost is that if Redis is down when a property is created, the version increment is lost and lists can be up to 2 minutes out of date, which is why list entries live only 2 minutes. When no Redis connection string is configured, `NoCache` is registered instead. Local connection strings use `127.0.0.1`, not `localhost`: `localhost` resolves to IPv6 `::1` first, Docker publishes the port only on IPv4, and the refused IPv6 attempt took the whole connect timeout on Windows.

### `Idempotency-Key` on `POST /deals`, handled by an action filter
A client that sends the same `Idempotency-Key` again gets the saved response (status, body and `Location`, with `Idempotency-Replayed: true`) and the handler does not run. Without it, a client whose response was lost and who retries gets 409 "property already has an open deal" and cannot tell whether its own request worked. The header is optional. It is handled by `IdempotencyFilter` in the API layer, because it is about headers, status codes and saved responses; the MediatR handler is unchanged. The filter is generic (`[ServiceFilter<IdempotencyFilter>]`), so `POST /properties` can use it later. It runs after authorization and model validation, so a 401, 403 or invalid body never touches Redis.

### Idempotency records: per user, fingerprinted, and only for successes
The key is `idempotency:{controller}:{action}:{userId}:{key}`, so two users with the same key never see each other's responses. The first request takes the key atomically with Redis `SET NX` and a 60-second lifetime, which is the only protection needed against parallel requests, across all API instances; a second request while the first runs gets 409 `idempotency.in_progress` with `Retry-After: 1`. The record stores a SHA-256 of the request arguments: the same key with a different body is a client bug and gets 422 `idempotency.key_reused`. Only 2xx responses are kept, for 24 hours; after a 4xx, a 5xx or an exception the key is deleted, so the client can correct the request and retry with the same key. A key must be 1–100 characters (400 `idempotency.invalid_key`). The store is separate from `ICache` because it needs an atomic "set if missing" and treats failures as a decision, not as a cache miss.

### Idempotency fails open when Redis is down
If Redis cannot be reached, the filter logs a warning and runs the request without idempotency. The alternative, refusing with 503, would make `POST /deals` depend on Redis. Failing open is safe here because the database's one-open-deal-per-property index still prevents a duplicate deal; a retry then gets 409 instead of the replayed 201.

### Messaging and Redis are tested against real containers
The integration tests start Redis next to PostgreSQL and LocalStack and run with the real cache and idempotency store. The "done when" rule of this phase has its own test: a status change is made, RabbitMQ is stopped, the outbox fails and schedules a retry, RabbitMQ is started again, and the test checks that exactly one message arrives with the outbox id as its `MessageId`. That RabbitMQ container has a fixed host port so the publisher can reconnect after the restart, and the test moves time forward with its own `TimeProvider` instead of waiting for the back-off. The worker has its own test project that runs the real consumer against RabbitMQ and Redis containers: a message is sent once, a duplicate is skipped, unreadable messages are dead-lettered at once, and a failing message is tried 6 times and then dead-lettered.
