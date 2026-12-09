param([Parameter(Mandatory = $true)][string]$SourceDirectory)
# Copia al front los ejemplos que dejaron los tests con HELPDESK_HTTP_OUTPUT y escribe su procedencia con la forma que
# valida httpCohort del front, la misma de export-responses-http.ps1 (artifactSet "helpdesk").
$ErrorActionPreference = "Stop"
$backendRoot = (Resolve-Path (Join-Path $PSScriptRoot "../../../../..")).Path
$sourceRoot = (Resolve-Path -LiteralPath $SourceDirectory).Path
$targetRoot = [IO.Path]::GetFullPath((Join-Path $backendRoot "../ArquitecturaBaseFront/src/test/fixtures/helpdesk-http"))
$names = @("helpdesk-request-accepted.json", "helpdesk-video-upload.json", "helpdesk-limits.json", "helpdesk-limits-classifies.json", "helpdesk-similar.json",
    "helpdesk-requests-mine.json", "helpdesk-requests-all.json", "helpdesk-request-detail.json",
    "helpdesk-request-detail-colleague.json", "helpdesk-request-detail-followed.json", "helpdesk-request-detail-video.json",
    "helpdesk-request-detail-whatsapp.json", "helpdesk-request-detail-unnamed.json", "helpdesk-reply-accepted.json", "helpdesk-join-accepted.json", "helpdesk-settings.json",
    "helpdesk-request-detail-confirm.json", "helpdesk-request-detail-system.json", "helpdesk-confirmation-accepted.json",
    "helpdesk-requests-all-system.json", "helpdesk-refresh-requested.json", "helpdesk-refresh-failed.json")
$testSources = @("tests/ArquitecturaBase.Api.IntegrationTests/Modules/Helpdesk/HelpdeskRequestEndpointsTests.cs",
    "tests/ArquitecturaBase.Api.IntegrationTests/Modules/Helpdesk/HelpdeskSimilarRequestsTests.cs",
    "tests/ArquitecturaBase.Api.IntegrationTests/Modules/Helpdesk/HelpdeskRequestListTests.cs",
    "tests/ArquitecturaBase.Api.IntegrationTests/Modules/Helpdesk/HelpdeskRequestDetailTests.cs",
    "tests/ArquitecturaBase.Api.IntegrationTests/Modules/Helpdesk/HelpdeskReplyTests.cs",
    "tests/ArquitecturaBase.Api.IntegrationTests/Modules/Helpdesk/HelpdeskJoinTests.cs",
    "tests/ArquitecturaBase.Api.IntegrationTests/Modules/Helpdesk/HelpdeskSettingsEndpointsTests.cs",
    "tests/ArquitecturaBase.Api.IntegrationTests/Modules/Helpdesk/HelpdeskConfirmationTests.cs",
    "tests/ArquitecturaBase.Api.IntegrationTests/Modules/Helpdesk/HelpdeskSystemRequestTests.cs",
    "tests/ArquitecturaBase.Api.IntegrationTests/Modules/Helpdesk/HelpdeskSyncTests.cs")

$produced = @(Get-ChildItem -LiteralPath $sourceRoot -File | ForEach-Object { $_.Name })
if (@(Compare-Object -ReferenceObject $names -DifferenceObject $produced).Count -ne 0) {
    throw "The Soporte examples in $sourceRoot are not exactly the expected ones."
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
    artifactSet = "helpdesk"
    runId = (Get-Date).ToUniversalTime().ToString("yyyyMMdd-HHmmss") + "-" + [Guid]::NewGuid().ToString("N")
    generatedAtUtc = (Get-Date).ToUniversalTime().ToString("o")
    repositoryHead = (git -C $backendRoot rev-parse HEAD).Trim()
    sourceState = @(git -C $backendRoot status --short -- @testSources)
    command = "dotnet test --project tests/ArquitecturaBase.Api.IntegrationTests/ArquitecturaBase.Api.IntegrationTests.csproj -- --filter-class ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk.HelpdeskRequestEndpointsTests --filter-class ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk.HelpdeskSimilarRequestsTests --filter-class ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk.HelpdeskRequestListTests --filter-class ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk.HelpdeskRequestDetailTests --filter-class ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk.HelpdeskReplyTests --filter-class ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk.HelpdeskJoinTests --filter-class ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk.HelpdeskSettingsEndpointsTests --filter-class ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk.HelpdeskConfirmationTests --filter-class ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk.HelpdeskSystemRequestTests --filter-class ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk.HelpdeskSyncTests"
    producer = "HelpdeskRequestEndpointsTests, HelpdeskSimilarRequestsTests, HelpdeskRequestListTests, HelpdeskRequestDetailTests, HelpdeskReplyTests, HelpdeskJoinTests, HelpdeskSettingsEndpointsTests, HelpdeskConfirmationTests, HelpdeskSystemRequestTests and HelpdeskSyncTests"
    sources = $sources
    transport = "Actual HTTP with PostgreSQL, Redis and Azurite Testcontainers, fixture records and simulated Jira"
    captures = $captures
}
$json = ($provenance | ConvertTo-Json -Depth 5).Replace([string][char]13, "") + [char]10
[IO.File]::WriteAllText((Join-Path $targetRoot "provenance.json"), $json, [Text.UTF8Encoding]::new($false))
Write-Output "Copied the creation, video upload grant, limits, similar, list, detail, reply, join and settings responses of Soporte with their producer provenance."
