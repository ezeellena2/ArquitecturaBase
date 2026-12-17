function Invoke-FixtureSql([string]$Container, [string]$Query) {
    $lines = $Query | docker exec -i $Container sh -c 'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -l 2 -t 12 -b -h -1 -W -s ","' 2>$null
    if ($LASTEXITCODE -ne 0) { return $null }
    return ($lines -join "`n").Trim()
}

function Invoke-Fixture([scriptblock]$Test) {
    $admin = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24)) + 'Az7!'
    $reader = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24)) + 'Bg5!'
    $container = $null
    try {
        $previous = $env:MSSQL_SA_PASSWORD
        try {
            $env:MSSQL_SA_PASSWORD = $admin
            $container = docker run --rm -d -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD -e MSSQL_PID=Developer -p 127.0.0.1::1433 mcr.microsoft.com/mssql/server:2022-latest
            if ($LASTEXITCODE -ne 0 -or $container -cnotmatch '^[0-9a-f]{64}$') { throw 'Cannot start SQL Server.' }
        } finally { $env:MSSQL_SA_PASSWORD = $previous }
        $port = docker port $container 1433/tcp
        if ($port -notmatch '^127\.0\.0\.1:(\d+)$') { throw 'Unexpected SQL binding.' }
        $address = "127.0.0.1,$($Matches[1])"
        $timeout = [Diagnostics.Stopwatch]::StartNew()
        while (!(Invoke-FixtureSql $container "SET NOCOUNT ON; SELECT 1;")) {
            if ($timeout.Elapsed.TotalSeconds -gt 75) { throw 'SQL Server did not start.' }
            Start-Sleep -Seconds 1
        }
        $script = Get-Content "$PSScriptRoot/fixture.sql" -Raw
        $controls = Invoke-FixtureSql $container $script.Replace('$(ReaderPassword)', $reader)
        if ($controls -notmatch '(?m)^([0-9]+,[0-9]+,[0-9]+,[0-9]+)\s*$') { throw 'Invalid SQL controls.' }
        $values = $Matches[1].Split(',')
        $sql = "Server=$address;Database=Fixture;User Id=FixtureReader;Password=$reader;Encrypt=True;TrustServerCertificate=True;Connect Timeout=5"
        & $Test $sql @{total=$values[0];zone=$values[1];absent=$values[2];'zero-code'=$values[3]}
    } finally {
        if ($container -cmatch '^[0-9a-f]{64}$') {
            docker rm -f $container | Out-Null
            if ($LASTEXITCODE -ne 0) { throw 'Failed to remove SQL fixture.' }
        }
    }
}
