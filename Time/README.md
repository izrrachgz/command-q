# CommandQ.Time

`CommandQ.Time` supplies strict UTC validation, persistence precision, JSON serialization and time-zone conversion helpers for .NET 11. It builds on `TimeProvider` and NodaTime so applications can use testable clocks and unambiguous instants.

## Install

```powershell
dotnet add package CommandQ.Time
```

## Register the clock

```csharp
services.AddTimeServices();
```

This registers `TimeProvider.System`. Consumers inject `TimeProvider`, which can be replaced with a deterministic provider in tests.

```csharp
Instant now = timeProvider.GetCurrentInstant();
DateTime utcNow = timeProvider.GetCurrentUtcDateTime();
```

## UTC contracts

- `UtcDateTime.Require` accepts only `DateTimeKind.Utc` values.
- `UtcDateTime.RestoreFromDatabase` restores the UTC kind after providers return an unspecified database value and rejects local values.
- `UtcTime` truncates values to the shared six-digit persistence precision and formats/parses the canonical UTC persistence representation.
- `DateTimeUtcExtensions` converts between UTC and named time zones through NodaTime and validates time-zone identifiers.

Use the injected `TimeProvider` for current time. Reusable code should not call `DateTime.Now` or `DateTime.UtcNow` directly.

## JSON serialization

Register strict converters on the serializer options used by the consuming application:

```csharp
jsonSerializerOptions.AddUtcDateTimeConverters();
```

The converters enforce UTC input/output for `DateTime` and `DateTimeOffset` rather than silently accepting ambiguous local timestamps.

## Persistence guidance

Use `UtcTime.FormatForPersistence`, `UtcTime.ParseFromPersistence` and `UtcTime.TruncateToPersistencePrecision` when a provider needs the shared representation. Keep timezone display choices in the consuming application; persisted instants remain UTC.

## Idle worker polling

Use one `IdlePollBackoff` per polling loop. Call `NextDelay` after an empty
poll and pass the result to the worker's existing wakeable wait. Reset after
work or a wake signal. Set the maximum to the polling interval for fixed
polling, or choose a higher maximum within the worker's recovery budget.

`CoalescingWakeSignal` holds one pending notification for a single local worker. Call `Notify()` to wake it and pass `TimeProvider` and a cancellation token to `WaitAsync`. The wait returns `true` for a notification, `false` at the deadline, and propagates caller cancellation. Treat the signal as a hint to check for durable work. The caller owns persisted state, retry timing and recovery after restart.

## Tests

UTC, serialization, DI, conversion and architecture tests live in [`Time.Test`](../Time.Test/README.md).
