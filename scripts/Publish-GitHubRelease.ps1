[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('main', 'v1')]
    [string]$Branch,

    [Parameter(Mandatory)]
    [ValidatePattern('^[0-9a-f]{40}$')]
    [string]$SourceCommit,

    [switch]$Publish
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repository = $env:GITHUB_REPOSITORY
if (-not $repository) { throw 'Set GITHUB_REPOSITORY to the repository owner/name.' }

$package = 'RoyalApps.Community.Rdp.WinForms'
$project = git show "${SourceCommit}:src/$package/$package.csproj"
if ($LASTEXITCODE -ne 0) { throw "Cannot read the project at $SourceCommit." }
$xml = [xml]($project -join "`n").TrimStart([char]0xFEFF)
$version = [semver]::Parse($xml.SelectSingleNode('/Project/PropertyGroup/Version').InnerText)
$tag = "v$version"

# A successful --skip-duplicate push can be newer than the actual package.
# Wait for NuGet indexing and use the repository commit embedded in the published .nuspec.
$id = $package.ToLowerInvariant()
$normalized = $version.ToString().ToLowerInvariant()
$uri = "https://api.nuget.org/v3-flatcontainer/$id/$normalized/$id.nuspec"
Write-Host "Checking $package $version on NuGet.org for $Branch."
$response = Invoke-WebRequest -Uri $uri -MaximumRetryCount 30 -RetryIntervalSec 30 -TimeoutSec 30
$spec = [System.Xml.XmlDocument]::new()
$spec.XmlResolver = $null
$spec.Load($response.RawContentStream)
$metadata = $spec.package.metadata
$commit = $metadata.repository.commit
if ($metadata.id -ne $package -or $metadata.version -ne "$version" -or
    $metadata.repository.url -ne "https://github.com/$repository" -or $commit -notmatch '^[0-9a-f]{40}$') {
    throw "The published package metadata does not match $repository and $tag."
}
git merge-base --is-ancestor $commit $SourceCommit
if ($LASTEXITCODE -ne 0) { throw "Package commit $commit is outside the history of $SourceCommit." }

if (git tag --list $tag) {
    $target = git rev-parse --verify "refs/tags/${tag}^{commit}"
    if ($target -ne $commit) { throw "$tag already points to $target instead of $commit." }
    if ($Publish) {
        $existing = gh release view $tag --repo $repository --json url --jq .url 2>$null
        if ($LASTEXITCODE -eq 0) {
            Write-Host "Release already exists at $existing."
            return
        }
    }
}

# Follow the package's own branch history so v1 and main never compare across release lines.
$previous = git describe --tags --first-parent --abbrev=0 --match 'v[0-9]*' "$commit^"
if ($LASTEXITCODE -ne 0) { throw "Cannot determine the previous release for $tag." }
$options = @('--repo', $repository, '--target', $commit, '--title', $tag, '--generate-notes', '--notes-start-tag', $previous)
if ($version.PreReleaseLabel) { $options += '--prerelease' }
# A delayed or retried run must not displace a newer stable release.
$latestTag = git tag --list 'v[0-9]*' --sort=-version:refname |
    Where-Object { $_ -match '^v\d+\.\d+\.\d+$' } | Select-Object -First 1
if ($Branch -eq 'main' -and -not $version.PreReleaseLabel -and $version -ge [semver]$latestTag.Substring(1)) {
    $options += '--latest'
} else {
    $options += '--latest=false'
}

Write-Host "gh release create $tag $options"
if ($Publish) {
    gh release create $tag @options
    if ($LASTEXITCODE -ne 0) { throw "Failed to create release $tag." }
}
