param([Parameter(Mandatory = $true)][string]$SourceDirectory)
# Copia al front los ejemplos que dejó ReportsEndpointsTests con REPORTS_HTTP_OUTPUT y escribe su procedencia con la forma que
# valida httpCohort del front (artifactSet "reports").
$ErrorActionPreference = "Stop"
$backendRoot = (Resolve-Path (Join-Path $PSScriptRoot "../../../..")).Path
$sourceRoot = (Resolve-Path -LiteralPath $SourceDirectory).Path
$targetRoot = [IO.Path]::GetFullPath((Join-Path $backendRoot "../ArquitecturaBaseFront/src/test/fixtures/reports-http"))
$names = @("report-en.json", "report-es.json", "report-preview-excel-en.json", "report-preview-excel-es.json", "report-preview-pdf-es.json",
    "report-record-en.json", "report-record-es.json", "report-search-en.json", "report-search-es.json", "report-tabs-boxes-en.json", "report-tabs-boxes-es.json",
    "report-tabs-chosen-en.json", "report-tabs-chosen-es.json", "report-tabs-en.json", "report-tabs-es.json", "report-tabs-search-en.json", "report-tabs-search-es.json",
    "reports-en.json", "reports-es.json")
$testSources = @("tests/ArquitecturaBase.Api.IntegrationTests/Reports/ReportsEndpointsTests.cs", "tests/Shared/Reports/CollectionsReport.cs", "tests/Shared/Reports/SalesReport.cs")

$produced = @(Get-ChildItem -LiteralPath $sourceRoot -File | ForEach-Object { $_.Name })
if (@(Compare-Object -ReferenceObject $names -DifferenceObject $produced).Count -ne 0) {
    throw "The examples of the reports in $sourceRoot are not exactly the expected ones."
}
foreach ($name in $names) { $null = Get-Content -LiteralPath (Join-Path $sourceRoot $name) -Raw | ConvertFrom-Json }

New-Item -ItemType Directory -Force -Path $targetRoot | Out-Null
Get-ChildItem -LiteralPath $targetRoot -File | Where-Object { $_.Name -notin ($names + "provenance.json") } | Remove-Item
$captures = @(foreach ($name in $names) {
    $file = Get-Item -LiteralPath (Join-Path $sourceRoot $name)
    Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $targetRoot $name) -Force
    [ordered]@{ name = $name; length = $file.Length; sha256 = (Get-FileHash -LiteralPath (Join-Path $targetRoot $name) -Algorithm SHA256).Hash.ToLowerInvariant() }
})

$provenance = [ordered]@{
    schemaVersion = 1
    artifactSet = "reports"
    runId = (Get-Date).ToUniversalTime().ToString("yyyyMMdd-HHmmss") + "-" + [Guid]::NewGuid().ToString("N")
    generatedAtUtc = (Get-Date).ToUniversalTime().ToString("o")
    repositoryHead = (git -C $backendRoot rev-parse HEAD).Trim()
    sourceState = @(git -C $backendRoot status --short -- @testSources)
    command = "dotnet test --project tests/ArquitecturaBase.Api.IntegrationTests/ArquitecturaBase.Api.IntegrationTests.csproj -- --filter-class ArquitecturaBase.Api.IntegrationTests.Reports.ReportsEndpointsTests"
    producer = "ReportsEndpointsTests"
    sources = @(foreach ($testSource in $testSources) {
        [ordered]@{ path = $testSource; sha256 = (Get-FileHash -LiteralPath (Join-Path $backendRoot $testSource) -Algorithm SHA256).Hash.ToLowerInvariant() }
    })
    transport = "Actual HTTP with PostgreSQL and Redis Testcontainers and the invented sales and collections of the two test reports"
    captures = $captures
}
$json = ($provenance | ConvertTo-Json -Depth 5).Replace([string][char]13, "") + [char]10
[IO.File]::WriteAllText((Join-Path $targetRoot "provenance.json"), $json, [Text.UTF8Encoding]::new($false))
Write-Output "Copied the list, the sheets, the searches, the record and the previews of the test reports with their producer provenance."
