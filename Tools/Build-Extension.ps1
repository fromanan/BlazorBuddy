[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $ArtifactsDirectory,
    [Parameter(Mandatory)][string] $OutputDirectory,
    [string] $PublishDirectory
)

$ErrorActionPreference = 'Stop'
$repository = Split-Path -Parent $PSScriptRoot
$artifacts = [IO.Path]::GetFullPath($ArtifactsDirectory)
$output = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw "Choose a fresh extension output directory." }

$project = Join-Path $repository 'Extension/Extension.csproj'
$publishArgs = @($project, '--configuration', 'Release', '--artifacts-path', $artifacts, '--nologo')
$published = Join-Path $artifacts 'publish/Extension/release/wwwroot'
if ($PublishDirectory) {
    $PublishDirectory = [IO.Path]::GetFullPath($PublishDirectory)
    if (Test-Path -LiteralPath $PublishDirectory) { throw "Choose a fresh .NET publish directory." }
    $publishArgs += @('--output', $PublishDirectory)
    $published = Join-Path $PublishDirectory 'wwwroot'
}
dotnet publish @publishArgs
if ($LASTEXITCODE) { throw "Blazor publish failed with exit code $LASTEXITCODE." }

$payload = [System.Collections.Generic.List[object]]::new()
function Copy-Payload([string] $Source, [string] $Relative) {
    if ([IO.Path]::IsPathRooted($Relative) -or $Relative -split '[/\\]' -contains '..') {
        throw "Extension payload path escapes its bundle: $Relative"
    }
    $destination = Join-Path $output $Relative
    if (Test-Path -LiteralPath $destination) { throw "Duplicate extension asset: $Relative" }
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination))
    Copy-Item -LiteralPath $Source -Destination $destination
    $expected = (Get-FileHash -LiteralPath $Source -Algorithm SHA256).Hash
    if ((Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -ne $expected) {
        throw "Extension asset copy failed verification: $Relative"
    }
    $payload.Add([ordered]@{ path=$Relative.Replace('\','/'); sha256=$expected; bytes=(Get-Item -LiteralPath $destination).Length })
}

function Copy-PayloadTree([string] $Source, [string] $Prefix, [switch] $Published) {
    foreach ($file in Get-ChildItem -LiteralPath $Source -Recurse -File) {
        if ($Published -and $file.Extension -in '.br','.gz') { continue }
        $relative = [IO.Path]::GetRelativePath($Source, $file.FullName).Replace('\','/')
        if ($Published -and $relative.StartsWith('_framework/')) {
            $relative = 'runtime/' + $relative.Substring('_framework/'.Length)
        }
        if ($Published -and $relative.StartsWith('_content/MudBlazor/')) {
            $relative = 'vendor/mudblazor/' + $relative.Substring('_content/MudBlazor/'.Length)
        }
        Copy-Payload $file.FullName ($Prefix + $relative)
    }
}

Copy-PayloadTree $published '' -Published
Copy-PayloadTree (Join-Path $repository 'Application/wwwroot') ''
foreach ($name in 'worker.js','pair.html','pair.js') {
    Copy-Payload (Join-Path $repository "BrowserCompanion/$name") $name
}
[ordered]@{ files=@($payload | Sort-Object path) } |
    ConvertTo-Json -Depth 4 |
    Set-Content -Encoding utf8 -LiteralPath "$output.payload.json"
Write-Output $output
