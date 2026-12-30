# Secure package release

The eight `CommandQ.*` packages are reusable build dependencies. They are
intentionally unobfuscated: public API inspection, Source Link, portable symbols,
debugging and compatibility analysis are part of the package contract. Compiled
assemblies must never contain secrets. Obfuscation is not a release step and the
repository convention tests prevent it from being introduced accidentally.

## Build evidence

Run from a reviewed commit with the SDK selected by `global.json`:

```powershell
.\scripts\build.ps1 -Configuration Release -LockedMode -Audit
.\scripts\test.ps1 -Configuration Release -NoBuild
```

The build restores only versions recorded by committed lock files, treats NuGet
advisories as errors, compiles deterministic assemblies, runs package validation,
and produces one `.nupkg` plus one `.snupkg` per library. The verifier checks
package identity, the version evaluated by MSBuild for each project, repository
URL, source commit, project README content, and the expected assemblies and
portable PDBs. It writes `SHA256SUMS` over all sixteen artifacts.

The build verifies a clean staging directory before copying the verified set to
`..\command-q-build-output`. Earlier versions can coexist in that feed, and the
default manifest describes the latest verified set. Use `-PackageDirectory` on
the build script to collect a separate package set for CI reproduction or
consumer compatibility checks. To verify existing artifacts, use the checkout
from which they were built so provenance and READMEs can be compared.

CI verifies packages without uploading or distributing them. Before an authorized
distribution, record:

1. Source commit, package version and change approval.
2. Successful audit, Release build, tests and package-verification output.
3. SHA-256 manifest and destination feed.
4. Compatibility review and documented breaking changes.
5. Publisher identity and distribution approval.

## Builds from pinned source in consumer CI

Consumer workflows build a local feed from pinned source revisions. A single
consumer can need more than one CommandQ source revision when its package
versions differ. The committed Identity and Back revocation changes and Jobs.Api
pin the RabbitMQ adapter 0.5.6 from CommandQ commit `818c647`. Command Emails and the current Jobs
worker source use `CommandQ.Time` 0.5.5 from that revision. Back still pins
Time 0.5.4. Back and Email.Api pin the CommandJobs 0.1.13 SDK and
`CommandJobs.Worker` 0.1.14. Identity account-email dispatch uses the RabbitMQ adapter 0.5.7 with native
delayed delivery. Keep the earlier 0.5.6 artifact available for consumers
that still pin it.

Check each consumer's quality-workflow source refs against its package pins
before release. A local feed can supply a package that an older workflow source
ref cannot build. Publish the package source revisions before updating consumer
workflow refs.
The consumer's `Directory.Packages.props` and pinned source checkout are the
authoritative version inputs. Retain both versioned package sets in the sibling
feed so older consumers restore reproducibly. Build the missing package set from
its matching source revision using a separate checkout/worktree and pass
`-PackageDirectory` pointing to the common feed. The manifest represents the
most recently verified set, and previously verified versions coexist. To rebuild
only the missing older set, use the matching pinned revision from the consumer's
quality workflow. For example, the 0.5.0 revision used by IdentityServer is `693160af5aa0342482e0a29a0e45217fa997e7f8`. For consumers with committed NuGet locks, run
[`scripts/set-consumer-package-hashes.ps1`](../scripts/set-consumer-package-hashes.ps1)
against the consumer checkout after packing and before locked restore.

```powershell
..\command-q\scripts\set-consumer-package-hashes.ps1 -ConsumerRoot .
```

Prepare the service SDKs from their source revisions pinned in each consumer's quality workflow. Run `..\command-jobs\scripts\pack.ps1`, `..\command-emails\scripts\pack.ps1 -LockedMode`, and `..\command-captcha\scripts\pack.ps1 -LockedMode` as required. For locked Email SDK consumers, use `..\command-emails\scripts\set-email-package-hashes.ps1 -ConsumerRoot .` to match the newly built service package artifacts. For locked Captcha SDK consumers, run `..\command-captcha\scripts\set-captcha-package-hashes.ps1 -ConsumerRoot . -PackageDirectory ..\command-q-build-output`.

Run the command from the consumer checkout. The helper uses the sibling
`command-q-build-output` feed by default. It updates only `CommandQ.*` content
hashes because a fresh build packages new artifact bytes. Locked restore still
checks the versions, graph and third-party hashes. Use a disposable checkout to
reproduce CI without replacing the working copy's package hashes. When shipping
an image, use the same feed for hash matching and the Docker build context.

## Integrity and signing

The local sibling feed relies on repository access controls, CI verification and
the generated SHA-256 manifest. If packages are distributed outside the controlled
development environment, the release owner must approve the destination and
signing policy. Where author signing is required, use an organization-controlled
code-signing certificate and RFC 3161 timestamp, verify signatures before upload,
and keep private keys only in the release secret/HSM service. Never commit signing
credentials.

An owner must also approve licensing terms before external distribution. This
repository and the generated `CommandQ.*` packages are licensed under the MIT
License, declared in the root [`LICENSE`](../LICENSE) file and package metadata.
Release reviewers must still verify that all bundled dependencies permit the
intended distribution model.

## Version and recovery rules

Package versions are immutable. Never overwrite or republish different bytes for
an existing version. If a release is defective or compromised, restrict/unlist it
where supported, publish a corrected incremented version, notify consumers and
retain the incident, revocation and remediation evidence.
