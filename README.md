# command-q

Reusable .NET 11 application-building libraries shared by the CommandQ applications.
The product backend is maintained separately in
[`command-q-back`](https://github.com/izrrachgz/command-q-back).

For repository-specific agent setup and workflows, see [CODEX.md](CODEX.md).

## Libraries

- [`CommandQ.Common`](Common/README.md): general utilities, caching, task execution and shared models.
- [`CommandQ.Cqrs`](Cqrs/README.md): explicit, AOT-friendly in-process request dispatching.
- [`CommandQ.Localization`](Localization/README.md): application-owned RESX and JSON localization composition.
- [`CommandQ.Messaging`](Messaging/README.md): AOT-compatible, transport-neutral asynchronous messaging contracts.
- [`CommandQ.Messaging.Wolverine.RabbitMQ`](Messaging.Wolverine.RabbitMq/README.md): explicit Wolverine and RabbitMQ routing and workers.
- [`CommandQ.Persistence`](Persistence/README.md): provider-neutral SqlKata repositories and database adapters.
- [`CommandQ.Persistence.Migrations`](Persistence.Migrations/README.md): reusable SQL migrations and database verification.
- [`CommandQ.Time`](Time/README.md): UTC and timezone primitives built on NodaTime.

Applications consume versioned NuGet packages written to the sibling
`command-q-build-output` local package feed. CommandQ 0.5.3 requires .NET 11.
Retarget applications to `net11.0` before upgrading from 0.4.x.

`command-q` is a build dependency, not a deployable service, so it has no runtime
container image. Consumer image scripts build these packages first and pass the
sibling feed to Docker BuildKit as a named `commandq_packages` context.

Packages intentionally remain unobfuscated and publish separate portable symbol
packages with Source Link/repository provenance. See
[`docs/package-release.md`](docs/package-release.md) for the integrity, checksum,
approval and distribution controls.

## Architecture baseline

```mermaid
flowchart LR
    subgraph SOURCE["Reusable library projects"]
        COMMON["Common<br/>Shared infrastructure utilities"]
        CQRS["Cqrs<br/>Typed in-process dispatch"]
        LOC["Localization<br/>Resource composition"]
        TIME["Time<br/>UTC and timezone primitives"]
        PERSIST["Persistence<br/>SqlKata and database adapters"]
        MIG["Persistence.Migrations<br/>Shared SQL migrations"]
        MIG -->|"Project reference"| PERSIST
        MSG["Messaging<br/>Transport-neutral contracts"]
        RABBIT["Messaging.Wolverine.RabbitMQ<br/>Broker adapter"]
        PERSIST -->|"Project reference"| COMMON
        PERSIST -->|"Project reference"| TIME
        RABBIT -->|"Project reference"| MSG
    end
    SOURCE -->|"Release build and pack"| PACK["Eight versioned CommandQ NuGet packages"]
    PACK --> FEED[("command-q-build-output<br/>Local NuGet feed")]
    FEED -->|"Restore PackageReference"| BACK["command-q-back"]
    FEED -->|"Restore PackageReference"| ID["command-q-identity"]
    FEED -->|"Restore PackageReference"| CAPTCHA["command-captcha"]
    FEED -->|"Restore PackageReference"| EMAIL["command-emails"]
    FEED -->|"Restore PackageReference"| JOBS["command-jobs"]

    classDef library fill:#ecfeff,stroke:#0891b2,color:#164e63
    classDef artifact fill:#f1f5f9,stroke:#64748b,color:#1e293b
    classDef consumer fill:#eff6ff,stroke:#2563eb,color:#1e3a8a
    classDef adapter fill:#fff7ed,stroke:#ea580c,color:#7c2d12
    class COMMON,CQRS,LOC,TIME,MSG library
    class PERSIST,MIG,RABBIT adapter
    class PACK,FEED artifact
    class BACK,ID,CAPTCHA,EMAIL,JOBS consumer
```

The source projects produce reusable NuGet packages. Consuming application
hosts compose these capabilities inside their own processes, with explicit
package versions and service-specific configuration.

## Build and test

```powershell
dotnet restore .\command-q.sln
.\scripts\build.ps1 -Configuration Release
.\scripts\test.ps1 -Configuration Release -NoBuild
```

The repository runs tests on .NET 11 with Microsoft.Testing.Platform. To run a
method group in one test project, pass an xUnit method pattern, for example:

```powershell
.\scripts\test.ps1 -Project Common.Test\Common.Test.csproj -Filter "*Logging*"
```

## NuGet package creation

This repository is the source of the eight `CommandQ.*` NuGet packages. Package creation is
explicit: a normal Visual Studio **Build Solution** or `dotnet build` only compiles the
projects, even when the selected configuration is Release. There is no package-on-build
profile.

Use the repository build script to compile and package the complete solution:

```powershell
.\scripts\build.ps1 -Configuration Release
```

The script performs these operations in order:

1. `dotnet restore`, unless `-NoRestore` is supplied.
2. `dotnet build` using the requested configuration.
3. `dotnet pack --no-build` using the same configuration.

Always pass `-Configuration Release` when producing packages for applications. The script's
default configuration remains Debug for local development.

`Directory.Build.props` marks only the eight projects listed above
as packable. It also defines their `CommandQ.*` package IDs, shared version and package
metadata. Test projects are not packaged.

Generated `.nupkg` files are written outside this repository to the sibling local feed:

```text
..\command-q-build-output\CommandQ.Common.0.5.3.nupkg
..\command-q-build-output\CommandQ.Cqrs.0.5.3.nupkg
..\command-q-build-output\CommandQ.Localization.0.5.3.nupkg
..\command-q-build-output\CommandQ.Messaging.0.5.3.nupkg
..\command-q-build-output\CommandQ.Messaging.Wolverine.RabbitMQ.0.5.3.nupkg
..\command-q-build-output\CommandQ.Persistence.0.5.3.nupkg
..\command-q-build-output\CommandQ.Persistence.Migrations.0.5.3.nupkg
..\command-q-build-output\CommandQ.Time.0.5.3.nupkg
```

Consuming repositories reference that directory as a local NuGet source during development.
The repository README, package configuration and build/test scripts are visible under the
solution's `Solution Items` folder in Visual Studio.

## Logging event IDs

Reusable package event IDs keep the same meaning in every consuming application.
`CommandQ.Common` owns `300000-300999`, while `CommandQ.Persistence` owns
`400000-400999`. Tests enforce uniqueness and range membership.

The cross-repository registry is documented in
[`docs/logging-event-ids.md`](docs/logging-event-ids.md) and is visible under
Solution Items. Application repositories own the detailed module allocation
inside their reserved ranges.

## Cancellation

Async APIs propagate caller cancellation through CQRS, task execution, HTTP, and persistence operations. Cancellation
is reported with `OperationCanceledException`, while any required I/O cleanup uses a separately bounded token. The
implementation rules and review checklist are documented in [`docs/cancellation.md`](docs/cancellation.md).

## Localization

The localization package contains no application text. Applications register their own
supported cultures, RESX catalogs and JSON locale files:

```csharp
services
    .AddCommandQLocalization(options =>
    {
        options.DefaultCulture = "en-US";
        options.FallbackCulture = "en-US";
        options.SupportedCultures = ["en-US", "es-ES"];
    })
    .AddJsonFiles("locales")
    .AddResx(Messages.ResourceManager)
    .AddResx(ValidationText.ResourceManager)
    .AddResx(FieldNames.ResourceManager);
```

`ITextProvider` resolves sources in the configured provider order and returns the key when
no registered source contains it.

## Project documentation

Every library and its matching test project owns a `README.md`. Library readmes are also
embedded in their NuGet packages, so package documentation stays specific to the API being
consumed.

- [ISO 27001 and 27701 alignment](docs/iso-27001-27701-alignment.md)
- [Privacy boundaries](docs/privacy-boundaries.md)
- [Secure package release](docs/package-release.md)
- [Vulnerability reporting](SECURITY.md)

## License

CommandQ and its generated `CommandQ.*` NuGet packages are licensed under the
[MIT License](LICENSE). Package artifacts publish the same MIT license through
their NuGet metadata.
