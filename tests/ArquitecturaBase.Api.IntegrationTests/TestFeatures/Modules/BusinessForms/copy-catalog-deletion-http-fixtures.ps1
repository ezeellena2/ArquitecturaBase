param([Parameter(Mandatory = $true)][string]$SourceDirectory)
# Copia al front los ejemplos que deja FormCatalogDeletionIntegrationTests con FORMS_CATALOG_DELETION_HTTP_OUTPUT y escribe
# su procedencia con la forma que valida httpCohort del front (artifactSet "catalog-deletion").
$ErrorActionPreference = "Stop"
$backendRoot = (Resolve-Path (Join-Path $PSScriptRoot "../../../../..")).Path
$sourceRoot = (Resolve-Path -LiteralPath $SourceDirectory).Path
$targetRoot = [IO.Path]::GetFullPath((Join-Path $backendRoot "../ArquitecturaBaseFront/src/test/fixtures/catalogs-http/deletion"))
$names = @(
    "detail-unused-es.json",
    "detail-used-es.json",
    "list-es.json",
    "list-en.json",
    "list-without-forms-read-es.json",
    "in-use-es.json",
    "in-use-en.json",
    "revision-conflict-es.json"
)
$testSources = @("tests/ArquitecturaBase.Api.IntegrationTests/Modules/BusinessForms/FormCatalogDeletionIntegrationTests.cs")

$produced = @(Get-ChildItem -LiteralPath $sourceRoot -File | ForEach-Object { $_.Name })
if (@(Compare-Object -ReferenceObject $names -DifferenceObject $produced).Count -ne 0) {
    throw "The catalog deletion examples in $sourceRoot are not exactly the eight expected ones."
}
foreach ($name in $names) { $null = Get-Content -LiteralPath (Join-Path $sourceRoot $name) -Raw | ConvertFrom-Json }

New-Item -ItemType Directory -Force -Path $targetRoot | Out-Null
Get-ChildItem -LiteralPath $targetRoot -File | Where-Object { $_.Name -notin ($names + "provenance.json") } | Remove-Item
$captures = @(foreach ($name in $names) {
    $file = Get-Item -LiteralPath (Join-Path $sourceRoot $name)
    $sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $targetRoot $name) -Force
    if ((Get-FileHash -LiteralPath (Join-Path $targetRoot $name) -Algorithm SHA256).Hash.ToLowerInvariant() -ne $sha256) {
        throw "Copied HTTP bytes do not match their source: $name."
    }
    [ordered]@{ name = $name; length = $file.Length; sha256 = $sha256 }
})
$sources = @(foreach ($testSource in $testSources) {
    [ordered]@{ path = $testSource; sha256 = (Get-FileHash -LiteralPath (Join-Path $backendRoot $testSource) -Algorithm SHA256).Hash.ToLowerInvariant() }
})

$provenance = [ordered]@{
    schemaVersion = 1
    artifactSet = "catalog-deletion"
    runId = (Get-Date).ToUniversalTime().ToString("yyyyMMdd-HHmmss") + "-" + [Guid]::NewGuid().ToString("N")
    generatedAtUtc = (Get-Date).ToUniversalTime().ToString("o")
    repositoryHead = (git -C $backendRoot rev-parse HEAD).Trim()
    sourceState = @(git -C $backendRoot status --short -- @testSources)
    command = "dotnet test --project tests/ArquitecturaBase.Api.IntegrationTests/ArquitecturaBase.Api.IntegrationTests.csproj -- --filter-class ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms.FormCatalogDeletionIntegrationTests"
    producer = "FormCatalogDeletionIntegrationTests"
    sources = $sources
    transport = "Actual HTTP; PostgreSQL/Redis Testcontainers"
    captures = $captures
}
$json = ($provenance | ConvertTo-Json -Depth 5).Replace([string][char]13, "") + [char]10
[IO.File]::WriteAllText((Join-Path $targetRoot "provenance.json"), $json, [Text.UTF8Encoding]::new($false))
Write-Output "Copied the eight catalog deletion HTTP responses with their producer provenance."
