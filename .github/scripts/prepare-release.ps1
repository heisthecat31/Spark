<#
.SYNOPSIS
  Works out the next Spark version, stamps it into Spark.csproj and writes the changelog.

.DESCRIPTION
  Used by .github/workflows/release.yml, but safe to run locally with -DryRun to preview.

  Version:
    * The baseline is the newest "update-X.Y.Z" tag (the existing release convention).
    * If <Version> in Spark.csproj is already higher than that tag, you bumped it by hand,
      so that version is used as-is.
    * Otherwise the tag's version is bumped. Patch by default; put "#minor" or "#major" in
      a commit message (or pick it on a manual workflow run) for a bigger bump.

  Release notes:
    * If RELEASE_NOTES_<version>.md exists in the repo, its contents are used.
    * Otherwise, one bullet per commit since the last release (merges and release commits
      are left out).
    The notes are written to release-notes.md (the GitHub release body) and prepended to
    CHANGELOG.md.

.OUTPUTS
  When running in GitHub Actions, writes version, tag, title and skip to $GITHUB_OUTPUT.
#>
[CmdletBinding()]
param(
	[ValidateSet('auto', 'patch', 'minor', 'major')]
	[string]$Bump = 'auto',
	[string]$Repo = 'heisthecat31/Spark',
	[switch]$DryRun
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = (git rev-parse --show-toplevel).Trim()
$csproj = Join-Path $root 'Spark.csproj'
$changelog = Join-Path $root 'CHANGELOG.md'
$notesOut = Join-Path $root 'release-notes.md'
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Set-Output([string]$name, [string]$value) {
	Write-Host "$name=$value"
	if ($env:GITHUB_OUTPUT) { Add-Content -Path $env:GITHUB_OUTPUT -Value "$name=$value" -Encoding utf8 }
}

# --- current state ------------------------------------------------------------------------

$csprojText = [IO.File]::ReadAllText($csproj)
$m = [regex]::Match($csprojText, '<Version>\s*(\d+)\.(\d+)\.(\d+)\s*</Version>')
if (-not $m.Success) { throw "Couldn't find <Version>X.Y.Z</Version> in Spark.csproj" }
$csprojVersion = [version]"$($m.Groups[1].Value).$($m.Groups[2].Value).$($m.Groups[3].Value)"

$lastTag = $null
$lastVersion = [version]'0.0.0'
foreach ($t in (git tag --list 'update-*')) {
	if ($t -match '^update-(\d+\.\d+\.\d+)$') {
		$v = [version]$Matches[1]
		if ($v -gt $lastVersion) { $lastVersion = $v; $lastTag = $t }
	}
}
Write-Host "Last release tag: $lastTag ($lastVersion); Spark.csproj says $csprojVersion"

# Commits since the last release, oldest first, minus merges and our own release commits.
$range = if ($lastTag) { "$lastTag..HEAD" } else { 'HEAD' }
# One git call per commit: PowerShell splits native output into lines, so a single
# "git log" of multi-line messages can't be parsed reliably.
$commits = @(git rev-list --no-merges --reverse $range |
	Where-Object { $_.Trim() } |
	ForEach-Object {
		$sha = $_.Trim()
		[pscustomobject]@{
			Sha     = $sha
			Subject = ((git log -1 --format=%s $sha) -join ' ').Trim()
			Body    = ((git log -1 --format=%b $sha) -join "`n").Trim()
		}
	} |
	Where-Object { $_.Subject -notmatch '^Release \d+\.\d+\.\d+' })

if ($commits.Count -eq 0 -and $csprojVersion -le $lastVersion) {
	Write-Host 'Nothing new since the last release; skipping.'
	Set-Output 'skip' 'true'
	return
}

# --- next version -------------------------------------------------------------------------

if ($csprojVersion -gt $lastVersion) {
	$newVersion = $csprojVersion
	Write-Host "Using hand-set version $newVersion from Spark.csproj."
}
else {
	if ($Bump -eq 'auto') {
		$allText = ($commits | ForEach-Object { "$($_.Subject)`n$($_.Body)" }) -join "`n"
		# Only a standalone token counts, so prose like "#minor/#major" in a message doesn't bump.
		$Bump = if ($allText -match '(?m)(^|\s)#major(\s|$)') { 'major' }
		elseif ($allText -match '(?m)(^|\s)#minor(\s|$)') { 'minor' }
		else { 'patch' }
	}
	$newVersion = switch ($Bump) {
		'major' { [version]::new($lastVersion.Major + 1, 0, 0) }
		'minor' { [version]::new($lastVersion.Major, $lastVersion.Minor + 1, 0) }
		default { [version]::new($lastVersion.Major, $lastVersion.Minor, $lastVersion.Build + 1) }
	}
	Write-Host "Bumping $Bump`: $lastVersion -> $newVersion"
}

$ver = $newVersion.ToString(3)
$tag = "update-$ver"
if (git tag --list $tag) { throw "Tag $tag already exists." }

# --- release notes ------------------------------------------------------------------------

$handWritten = Join-Path $root "RELEASE_NOTES_$ver.md"
if (Test-Path $handWritten) {
	Write-Host "Using hand-written notes from RELEASE_NOTES_$ver.md"
	$body = [IO.File]::ReadAllText($handWritten).Trim()
	# Drop a leading "# Spark x.y.z" heading; CHANGELOG.md and the release title supply one.
	$body = ($body -replace '^\#\s+Spark\s+\S+\s*\r?\n', '').Trim()
}
else {
	$lines = foreach ($c in $commits) {
		$s = ($c.Subject -replace '(^|\s)#(major|minor|patch)(?=\s|$)', '' -replace '\s*\[(skip|no) release\]', '').Trim()
		if ($s) { "- $s ([``$($c.Sha.Substring(0, 7))``](https://github.com/$Repo/commit/$($c.Sha)))" }
	}
	$body = if ($lines) { $lines -join "`n" } else { "- Version bump." }
}

if ($lastTag) {
	$body += "`n`n**Full changes:** https://github.com/$Repo/compare/$lastTag...$tag"
}

$date = (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd')
# In CHANGELOG.md each release is a "##" heading, so push the notes' own headings below it.
$changelogBody = [regex]::Replace($body, '(?m)^#{1,2}(?=\s)', '###')
$section = "## [$ver] - $date`n`n$changelogBody`n"

# --- write --------------------------------------------------------------------------------

if ($DryRun) {
	Write-Host "`n----- DRY RUN: would release $ver ($tag) with notes -----`n$section"
	Set-Output 'skip' 'false'
	Set-Output 'version' $ver
	Set-Output 'tag' $tag
	Set-Output 'title' "Update $ver"
	return
}

$csprojText = [regex]::Replace($csprojText, '<Version>[^<]*</Version>', "<Version>$ver</Version>", 1)
$csprojText = [regex]::Replace($csprojText, '<PackageVersion>[^<]*</PackageVersion>', "<PackageVersion>$ver</PackageVersion>", 1)
[IO.File]::WriteAllText($csproj, $csprojText, $utf8)

$header = "# Changelog`n`nAll notable changes to Spark. New entries are added automatically by the release workflow.`n"
$existing = if (Test-Path $changelog) { [IO.File]::ReadAllText($changelog) -replace '\r\n', "`n" } else { $header }
$idx = $existing.IndexOf("`n## ")
$newChangelog = if ($idx -ge 0) {
	$existing.Substring(0, $idx + 1) + $section + "`n" + $existing.Substring($idx + 1)
}
else {
	$existing.TrimEnd() + "`n`n" + $section
}
[IO.File]::WriteAllText($changelog, $newChangelog, $utf8)
[IO.File]::WriteAllText($notesOut, $body + "`n", $utf8)

Set-Output 'skip' 'false'
Set-Output 'version' $ver
Set-Output 'tag' $tag
Set-Output 'title' "Update $ver"
