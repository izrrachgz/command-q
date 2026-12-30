param(
    [Parameter(Mandatory)]
    [ValidateScript({ Test-Path -LiteralPath $_ -PathType Container })]
    [string]$ConsumerRoot,
    [string]$PackageDirectory
)

$ErrorActionPreference = 'Stop'
$sharedRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($PackageDirectory)) {
    $PackageDirectory = Join-Path (Split-Path -Parent $sharedRoot) 'command-q-build-output'
}

$packageFiles = @{}
foreach ($artifact in Get-ChildItem -LiteralPath $PackageDirectory -File -Filter '*.nupkg') {
    if ($packageFiles.ContainsKey($artifact.Name)) {
        throw "Multiple package artifacts match $($artifact.Name) in $PackageDirectory."
    }
    $packageFiles[$artifact.Name] = $artifact.FullName
}
$hashes = @{}
# CI builds the pinned internal packages from source. Refresh their artifact hashes
# so locked restore still checks versions, dependency graphs, and public package hashes.
foreach ($project in Get-ChildItem -LiteralPath $ConsumerRoot -Directory) {
    $lockPath = Join-Path $project.FullName 'packages.lock.json'
    if (-not (Test-Path -LiteralPath $lockPath -PathType Leaf)) { continue }

    $lockText = [System.IO.File]::ReadAllText($lockPath)
    $lock = ConvertFrom-Json $lockText
    $updatedText = $lockText
    foreach ($framework in $lock.dependencies.PSObject.Properties) {
        foreach ($package in $framework.Value.PSObject.Properties) {
            if (-not $package.Name.StartsWith('CommandQ.', [StringComparison]::OrdinalIgnoreCase)) { continue }

            $fileName = "$($package.Name).$($package.Value.resolved).nupkg"
            if (-not $hashes.ContainsKey($fileName)) {
                if (!$packageFiles.ContainsKey($fileName)) {
                    throw "Package artifact $fileName was not found in $PackageDirectory."
                }
                $stream = [System.IO.File]::OpenRead($packageFiles[$fileName])
                $sha512 = [System.Security.Cryptography.SHA512]::Create()
                try {
                    $hashes[$fileName] = [Convert]::ToBase64String($sha512.ComputeHash($stream))
                }
                finally {
                    $sha512.Dispose()
                    $stream.Dispose()
                }
            }

            $newHash = $hashes[$fileName]
            if ($package.Value.contentHash -cne $newHash) {
                # Windows PowerShell reindents the lock if the whole document is serialized.
                $pattern = '(?<prefix>"{0}"\s*:\s*\{{[^{{}}]*?"resolved"\s*:\s*"{1}"[^{{}}]*?"contentHash"\s*:\s*"){2}"' -f
                    [regex]::Escape($package.Name), [regex]::Escape($package.Value.resolved), [regex]::Escape($package.Value.contentHash)
                if (![regex]::IsMatch($lockText, $pattern)) {
                    throw "Could not locate the content hash for $fileName in $lockPath."
                }

                $updatedText = [regex]::Replace($updatedText, $pattern, {
                    param($match)
                    $match.Groups['prefix'].Value + $newHash + '"'
                })
            }
        }
    }

    if ($updatedText -cne $lockText) {
        [System.IO.File]::WriteAllText($lockPath, $updatedText, [System.Text.UTF8Encoding]::new($false))
    }
}

Write-Output "Matched $($hashes.Count) local CommandQ package hashes before locked restore."
