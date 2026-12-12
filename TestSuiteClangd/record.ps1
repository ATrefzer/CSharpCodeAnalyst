<#
.SYNOPSIS
    Re-records Tests/TestData/clangd-fixture-index.yaml from this fixture with clangd-indexer in Docker.
.PARAMETER RawDirectory
    Optional directory that also receives the unfiltered index (large, never commit it).
#>
param(
    [string]$RawDirectory
)

$ErrorActionPreference = "Stop"

$fixture = $PSScriptRoot
$testData = Join-Path (Split-Path $fixture -Parent) "Tests\TestData"
$image = "csca-clangd-fixture"

docker build -t $image (Join-Path $fixture "docker")
if ($LASTEXITCODE -ne 0) { throw "docker build failed" }

$arguments = @("run", "--rm", "-v", "${fixture}:/fixture:ro", "-v", "${testData}:/out")
if ($RawDirectory) {
    New-Item -ItemType Directory -Force $RawDirectory | Out-Null
    $arguments += @("-v", "$((Resolve-Path $RawDirectory).Path):/raw")
}

docker @arguments $image
if ($LASTEXITCODE -ne 0) { throw "recording failed" }
