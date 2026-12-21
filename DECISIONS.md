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

## Phase 7 – Testing and CI

### Handler unit tests mock the edges, not the database queries
Handler tests replace `ICurrentUser`, `ICache` and `IFileStorage` with Moq, which lets a test check calls that have no visible result, such as "the cache was never written" or "the list version was incremented once, after saving". The current user is a strict mock, so a handler that reads the user without the test setting it fails. The database is not mocked call by call: command handlers run on EF Core's in-memory provider with the real `AppDbContext`, so a test also sees the activity log and outbox rows that `SaveChanges` writes. The in-memory provider cannot load complex types such as `Address` and `Money`, so the handlers that read properties run on a Moq `IAppDbContext` whose `DbSet`s are MockQueryable lists; the handler's LINQ, including async calls, then runs over plain objects. Rules that depend on PostgreSQL itself (indexes, `xmin`, `FOR UPDATE SKIP LOCKED`) stay in the integration tests.

### A vulnerable transitive package is pinned in the lowest project that pulls it in
The NuGet audit failed the build when advisories were published for `Microsoft.Extensions.Identity.Core` 10.0.15 and `Microsoft.Bcl.Cryptography` 10.0.2. All .NET 10 packages moved together to the 10.0.16 servicing release, because mixing 10.0.15 and 10.0.16 causes downgrade errors. `Microsoft.Bcl.Cryptography` comes in through `Microsoft.IdentityModel.JsonWebTokens`, used directly and by MediatR, and even its newest version still asks for 10.0.2; so `PropertyDeals.Application`, the lowest project that pulls it in, references 10.0.16 directly, and every project above it gets the patched version. The direct reference can go when `JsonWebTokens` depends on a patched version. Audit warnings stay errors (`TreatWarningsAsErrors`), so CI reports new advisories on the next push.

### Multi-stage images on Alpine, running as a non-root user
Each app has a Dockerfile with a build stage on the .NET SDK image and a runtime stage with only the published files. The project files are copied and restored before the source, so a code change reuses the restore layer. The runtime images are Alpine (`aspnet` for the API, `runtime` for the worker, which does not use ASP.NET Core) and run as the built-in `app` user (uid 1654) on port 8080. The alternative, Microsoft's "chiseled" images, are smaller and have no shell, but then `HEALTHCHECK` cannot call the API. Alpine runs .NET without ICU, which is fine because the code compares and formats with the invariant culture. `.dockerignore` keeps `bin`, `obj`, `.git`, tests and `.env` out of the build.

### Liveness and readiness are separate, and readiness checks only PostgreSQL
`/health/live` runs no checks and answers while the process is up; `/health/ready` checks that PostgreSQL can be reached. Both allow anonymous access and are outside `/api/v1`, because they are for infrastructure. Redis and RabbitMQ are not part of readiness: the API keeps working without them (the cache and idempotency fail open, and the outbox keeps messages until RabbitMQ is back). If they were included, a Redis restart would take a healthy API out of service.

### The apps in Docker Compose are behind a profile
`docker compose --profile app up -d --build` starts the whole system: the dependencies, a one-time migration container, the API and the worker. Without the profile, `docker compose up -d` still starts only the dependencies, for running the API and worker from an IDE; starting containerised copies by default would put two workers on the same queue. In Compose the API runs as Development, which gives Swagger, demo data and the bucket; it is a local demo of the whole system, and the Production setup comes with AWS. Every setting comes from environment variables (`RabbitMq__HostName` for `RabbitMq:HostName`), which override `appsettings.Development.json`, and the containers use the internal ports (`postgres:5432`, `rabbitmq:5672`, `redis:6379`). The host port is `API_PORT`, 8080 by default, because 8080 is often already taken.

### Migrations run from an EF Core bundle in a one-time container
The API Dockerfile has a `migrations` target: a self-contained `efbundle` executable for Alpine (`--target-runtime linux-musl-x64`) on the smallest base image. Compose runs it as `migrate` before the API, and the API starts only if it exits successfully. This keeps the Phase 2 rule that migrations never run on application startup, where several instances would race and the app would need permission to change the schema; Phase 9's deployment reuses the same image. Building the bundle needs a restore for that runtime, and a placeholder connection string, because EF runs the API's `Program` once to create the `DbContext` without connecting; at run time the bundle reads the real connection string from the environment.

### Pre-signed URLs from containers use `localhost.localstack.cloud`
A pre-signed URL includes the host name in its signature, so the API and the browser must use the same address for S3. Inside Compose LocalStack is `localstack`, which a browser cannot open, and `host.docker.internal` resolves on Windows to the machine's network address, where LocalStack is not published. `localhost.localstack.cloud` resolves to `127.0.0.1` through public DNS, and a network alias on the `localstack` service makes the same name point to the container inside Compose, so one URL works for both without code changes.

### CI builds, tests and builds the images; a ruleset blocks merging a red build
`ci.yml` runs on every push and pull request with a read-only token. `build-and-test` restores, builds in Release and runs all five test projects, including the Testcontainers ones, because GitHub's Ubuntu runners have Docker; test results are uploaded even when tests fail. `docker-images` runs only after it passes and builds the API, migrations and worker images without pushing them, with a separate layer cache per image; pushing to a registry comes in Phase 9 with OIDC instead of stored keys. A failing workflow alone does not stop a merge, so a ruleset on `main` requires a pull request and both checks to pass.

## Phase 8 – AWS infrastructure with Terraform

### The account comes from AWS's new account setup, so some bootstrap steps look different
The account was created through AWS's newer sign-up, which manages accounts as "projects" inside an organization AWS runs. That changed three bootstrap steps of the plan. The root user has no password and no keys (root sign-in is switched off centrally), which is stronger than root with MFA. Humans sign in with an AWS sign-in that has MFA and then use the account's full-access role through Identity Center, instead of permission sets we create; the organization's guardrail policy (an SCP) applies on top and cannot be changed from the account. The budget is the project's monthly spend limit of 20 USD (the minimum) with alerts at 50/75/90% and all three automatic cost controls on (stop new launches, pause idle resources, pause the biggest costs); it covers the whole account. The account has no free credits, which made cost control the first step.

### `eu-north-1`, because the guardrail policy blocks other regions
The plan suggested `eu-central-1`, but the organization's guardrail policy denies it with an explicit deny, while `eu-north-1` (Stockholm) works and has everything needed. Everything runs there. The policy also denies requests without a region, which is why the IAM policy simulator needs `aws:RequestedRegion` as context to give real answers.

### No access keys anywhere
There are no IAM users. Terraform and the CLI use `aws login`, which turns the console sign-in into a temporary session; the profile name is not in the Terraform code, so whoever runs it brings their own credentials. The instance gets temporary credentials from its instance profile, and GitHub Actions from OIDC. Every identity in the README's IAM table uses short-lived STS credentials.

### Terraform state in S3 with native locking, bootstrapped in two phases
`infra/bootstrap` creates the state bucket with local state, then moves its own state into that bucket (`terraform init -migrate-state`). The bucket is versioned (old versions kept 90 days), encrypted with SSE-S3, private, TLS-only and protected by `prevent_destroy`. Locking uses S3's lock file (`use_lockfile`, Terraform 1.10+) instead of a DynamoDB table. Bootstrap and the rest are separate stacks with separate state keys, so destroying `infra/main` can never remove the state or the audit trail. SSE-S3 instead of a customer-managed KMS key: a KMS key costs about 1 USD a month and adds nothing for a one-person project.

### Bucket ARNs are built from their names so policies are reviewable in the plan
Referring to `aws_s3_bucket.x.arn` made every bucket policy show as "known after apply", so it could not be reviewed before applying. S3 ARNs are predictable (`arn:aws:s3:::<name>`), so the policies use ARNs built from the bucket names and appear in full in `terraform plan`. The plan's rule "review every IAM policy line by line, then apply" depends on that.

### CloudTrail for all regions with its own bucket and log file validation
One trail records management events in every region (including global services such as IAM and STS), with log file validation so logs can be proven unchanged. Its bucket allows writes only from this trail (`aws:SourceArn`) and only under `AWSLogs/<account>/`, and keeps logs 365 days. Data events (S3 object reads and writes) are not enabled because they are billed per event; the first trail's management events are free.

### The instance and the database exist only during a demo
`demo_enabled` (default `false`) controls the EC2 instance, its Elastic IP and the RDS database, the only parts billed by the hour. `terraform apply -var demo_enabled=true` creates them in about 6 minutes; a plain `terraform apply` removes them, so forgetting the variable removes a forgotten demo instead of leaving it running. The network, buckets, repositories, secrets, log groups and roles stay; they cost nothing or a few cents. The database has no backups and no final snapshot: each demo starts empty and is filled by the migrations and seed data at start-up. Stopping RDS instead was rejected because a stopped database still bills for storage and AWS starts it again after 7 days.

### Network: one public subnet, private database subnets, no NAT gateway
The instance is in a public subnet with an Elastic IP; the database is in two private subnets (RDS requires two zones) whose route table has only the local route. A NAT gateway and a load balancer are left out because they bill by the hour and nothing needs them. The app security group allows 443 and 80 in (80 for the HTTPS redirect and certificate validation in Phase 9) and only 443, 80 and 5432 to the database group out; the database group allows 5432 only from the app group and nothing out. There is no port 22 and no key pair; shell access is through SSM Session Manager. The VPC's default security group is emptied so nothing can use it by accident.

### Secrets are generated by Terraform and stored as SSM SecureString parameters
The database admin, app and migrator passwords, the JWT signing key and the RabbitMQ password are random values in SSM Parameter Store under `/property-deals/` as `SecureString` with AWS's managed key, which is free. The values are also in the Terraform state; that is accepted because the state bucket is private, encrypted, TLS-only and readable only by the admin role. Terraform's newer ephemeral and write-only values could keep them out of the state entirely; that is a possible next step. Secrets Manager was not used because it costs per secret per month and its rotation is not needed here.

### The instance role does not use `AmazonSSMManagedInstanceCore`
The first version attached AWS's managed policy for the SSM agent. Testing from inside the instance showed it could read any parameter in the account, because that managed policy allows `ssm:GetParameter` on `*`, which made the role's narrow `/property-deals/*` statement meaningless. The role now lists only the actions the SSM agent needs for Run Command and Session Manager, and a parameter outside `/property-deals` is denied. The rest of the role: S3 get, put and delete only under `deals/` in the documents bucket (delete is needed for deleted and oversized documents), pull from the three repositories (`ecr:GetAuthorizationToken` only works on `*`), and create streams and write events in the two log groups.

### The instance: IMDSv2 with a hop limit of 2, standard CPU credits, encrypted disk
Instance metadata requires session tokens (IMDSv2), which blocks the classic SSRF attack on the credentials endpoint. The hop limit is 2 because the containers reach the metadata service through Docker's network, one hop further than the host; with the default of 1 the app in a container could not get the role's credentials. CPU credits are `standard` because t3's default `unlimited` mode bills extra when the CPU stays busy. The disk is gp3 and encrypted. The image is the latest Amazon Linux 2023 for x86, matching the `linux-musl-x64` images, and later image releases are ignored so they do not replace a running instance.

### Three ECR repositories with immutable tags
The plan named one repository, but there are three images (API, migrations and worker), so there are three repositories and both roles are limited to those three ARNs. Tags are immutable, so a tag always means the same image; Phase 9 tags images with the git commit SHA. Images are scanned on push, untagged images expire after a day, and only the 10 newest are kept. Repositories and the documents bucket can be destroyed with their contents, so `terraform destroy` is complete; the state and CloudTrail buckets cannot.

### The documents bucket has no CORS rule yet
CORS only matters when JavaScript in a browser uploads directly to S3; there is no frontend, and curl, Postman and server code ignore CORS. The module creates a rule (GET and PUT, the `Content-Type` header) only when `document_cors_allowed_origins` lists an origin, instead of allowing every origin in advance. The bucket is not versioned, because the app deletes files on purpose and the database row is the record.

### The GitHub deploy role trusts only the `main` branch of this repository
The OIDC trust requires the audience `sts.amazonaws.com` and the subject `repo:hayk003l@167113307/property-deals-api@1468495309:ref:refs/heads/main`, so pull requests, forks and other branches cannot assume it; sessions last at most an hour. It can push to the three repositories and run `AWS-RunShellScript` through SSM only on instances tagged `App=property-deals`, and read the results. It cannot read secrets, documents or the Terraform state, start interactive sessions or change infrastructure. This was checked with the IAM policy simulator; the real test is the first deployment in Phase 9.

### The database's app and migrator users are created at each demo start
The plan had a one-time step creating a migrator user that owns the schema and an app user with data access only. Because each demo creates a new database, that step moves into the Phase 9 start-up, which runs through SSM on the instance before the migrations, using the passwords already in Parameter Store.

### "Done when" was tested by destroying and rebuilding
`terraform destroy` of `infra/main` removed all 51 resources, and AWS was checked to contain nothing from it, only the bootstrap stack. `terraform apply -var demo_enabled=true` then rebuilt all 56 resources from zero, a second plan showed no changes, and the same checks from inside the new instance passed.

## Phase 9 – Deployment and polish

### Deploy after CI passes on `main`, with `workflow_run`
`deploy.yml` starts when the CI workflow finishes on `main` and only if it succeeded, so it never repeats the tests and never deploys a red build. Running on the default branch keeps the OIDC subject `ref:refs/heads/main`, which is the only one the AWS role trusts. The alternative, one workflow that calls CI and then deploys, would run the tests twice on every merge. A manual run from the Actions tab redeploys the current `main`.

### Images are tagged with the commit SHA and pushed only once
Tags in ECR are immutable, so `latest` cannot be used, and a SHA tells exactly which code is running. Before building, the workflow asks ECR (`BatchGetImage`, which the role already has) whether the tag exists, so re-running a deploy does not fail on an immutable tag. Build provenance attestations are off so each tag is one plain image manifest.

### The deploy runs through SSM Run Command, not SSH
There is no port 22 and no key pair. The workflow finds the instance by its `App` tag, then sends `AWS-RunShellScript` with the four files from `deploy/` packed into the command (a few KB, base64), so the instance needs no Git access and no extra S3 bucket. The role gained one read-only permission, `ec2:DescribeInstances`, to find the instance. When the demo is off, the workflow pushes the images and stops successfully. The same script, `deploy/send-deploy.sh`, runs from a laptop.

### Secrets reach the containers from Parameter Store at deploy time, not from a file
`deploy.sh` reads everything under `/property-deals` with the instance role and passes the values to Docker Compose as environment variables of that one process. Nothing is written to disk, and nothing secret is in the repository or in GitHub. The alternative, reading Parameter Store from the app with `Amazon.Extensions.Configuration.SystemsManager`, would cover the .NET apps but not RabbitMQ or `psql`, which also need passwords; one mechanism for everything is simpler. Settings that are not secret, such as the database host and the bucket name, are String parameters in the same path, so Terraform stays the only source.

### Three database users: admin, migrator, app
A `db-init` container connects as the RDS admin and creates `property_deals_migrator` (owns the schema, runs the migration bundle) and `property_deals_app` (only `SELECT`, `INSERT`, `UPDATE`, `DELETE`, through default privileges). It runs on every deploy and also resets both passwords to the values in Parameter Store, so it is safe to repeat. A bug or SQL injection in the API therefore cannot drop or alter tables. The connection uses `SSL Mode=Require`: encrypted, but without checking the certificate; `VerifyFull` with the RDS CA bundle is a v2 item.

### HTTPS with Caddy and an `sslip.io` name
Let's Encrypt only issues normal certificates for domain names, and the Elastic IP changes with every demo. `sslip.io` resolves names such as `13-48-0-10.sslip.io` to that IP, so Caddy can get a certificate through the HTTP-01 challenge with no domain to buy and no DNS to manage. Let's Encrypt has raised `sslip.io`'s rate limit, and `nip.io` is a drop-in fallback. Caddy renews the certificate itself; Nginx with certbot needs more parts. A real domain in Route 53 with an ALB and ACM is the v2 setup. The API is not published on a host port, so the only way in is through Caddy, and `ASPNETCORE_FORWARDEDHEADERS_ENABLED` makes it see the client's IP and `https`.

### Redis and RabbitMQ run as containers next to the API
ElastiCache and Amazon MQ would cost more per hour than the instance and the database together. On a demo instance that lives for a few hours, containers with Docker volumes are enough. The outbox and the worker's duplicate check already make messaging safe across restarts. RabbitMQ reads `RABBITMQ_DEFAULT_PASS` only when its volume is new, so each deploy also sets the password from Parameter Store with `rabbitmqctl change_password`; a changed parameter cannot lock the API and the worker out.

### Logs: the built-in JSON formatter and Docker's `awslogs` driver
Outside Development the console logs are one JSON object per line with scopes included; this is the built-in formatter, so Serilog is not needed. Docker sends each container's output to CloudWatch with the instance role, so the apps know nothing about CloudWatch and there is no agent to install. The API and the migration jobs log to `/property-deals/api`, the worker to `/property-deals/worker`, and Caddy, Redis and RabbitMQ to a new `/property-deals/platform` group; each container has its own stream.

### A correlation ID from the request to the worker
The middleware accepts a client's `X-Correlation-Id` only if it is 1–64 safe characters (letters, digits, `.`, `_`, `-`), because it is echoed in a header and written to logs; otherwise it creates one. It is returned in the response header and in Problem Details, and is a logging scope for the whole request. The outbox row stores it, the publisher sets it as the AMQP `correlation_id`, and the worker opens a logging scope with it, so one CloudWatch search finds the request, the publish and the notification. W3C trace context with OpenTelemetry does the same across services and is the v2 path; a plain header is easier to see and test now.

### The demo seeds the same fake data as Development
A new database for each demo would otherwise be empty, and registration only creates clients, who cannot create properties or deals. `DemoData:Seed` runs the existing seeder once on an empty database; the data and its well-known password are fake and are deleted with the database. Swagger UI is also turned on for the demo through `OpenApi:Enabled`; both settings are off by default.

### Npgsql's GSS encryption attempt is turned off
Npgsql 8 and later first tries Kerberos (GSS) encryption on Linux. The Alpine images have no Kerberos library, so every connection logged `Error loading shared library libgssapi_krb5.so.2` before falling back to TLS. Kerberos is not used here, so both connection strings set `GSS Encryption Mode=Disable` instead of adding `krb5-libs` to the images.

### The deploy removes only our previous release images
Docker's `image prune --filter until=…` looks at when an image was built, not when it was last used, so it removed the PostgreSQL client image after every deploy. The deploy now removes only images from our ECR registry whose tag is not the one just deployed, plus dangling layers; the four base images stay cached.

### "Done when" was tested on AWS before the first merge
With the demo on, the same `send-deploy.sh` that the workflow runs deployed test images from a laptop through SSM, three times: the first run, and two re-deploys over a running system. Checked from outside: a Let's Encrypt certificate for `<ip>.sslip.io`, HTTP redirected to HTTPS, `/health/ready` and Swagger answering, and login, property and deal creation, a status change, and a document uploaded to and downloaded from S3 through pre-signed URLs. One correlation ID was found in CloudWatch in the API's and the worker's logs. As `property_deals_app`, `DROP TABLE` and `CREATE TABLE` were refused, the tables belong to `property_deals_migrator`, and the connection used SSL. Two problems were found and fixed: the RDS admin is not a superuser, so `db-init` may not set `NOSUPERUSER` on roles, and the image clean-up above. Run Command also returned `AccessDenied` for every command when the CLI sign-in session was older than the role's 12-hour maximum, even though other API calls still worked; a new `aws login` fixed it. The GitHub path is tested by the first merge to `main`.

### The OIDC trust uses GitHub's subject with owner and repository IDs
The first deploy after the merge failed: STS refused `AssumeRoleWithWebIdentity`. CloudTrail showed that GitHub now sends the subject `repo:hayk003l@167113307/property-deals-api@1468495309:ref:refs/heads/main`, with the numeric IDs of the owner and the repository, not `repo:hayk003l/property-deals-api:…`. The trust policy now matches that exact subject. It is also safer: if the repository were deleted and someone created one with the same name, its ID would differ and it could not assume the role. The IDs are a Terraform variable with a format check, separate from the readable repository name used in descriptions.
