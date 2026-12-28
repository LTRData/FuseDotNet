param(
    [Parameter(Mandatory)]
    [string] $PackagePath
)

$ErrorActionPreference = 'Stop'
$root = Join-Path $PSScriptRoot '../..'
$guide = 'docs/migrating-to-3.0.md'
$agentPrompt = 'docs/agent-migration-prompt-3.0.md'
$sourceUrl = 'https://github.com/LTRData/FuseDotNet/blob/master'

function Read-PackageText([string] $Name) {
    $entry = $archive.GetEntry($Name)
    if ($null -eq $entry -or $entry.Length -eq 0) {
        throw "Missing or empty package entry $Name"
    }

    $reader = [System.IO.StreamReader]::new($entry.Open())
    try {
        return $reader.ReadToEnd()
    }
    finally {
        $reader.Dispose()
    }
}

$archive = [System.IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $PackagePath).Path)
try {
    $manifest = [xml] (Read-PackageText 'LTRData.FuseDotNet.nuspec')
    $metadata = $manifest.package.metadata
    if ($metadata.readme -cne 'README.md') {
        throw 'The NuGet readme must point to README.md at the package root.'
    }
    if ([string]::IsNullOrWhiteSpace($metadata.description) -or $metadata.description -eq 'Package Description') {
        throw 'Provide a description of FuseDotNet for NuGet consumers.'
    }
    $notes = [string] $metadata.releaseNotes
    if ($notes -notmatch 'breaking' -or $notes -notmatch 'rebuild' -or -not $notes.Contains("$sourceUrl/$guide")) {
        throw 'Release notes must flag breaking changes, request a rebuild and link to the migration guide.'
    }

    $readme = Read-PackageText 'README.md'
    if ($readme -cne (Get-Content -Raw -LiteralPath (Join-Path $root 'docs/nuget-readme.md'))) {
        throw 'The package README differs from docs/nuget-readme.md.'
    }
    foreach ($document in $guide, $agentPrompt) {
        if (-not $readme.Contains("]($sourceUrl/$document)")) {
            throw "The package README must link to $document on GitHub."
        }
        if ((Read-PackageText $document) -cne (Get-Content -Raw -LiteralPath (Join-Path $root $document))) {
            throw "The packaged copy of $document differs from its source."
        }
    }

    Write-Output "Verified the consumer README, migration guide, agent prompt and release metadata in $PackagePath"
}
finally {
    $archive.Dispose()
}
