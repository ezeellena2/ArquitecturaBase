$ErrorActionPreference = 'Stop'
$cases = Get-Content "$PSScriptRoot/cases.json" -Raw | ConvertFrom-Json -AsHashtable
. "$PSScriptRoot/verify.ps1"

function Assert-Blocked([scriptblock]$Action) {
    try { & $Action | Out-Null }
    catch [System.IO.InvalidDataException] { return }
    throw 'Expected a controlled rejection.'
}

foreach ($case in $cases) {
    if ($case.request) {
        $query = ConvertTo-Count $case.request
        if ($query.function -cne 'count' -or $query.field -cne '*') { throw 'Wrong aggregation.' }
        Assert-Answer $case $case.request $case.expected
    } else {
        Assert-Answer $case $null $null
        Assert-Blocked { Assert-Answer $case $null 134 }
    }
}
if ((ConvertTo-Count $cases[3].request).filter -cne 'Vendedor eq 0') { throw 'Missing zero filter.' }
Assert-Blocked { Assert-Answer $cases[1] $cases[0].request 5 }
Assert-Blocked { Assert-Answer $cases[1] $cases[0].request 2 }
Assert-Blocked { Assert-Answer $cases[1] $cases[1].request 1 }
Assert-Blocked { Assert-Answer $cases[2] $cases[2].request $null }
Assert-Blocked { Assert-Answer $cases[4] @{entity='Movimientos';operation='sum'} 134 }
foreach ($change in @(
    @{operation='delete'}, @{entity='Movimientos'}, @{entity='clientes'}, @{field='Privado'},
    @{filter='Zona eq 1'}, @{url='other'}, @{connection='other'}, @{value='3'}, @{value=$true},
    @{value=1.2}, @{value=$null}, @{value=2147483648}, @{value=@(3)}, @{value='3 or 1 eq 1'}
)) {
    $request = $cases[1].request.Clone()
    foreach ($key in $change.Keys) { $request[$key] = $change[$key] }
    Assert-Blocked { ConvertTo-Count $request }
}
Assert-Blocked { ConvertTo-Count ($cases[0].request + @{field='Zona'}) }
Assert-Blocked { ConvertTo-Count ($cases[0].request + @{value=0}) }
Assert-Blocked { ConvertTo-Count @($cases[0].request, $cases[1].request) }
Assert-Blocked { Read-CountRequest '{"entity":"Clientes","operation":"delete","operation":"count"}' }
Assert-Blocked { Read-CountRequest '[]' }
Assert-Blocked { Read-CountRequest '{"entity":"Clientes","operation":"count","field":"Zona","value":2.5}' }
$sample = '{"entity":"Clientes","status":"success","result":[{"count":0}]}'
if ((Read-CountResult $sample) -ne 0) { throw 'Real zero lost.' }
foreach ($invalid in @(
    $sample.Replace('success','error'), $sample.Replace('Clientes','Movimientos'),
    $sample.Replace('0','null'), $sample.Replace('0','-1'), $sample.Replace('0','"0"'),
    $sample.Replace('0','0,"count":1'), $sample.Replace('0','0,"row":1'),
    $sample.Replace('0}', '0},{"count":1}'), $sample.Replace(']}', '],"next":"page"}'),
    '{}','not json'
)) { Assert-Blocked { Read-CountResult $invalid } }
Write-Output 'SelfTest OK'
