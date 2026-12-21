<#
.SYNOPSIS
Elige las clases de integración que corre una parte del CI (AB-439).

.DESCRIPTION
Cada trabajo de integración de deploy.yml lo corre con su número de parte y el mismo total. Todos arman el mismo reparto,
porque sólo depende del ensamblado compilado y de api-test-durations.json: de la clase más lenta a la más rápida (y por
nombre, en orden ordinal, si tardan lo mismo), cada una va a la parte que menos suma. Una clase que no figura en la
medición pesa el promedio de las medidas, y ninguna pesa menos de un segundo: si no, las que midieron 0 irían todas a la
misma parte. Escribe una clase por línea, con su nombre completo, y el reparto entero en el error estándar para el log.
Falla si la parte queda vacía, porque --filter-class sin clases correría todas.

.EXAMPLE
pwsh -NoProfile -File select-ci-test-part.ps1 -Assembly bin/Release/net10.0/ArquitecturaBase.Api.IntegrationTests.dll -Part 2 -Parts 6
#>
param(
    [Parameter(Mandatory)] [string] $Assembly,
    [Parameter(Mandatory)] [int] $Part,
    [Parameter(Mandatory)] [int] $Parts
)

$ErrorActionPreference = 'Stop'
if ($Parts -lt 1 -or $Part -lt 1 -or $Part -gt $Parts) { throw "Part $Part is not between 1 and $Parts." }

$listing = @(& dotnet $Assembly -noAutoReporters -noColor -list classes/json)
if ($LASTEXITCODE -ne 0) { throw "Listing the test classes exited with $LASTEXITCODE." }
$classes = $null
foreach ($line in $listing) {
    $text = "$line".Trim()
    if (-not $text.StartsWith('[')) { continue }
    try { $parsed = [string[]] (ConvertFrom-Json -InputObject $text -NoEnumerate) } catch { continue }
    if ($null -ne $classes) { throw 'Expected a single JSON listing of xUnit classes.' }
    $classes = $parsed
}
if ($null -eq $classes -or $classes.Count -eq 0) { throw 'xUnit listed no test classes.' }

$prefix = 'ArquitecturaBase.Api.IntegrationTests.'
$measured = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'api-test-durations.json') | ConvertFrom-Json -AsHashtable
$average = ($measured.Values | Measure-Object -Average).Average
$items = [System.Collections.Generic.List[object]]::new()
foreach ($name in $classes) {
    $short = $name.StartsWith($prefix, [StringComparison]::Ordinal) ? $name.Substring($prefix.Length) : $name
    $seconds = [Math]::Max(1.0, ($measured.ContainsKey($short) ? [double] $measured[$short] : [double] $average))
    $items.Add([pscustomobject] @{ Name = $name; Seconds = $seconds })
}
$items.Sort([Comparison[object]] {
    param($left, $right)
    $bySeconds = $right.Seconds.CompareTo($left.Seconds)
    if ($bySeconds -ne 0) { $bySeconds } else { [string]::CompareOrdinal($left.Name, $right.Name) }
})

$loads = [double[]]::new($Parts)
$assigned = [System.Collections.Generic.List[string][]]::new($Parts)
for ($index = 0; $index -lt $Parts; $index++) { $assigned[$index] = [System.Collections.Generic.List[string]]::new() }
foreach ($item in $items) {
    $lightest = 0
    for ($index = 1; $index -lt $Parts; $index++) { if ($loads[$index] -lt $loads[$lightest]) { $lightest = $index } }
    $loads[$lightest] += $item.Seconds
    $assigned[$lightest].Add($item.Name)
}

for ($index = 0; $index -lt $Parts; $index++) {
    [Console]::Error.WriteLine(('Part {0}/{1}: {2} classes, {3:0.0} measured minutes{4}' -f ($index + 1), $Parts,
        $assigned[$index].Count, ($loads[$index] / 60), ($index -eq $Part - 1 ? ' (this job)' : '')))
}
if ($assigned[$Part - 1].Count -eq 0) { throw "Part $Part of $Parts has no classes." }
$assigned[$Part - 1]
