param([string]$Directory = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Directory).Path
$manifest = Get-Content -LiteralPath (Join-Path $root 'download.json') -Raw | ConvertFrom-Json
if ($manifest.schemaVersion -ne 1 -or $manifest.image -notmatch '^shoal-[0-9]{4}\.[0-9]{2}\.[0-9]{2}-x86_64\.iso$' -or $manifest.sha256 -notmatch '^[a-f0-9]{64}$') { throw 'Invalid Shoal download manifest.' }
$target = Join-Path $root $manifest.image
if (Test-Path -LiteralPath $target) { throw 'The ISO already exists; preserving it.' }
$parts = @($manifest.parts)
if ($parts.Count -lt 1 -or $parts.Count -gt 99) { throw 'Invalid part count.' }
$total = [long]0
for ($index = 0; $index -lt $parts.Count; $index++) {
    $part = $parts[$index]
    $expectedName = '{0}.part{1:d2}' -f $manifest.image, ($index + 1)
    if ($part.name -cne $expectedName -or $part.sha256 -notmatch '^[a-f0-9]{64}$' -or [long]$part.bytes -lt 1 -or [long]$part.bytes -ge 2GB) { throw 'Invalid part record.' }
    $path = Join-Path $root $part.name
    $item = Get-Item -LiteralPath $path
    if ($item.PSIsContainer -or $item.LinkType -or $item.Length -ne [long]$part.bytes) { throw "Missing, linked or wrong-size part: $($part.name)" }
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $part.sha256) { throw "Checksum mismatch: $($part.name)" }
    $total += $item.Length
}
if ($total -ne [long]$manifest.bytes) { throw 'Combined size differs from the manifest.' }
$output = [IO.File]::Open($target, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
try {
    foreach ($part in $parts) {
        $inputStream = [IO.File]::OpenRead((Join-Path $root $part.name))
        try { $inputStream.CopyTo($output) } finally { $inputStream.Dispose() }
    }
} finally { $output.Dispose() }
if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant() -cne $manifest.sha256) { throw 'Final ISO checksum mismatch. Do not boot this output.' }
Write-Output "Verified ISO: $target"
