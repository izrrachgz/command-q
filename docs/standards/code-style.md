# CommandQ code style

Use [.editorconfig](../../.editorconfig), the boundaries in [AGENTS.md](../../AGENTS.md) and the README of the library being changed. Add abstractions where consumers need a common contract. Keep product-specific code with its consumer.

- Keep registration explicit. Preserve closed-generic CQRS registration, registration order and scope semantics. Preserve the AOT and dependency guarantees documented by [Cqrs](../../Cqrs/README.md) and [Messaging](../../Messaging/README.md).
- Keep Wolverine and broker behavior in the optional [RabbitMQ adapter](../../Messaging.Wolverine.RabbitMq/README.md). Consumers own message schemas, business handlers and retry or idempotency policy.
- Follow the [cancellation contract](../cancellation.md) at every cancellable boundary. Check the owner of a resource before attempting rollback, cleanup or disposal.
- Preserve the caller's current culture for scoped localization and the configured source order. Inject `TimeProvider` for clock-dependent behavior and preserve existing UTC precision and timezone validation.
- Keep the public surface small and implementation types internal when possible. Use [LoggerMessage event reservations](../logging-event-ids.md) and keep IDs stable across releases.

## Resource use and algorithm design

- Give each disposable resource a clear owner. Dispose locally owned resources on success, failure, and cancellation. Leave caller-owned streams and transactions open, and document what the caller must release when ownership transfers.
- Bound allocations and retained data according to how consumers use the library. Page, stream, or batch large inputs where the contract permits it. Bound concurrent work and give caches a size or lifetime tied to the data they serve.
- Choose data structures for the operations the workload repeats. Prefer indexed lookups for repeated searches over growing inputs and direct scans for small, bounded collections. Review loops for repeated enumeration, copying, sorting, and I/O.
- Consider time and space complexity at realistic and worst-case sizes. Prefer the simplest implementation that meets the workload's needs. Use a more complex design when the required behavior or measured cost warrants it, and document material trade-offs.
- Verify cleanup on failure and cancellation. For material performance changes, exercise representative input sizes and concurrency and compare the relevant CPU, allocation, retained memory, latency, or I/O costs. See the [testing standard](testing.md).
