function Stop-Invalid {
    throw [System.IO.InvalidDataException]::new('Invalid operation or incomplete answer.')
}

function Read-ClosedObject([string]$Json) {
    if ($Json.Length -gt 4096) { Stop-Invalid }
    $options = [Text.Json.JsonDocumentOptions]::new()
    $options.AllowDuplicateProperties = $false
    $options.MaxDepth = 5
    try {
        $doc = [Text.Json.JsonDocument]::Parse($Json, $options)
        if ($doc.RootElement.ValueKind -ne [Text.Json.JsonValueKind]::Object) { Stop-Invalid }
        return ConvertFrom-Json $Json -AsHashtable -DateKind String
    } catch { Stop-Invalid }
    finally { if ($doc) { $doc.Dispose() } }
}

function Read-CountRequest([string]$Json) {
    $request = Read-ClosedObject $Json
    ConvertTo-Count $request | Out-Null
    return $request
}

function Read-CountResult([string]$Json) {
    $data = Read-ClosedObject $Json
    if ($data.Keys.Where({ $_ -cnotin 'status','entity','message','result' }).Count -or
        $data.status -isnot [string] -or $data.status -cne 'success' -or
        $data.entity -isnot [string] -or $data.entity -cne 'Clientes' -or
        $data.result -isnot [array] -or $data.result.Length -ne 1) { Stop-Invalid }
    $row = $data.result[0]
    if ($row -isnot [System.Collections.IDictionary] -or $row.Keys.Count -ne 1 -or
        !$row.Contains('count') -or $row['count'] -isnot [long] -or $row['count'] -lt 0) { Stop-Invalid }
    return $row['count']
}

function ConvertTo-Count($Request) {
    if ($Request -isnot [System.Collections.IDictionary] -or
        $Request.Keys.Where({ $_ -cnotin 'operation','entity','field','value' }).Count -or
        $Request.entity -isnot [string] -or $Request.entity -cne 'Clientes' -or
        $Request.operation -isnot [string] -or $Request.operation -cne 'count') { Stop-Invalid }
    $query = @{entity='Clientes';function='count';field='*'}
    if ($Request.Contains('field') -or $Request.Contains('value')) {
        if ($Request.field -isnot [string] -or $Request.field -cnotin 'Zona','Vendedor' -or
            ($Request.value -isnot [int] -and $Request.value -isnot [long]) -or
            $Request.value -lt [int]::MinValue -or $Request.value -gt [int]::MaxValue) { Stop-Invalid }
        $query.filter = "$($Request.field) eq $($Request.value)"
    }
    return $query
}

function Assert-Answer($Case, $Request, $Answer) {
    if ($Case.expected -is [string] -and $Case.expected -ceq 'clarify') {
        if ($null -ne $Request -or $null -ne $Answer) { Stop-Invalid }
        return
    }
    $actual = ConvertTo-Count $Request
    $expected = ConvertTo-Count $Case.request
    if ($actual.filter -cne $expected.filter -or
        ($Answer -isnot [int] -and $Answer -isnot [long]) -or $Answer -lt 0 -or
        $Answer -ne $Case.expected) { Stop-Invalid }
}
