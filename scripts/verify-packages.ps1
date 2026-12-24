[CmdletBinding()]
param(
    [string]$PackageDirectory = "",
    [string]$Version = "",
    [string]$ExpectedCommit = "",
    [switch]$ExactSet
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$repositoryRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($PackageDirectory)) {
    $PackageDirectory = Join-Path (Split-Path -Parent $repositoryRoot) "command-q-build-output"
}

if (-not (Test-Path -LiteralPath $PackageDirectory -PathType Container)) {
    throw "Package directory not found: $PackageDirectory"
}

$checkoutCommit = git -C $repositoryRoot rev-parse HEAD
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($checkoutCommit)) {
    throw "Could not determine the source commit for package verification."
}
if ([string]::IsNullOrWhiteSpace($ExpectedCommit)) {
    $ExpectedCommit = $checkoutCommit
}
if ($checkoutCommit -cne $ExpectedCommit) {
    throw "The checkout moved from the package build revision $ExpectedCommit to $checkoutCommit."
}

Add-Type -AssemblyName System.IO.Compression.FileSystem

function Read-PackageEntry($entry) {
    $reader = [System.IO.StreamReader]::new($entry.Open())
    try {
        return $reader.ReadToEnd()
    }
    finally {
        $reader.Dispose()
    }
}

function Get-PackageVersion([string]$projectDirectory) {
    if (-not [string]::IsNullOrWhiteSpace($Version)) {
        return $Version
    }

    $projectPath = Join-Path $repositoryRoot "$projectDirectory/$projectDirectory.csproj"
    $evaluated = @(& dotnet msbuild $projectPath -nologo -getProperty:Version)
    if ($LASTEXITCODE -ne 0 -or $evaluated.Count -ne 1 -or [string]::IsNullOrWhiteSpace($evaluated[0])) {
        throw "Could not evaluate the package version for $projectDirectory."
    }

    return $evaluated[0].Trim()
}

function Read-PackageMetadata($archive, [string]$packageId, [string]$packageVersion) {
    $nuspecEntries = @($archive.Entries | Where-Object { $_.FullName -like "*.nuspec" })
    if ($nuspecEntries.Count -ne 1) {
        throw "Archive for $packageId must contain exactly one nuspec file."
    }

    [xml]$nuspec = Read-PackageEntry $nuspecEntries[0]
    $metadata = $nuspec.SelectSingleNode("/*[local-name()='package']/*[local-name()='metadata']")
    $actualId = $metadata.SelectSingleNode("*[local-name()='id']").InnerText
    $actualVersion = $metadata.SelectSingleNode("*[local-name()='version']").InnerText
    $repository = $metadata.SelectSingleNode("*[local-name()='repository']")

    if ($actualId -ne $packageId -or $actualVersion -ne $packageVersion) {
        throw "Expected $packageId $packageVersion but found $actualId $actualVersion."
    }

    if ($null -eq $repository -or
        $repository.GetAttribute("type") -ne "git" -or
        $repository.GetAttribute("url") -ne "https://github.com/izrrachgz/command-q" -or
        $repository.GetAttribute("commit") -cne $ExpectedCommit) {
        throw "Archive for $packageId does not match the expected repository and source commit $ExpectedCommit."
    }

    return $metadata
}

function Assert-TargetAssets($archive, [string]$assemblyName, [string]$extension) {
    $expectedAsset = "lib/net11.0/$assemblyName.$extension"
    $entryNames = $archive.Entries.FullName
    if ($entryNames -cnotcontains $expectedAsset) {
        throw "Archive for $assemblyName does not contain $expectedAsset."
    }

    $unexpectedAssets = $entryNames | Where-Object {
        $_ -match '^(lib|ref)/' -and $_ -notmatch '^(lib|ref)/net11\.0/'
    }
    if ($unexpectedAssets) {
        throw "Archive for $assemblyName contains assets outside the net11.0 target: $($unexpectedAssets -join ', ')."
    }
}

$expectedIds = @(
    "CommandQ.Common",
    "CommandQ.Cqrs",
    "CommandQ.Localization",
    "CommandQ.Messaging",
    "CommandQ.Messaging.Wolverine.RabbitMQ",
    "CommandQ.Persistence",
    "CommandQ.Persistence.Migrations",
    "CommandQ.Time")
$verifiedArtifacts = [System.Collections.Generic.List[System.IO.FileInfo]]::new()
$versions = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)

foreach ($packageId in $expectedIds) {
    $assemblyName = $packageId.Substring("CommandQ.".Length)
    $projectDirectory = $assemblyName
    if ($packageId -eq "CommandQ.Messaging.Wolverine.RabbitMQ") {
        $projectDirectory = "Messaging.Wolverine.RabbitMq"
    }
    $packageVersion = Get-PackageVersion $projectDirectory
    [void]$versions.Add($packageVersion)
    $packagePath = Join-Path $PackageDirectory "$packageId.$packageVersion.nupkg"
    $symbolPackagePath = Join-Path $PackageDirectory "$packageId.$packageVersion.snupkg"

    foreach ($requiredPath in @($packagePath, $symbolPackagePath)) {
        if (-not (Test-Path -LiteralPath $requiredPath -PathType Leaf)) {
            throw "Required package artifact not found: $requiredPath"
        }
    }

    $packageArchive = [System.IO.Compression.ZipFile]::OpenRead($packagePath)
    try {
        $metadata = Read-PackageMetadata $packageArchive $packageId $packageVersion
        $description = $metadata.SelectSingleNode("*[local-name()='description']").InnerText

        if ([string]::IsNullOrWhiteSpace($description) -or $description -eq "Package Description") {
            throw "Package $packageId has no meaningful description."
        }

        $readmeEntries = @($packageArchive.Entries | Where-Object { $_.FullName -ceq "README.md" })
        if ($readmeEntries.Count -ne 1) {
            throw "Package $packageId must contain exactly one root README.md."
        }
        $readmePath = Join-Path $repositoryRoot "$projectDirectory/README.md"
        $expectedReadme = [IO.File]::ReadAllText($readmePath).Replace("`r`n", "`n")
        $actualReadme = (Read-PackageEntry $readmeEntries[0]).Replace("`r`n", "`n")
        if ($actualReadme -cne $expectedReadme) {
            throw "Package $packageId README.md does not match $projectDirectory/README.md."
        }

        $entryNames = $packageArchive.Entries.FullName

        Assert-TargetAssets $packageArchive $assemblyName 'dll'

        if ($entryNames | Where-Object { $_ -like "*.pdb" }) {
            throw "Package $packageId contains a PDB in the primary package instead of its symbol package."
        }
    }
    finally {
        $packageArchive.Dispose()
    }

    $symbolArchive = [System.IO.Compression.ZipFile]::OpenRead($symbolPackagePath)
    try {
        $null = Read-PackageMetadata $symbolArchive $packageId $packageVersion
        Assert-TargetAssets $symbolArchive $assemblyName 'pdb'
    }
    finally {
        $symbolArchive.Dispose()
    }

    $verifiedArtifacts.Add((Get-Item -LiteralPath $packagePath))
    $verifiedArtifacts.Add((Get-Item -LiteralPath $symbolPackagePath))
}

$unexpectedPackages = foreach ($artifact in Get-ChildItem -LiteralPath $PackageDirectory -File) {
    if ($artifact.Extension -notin ".nupkg", ".snupkg" -or $artifact.FullName -in $verifiedArtifacts.FullName) {
        continue
    }
    if ($ExactSet) {
        $artifact
        continue
    }

    foreach ($builtVersion in $versions) {
        $suffix = ".$builtVersion$($artifact.Extension)"
        if ($artifact.Name.EndsWith($suffix, [StringComparison]::OrdinalIgnoreCase)) {
            $artifactId = $artifact.Name.Substring(0, $artifact.Name.Length - $suffix.Length)
            if ($artifactId -notin $expectedIds) {
                $artifact
            }
            break
        }
    }
}
if ($unexpectedPackages) {
    throw "Unexpected package artifacts found: $($unexpectedPackages.Name -join ', ')."
}

$checksumLines = $verifiedArtifacts |
    Sort-Object Name |
    ForEach-Object {
        $hash = Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256
        "$($hash.Hash.ToLowerInvariant())  $($_.Name)"
    }
$checksumPath = Join-Path $PackageDirectory "SHA256SUMS"
[System.IO.File]::WriteAllLines($checksumPath, $checksumLines, [System.Text.UTF8Encoding]::new($false))

Write-Output "Verified $($expectedIds.Count) NuGet packages, symbol packages, provenance metadata and SHA-256 checksums."
