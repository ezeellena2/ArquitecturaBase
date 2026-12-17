#requires -Version 7.6
[CmdletBinding()]
param(
    [Parameter(Mandatory,ParameterSetName='offline')][switch]$SelfTest,
    [Parameter(Mandatory,ParameterSetName='fixture')][switch]$Fixture,
    [Parameter(ParameterSetName='fixture')][switch]$OpenAI,
    [Parameter(ParameterSetName='fixture')][ValidateLength(1,300)][string]$Pregunta
)
$ErrorActionPreference = 'Stop'
& "$PSScriptRoot/self-test.ps1"
if ($SelfTest -or !$Fixture) { return }
if ($Pregunta -and (!$OpenAI -or $Pregunta -match '\p{Cc}')) { throw 'Use -OpenAI and a single line of fictional text.' }
. "$PSScriptRoot/verify.ps1"
. "$PSScriptRoot/fixture.ps1"
. "$PSScriptRoot/dab.ps1"

function Get-Proposal([string]$Text) {
    Push-Location "$PSScriptRoot/../.."
    try {
        $output = @($Text | dotnet harnesses/sql-mcp/bin/Debug/net10.0/SqlMcp.dll --live)
        if ($LASTEXITCODE -ne 0 -or $output.Count -ne 1) { throw "Model unavailable or invalid response ($LASTEXITCODE)." }
        if ($output[0] -ceq 'clarify') { return $null }
        return Read-CountRequest $output[0]
    } finally { Pop-Location }
}

if ($OpenAI -and !(Test-Path "$PSScriptRoot/bin/Debug/net10.0/SqlMcp.dll")) { throw 'Build SqlMcp.csproj first.' }
Invoke-Fixture {
    param($sql, $controls)
    Invoke-DabSession $sql {
        param($session)
        if ($Pregunta) {
            $request = Get-Proposal $Pregunta
            if (!$request) { return 'Falta un criterio o la pregunta supera el alcance del conteo de clientes.' }
            $filter = (ConvertTo-Count $request).filter
            if (!$filter) { $filter = 'total general' }
            $count = Invoke-Count $session $request
            return "Clientes ficticios ($filter) = $count. Revisá si el filtro coincide con lo que pediste."
        }
        $cases = Get-Content "$PSScriptRoot/cases.json" -Raw | ConvertFrom-Json -AsHashtable
        $failed = 0
        foreach ($case in $cases) {
            if (!$OpenAI -and !$case.request) { continue }
            if ($case.request -and (!$controls.Contains($case.id) -or [long]$controls[$case.id] -ne $case.expected)) {
                throw 'SQL controls changed.'
            }
            $class = 'verified'
            $difference = 'none'
            try {
                $request = if ($OpenAI) { Get-Proposal $case.question } else { $case.request }
                $result = $null
                if ($request) { $result = Invoke-Count $session $request } else { $class = 'clarification' }
                Assert-Answer $case $request $result
            } catch [System.IO.InvalidDataException] {
                $failed++
                $class = 'rejected'
                $difference = 'contract-or-control'
            }
            [pscustomobject]@{case=$case.id;version='2.1.7';rounds=1;class=$class;difference=$difference}
        }
        if ($failed) { throw 'One or more cases failed verification.' }
    }
}
