# Engineering standards

## C# and boundaries

Use nullable reference types. Give public members, types and methods PascalCase names, parameters and locals camelCase, private fields _camelCase, interfaces an I prefix and asynchronous methods an Async suffix. Name quantities and UTC timestamps explicitly. Use decimal for money, immutable records for transport and validated domain values where suitable. Validate external DTOs at entry. Keep serialization, database mappings and domain logic separate.

Apply SOLID through focused responsibilities and dependency inversion at actual change boundaries. Inject narrow dependencies through constructors. Keep registration in the composition root. Use scoped contexts, a fresh scope per background work item, stateless singletons and named HttpClientFactory clients. Avoid capturing scoped dependencies in singletons. Prefer a direct implementation to speculative factories, generic repositories and unused interfaces (KISS). Share established rules without coupling unrelated wire formats (DRY).

## Execution and failures

Await I/O end to end. Pass CancellationToken from request or host shutdown through HTTP, storage and EF. Do not block async work or swallow caller cancellation. Bound fan-out, body sizes, timeouts and attempts. Assign retries to one owner. Handle transient 429, selected 5xx and transport failures within budget. Never retry malformed JSON, validation or unsafe writes. Follow the [OEM policies](architecture.md#oem-http-resilience) and [ERP recovery procedure](workflows/erp-delivery.md).

Separate permanent validation errors, transient infrastructure faults and unknown commits. Preserve valid sibling rows at ingestion and atomic batches at ERP. Log structured event names, partner, correlation, sync and delivery IDs, duration, outcome and attempt when available. Return stable safe errors. Never log full payloads, credential headers, tokens or connection strings.

## Persistence and HTTP

Use explicit Fluent mappings, provider-backed tests, parameterised SQL, allowlisted sort keys, deterministic paging and projections. Avoid N+1 queries and concurrent use of one DbContext. Use AsNoTracking for read-only lists. Review migration SQL and actual indexes, FK actions, constraints and rollback before acceptance. Use named EF migrations, checked-in snapshots and disposable upgrade copies. No EnsureCreated shortcut. Follow [ERP persistence rules](erp-database-design.md) and [delivery identity](erp-api-contracts.md#identity-and-replay). Recheck ownership before writes. Unique constraints and transactions arbitrate concurrent writers. Never perform network I/O inside a database transaction.

Expose versioned resources, correct HTTP verbs and typed request/response DTOs. Follow [API lifecycle and release rules](api-versioning.md). Record breaking changes explicitly. Reject unknown or invalid input, arbitrary destinations and oversized data. Authenticate from trusted credentials and authorise every operation and partner server-side. Keep local synthetic credentials isolated from production Entra and managed identity. Prefer environment variables or ignored development configuration. Exclude secrets from publish, examples, screenshots, frontend bundles and test artifacts. Rotate exposed credentials.

## React and TypeScript (when approved)

Use strict TypeScript, PascalCase components, use-prefixed hooks, typed props and runtime validation for untrusted responses. Keep URL filters and paging reproducible, use TanStack Query for remote state and invalidate affected queries after mutations. Do not retry unsafe mutations. Use exact price text, accessible controls and distinct loading, empty, error and success states. Test keyboard navigation, partner isolation, replay and recovery. Use synthetic fixtures only in tests.

## Verification and local operation

Prefer many small domain tests, focused provider and contract integrations and a small set of real browser journeys. For each behaviour demonstrate RED for the intended reason, minimal GREEN and passing refactor. Arrange fixtures, Act once and Assert visible results and side effects (AAA). Use meaningful test names, deterministic time, stub suppliers and isolated SQLite files. Exercise real constraints, transaction boundaries and restart. See [testing](testing-strategy.md) and [review gates](git-workflow.md).

Preserve native local startup. Future Docker work belongs to AEIH-013 only. Use multi-stage builds, a minimal non-root runtime, pinned compatible images, explicit health checks, private service networking and named persistent volumes. Exclude development secrets and databases from image contexts. Verify both clean startup and restart. Never remove persistent volumes as routine cleanup.
