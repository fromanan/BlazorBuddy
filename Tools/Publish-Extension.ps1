[CmdletBinding()]
param([switch] $KeepExistingRollback)

$ErrorActionPreference = 'Stop'
$repository = Split-Path -Parent $PSScriptRoot
$extension = Join-Path $repository 'Extension'
$bin = Join-Path $extension 'bin'
$published = Join-Path $bin 'published'
$previous = Join-Path $bin 'published-previous'
$staging = Join-Path $bin "publish-staging-$([Guid]::NewGuid().ToString('N'))"
$dotnetPublish = "$staging-dotnet"
$artifacts = Join-Path $extension 'obj/package-build'
$receiptName = 'blazorbuddy-publish-receipt.json'

function Assert-OrdinaryPath([string] $Path) {
    $item = Get-Item -LiteralPath $Path -ErrorAction SilentlyContinue
    if ($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "The publisher does not use junctions or symbolic links: $Path"
    }
}

function Assert-ManagedPackage([string] $Path) {
    Assert-OrdinaryPath $Path
    $receipt = Join-Path $Path $receiptName
    Assert-OrdinaryPath $receipt
    if (!(Test-Path -LiteralPath $receipt -PathType Leaf)) {
        throw "The directory is missing its BlazorBuddy publish receipt: $Path"
    }
    $expected = @{}
    $directories = @{}
    foreach ($file in (Get-Content -LiteralPath $receipt -Raw | ConvertFrom-Json).files) {
        $expected[$file.path] = $file.sha256
        $parent = [IO.Path]::GetDirectoryName($file.path)
        while ($parent) {
            $directories[$parent.Replace('\', '/')] = $true
            $parent = [IO.Path]::GetDirectoryName($parent)
        }
    }
    if (!$expected.ContainsKey('manifest.json')) { throw "Invalid package receipt: $receipt" }
    $files = Get-ChildItem -LiteralPath $Path -Force -Recurse
    foreach ($file in $files) {
        Assert-OrdinaryPath $file.FullName
        $relative = [IO.Path]::GetRelativePath($Path, $file.FullName).Replace('\', '/')
        if ($file.PSIsContainer) {
            if (!$directories.ContainsKey($relative)) { throw "Unexpected package directory: $($file.FullName)" }
            continue
        }
        if ($relative -eq $receiptName) { continue }
        if (!$expected.ContainsKey($relative) -or
            (Get-FileHash -LiteralPath $file.FullName).Hash -ne $expected[$relative]) {
            throw "Unexpected or modified file in managed package: $($file.FullName)"
        }
        $expected.Remove($relative)
    }
    if ($expected.Count) { throw "The managed package is incomplete: $Path" }
}

foreach ($path in $extension, $bin, (Join-Path $extension 'obj'), $artifacts) {
    Assert-OrdinaryPath $path
}
[void][IO.Directory]::CreateDirectory($bin)
$lockPath = Join-Path $bin 'blazorbuddy-publish.lock'
Assert-OrdinaryPath $lockPath
$lock = [IO.File]::Open($lockPath, 'OpenOrCreate', 'ReadWrite', 'None')
try {
    foreach ($path in $published, $previous) {
        if (Test-Path -LiteralPath $path) { Assert-ManagedPackage $path }
    }
    if (!(Test-Path -LiteralPath $published) -and (Test-Path -LiteralPath $previous)) {
        [IO.Directory]::Move($previous, $published)
    }

    & (Join-Path $PSScriptRoot 'Build-Extension.ps1') -ArtifactsDirectory $artifacts -OutputDirectory $staging -PublishDirectory $dotnetPublish |
        Where-Object { $_ -ne $staging } | Out-Host
    [IO.File]::Move("$staging.payload.json", (Join-Path $staging $receiptName))
    Assert-ManagedPackage $staging
    $resolved = (Resolve-Path -LiteralPath $dotnetPublish).ProviderPath
    Assert-OrdinaryPath $resolved
    if ($resolved -ne $dotnetPublish) { throw "Unexpected .NET publish directory: $resolved" }
    foreach ($item in Get-ChildItem -LiteralPath $resolved -Force -Recurse) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Unexpected link in .NET publish directory: $($item.FullName)"
        }
    }
    Remove-Item -LiteralPath $resolved -Recurse -ErrorAction Stop

    if ($KeepExistingRollback -and (Test-Path -LiteralPath $previous)) {
        $previous = Join-Path $bin "published-previous-$([Guid]::NewGuid().ToString('N'))"
    }
    if (Test-Path -LiteralPath $previous) {
        Assert-ManagedPackage $previous
        $resolved = (Resolve-Path -LiteralPath $previous).ProviderPath
        if ($resolved -ne $previous) { throw "Unexpected rollback directory: $resolved" }
        Remove-Item -LiteralPath $resolved -Recurse -ErrorAction Stop
    }
    if (Test-Path -LiteralPath $published) {
        [IO.Directory]::Move($published, $previous)
    }
    try {
        [IO.Directory]::Move($staging, $published)
    } catch {
        if (!(Test-Path -LiteralPath $published) -and (Test-Path -LiteralPath $previous)) {
            [IO.Directory]::Move($previous, $published)
        }
        throw
    }
    Write-Output $published
} finally {
    $lock.Dispose()
}
