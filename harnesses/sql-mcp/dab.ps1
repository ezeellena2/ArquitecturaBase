function Invoke-DabRpc($Session, [string]$Method, [hashtable]$Parameters) {
    $call = @{jsonrpc='2.0';method=$Method;params=$Parameters}
    $notify = $Method -eq 'notifications/initialized'
    if (!$notify) { $Session.id++; $call.id = $Session.id }
    $p = $Session.process
    $p.StandardInput.WriteLine(($call | ConvertTo-Json -Depth 12 -Compress))
    $p.StandardInput.Flush()
    if ($notify) { return }
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($timer.Elapsed.TotalSeconds -lt 40) {
        $line = $p.StandardOutput.ReadLineAsync().WaitAsync([TimeSpan]::FromSeconds(40) - $timer.Elapsed).GetAwaiter().GetResult()
        if ($null -eq $line) { throw 'SQL MCP Server closed its output.' }
        if (!$line.StartsWith('{')) { continue }
        $reply = ConvertFrom-Json $line -AsHashtable
        if ($reply.id -ne $call.id) { continue }
        if ($reply.error -or !$reply.result -or $reply.result.isError) { throw "SQL MCP Server failed at $Method." }
        return $reply.result
    }
    throw 'SQL MCP Server timed out.'
}

function Invoke-DabSession([string]$Sql, [scriptblock]$Test) {
    $path = "$PSScriptRoot/../../.test-artifacts/sql-mcp/tools"
    $exe = @(Get-ChildItem $path -Force -Recurse -Filter Microsoft.DataApiBuilder.exe -File)
    if ($exe.Count -ne 1) { throw 'Install DAB 2.1.7 as described in README.md.' }
    $start = [Diagnostics.ProcessStartInfo]::new($exe[0].FullName, 'start --mcp-stdio role:reader --log-level Warning -c dab-config.json')
    $start.WorkingDirectory = $PSScriptRoot
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardInput = $start.RedirectStandardOutput = $start.RedirectStandardError = $true
    $start.StandardInputEncoding = [Text.UTF8Encoding]::new($false)
    $start.StandardOutputEncoding = [Text.Encoding]::UTF8
    $start.Environment.Clear()
    foreach ($key in 'PATH','SystemRoot','TEMP','TMP','USERPROFILE','DOTNET_ROOT','LOCALAPPDATA','APPDATA','ProgramFiles') {
        $value = [Environment]::GetEnvironmentVariable($key)
        if ($value) { $start.Environment[$key] = $value }
    }
    $start.Environment['DAB_SQL'] = $Sql
    $start.Environment['ASPNETCORE_URLS'] = 'http://127.0.0.1:0'
    $start.Environment['DOTNET_ENVIRONMENT'] = 'Development'
    $p = [Diagnostics.Process]::Start($start)
    try {
        $p.BeginErrorReadLine()
        $session = @{process=$p;id=0}
        $info = Invoke-DabRpc $session initialize @{protocolVersion='2025-06-18';capabilities=@{};clientInfo=@{name='fixture';version='1'}}
        if ($info.serverInfo.version -cne '2.1.7') { throw 'Unexpected DAB version.' }
        Invoke-DabRpc $session notifications/initialized @{}
        $tools = (Invoke-DabRpc $session tools/list @{}).tools
        if (($tools.name | Sort-Object) -join ',' -cne 'aggregate_records,describe_entities,read_records') { throw 'Unexpected tools.' }
        foreach ($tool in $tools) {
            $types = $tool.inputSchema.properties
            $shape = switch ($tool.name) {
                'aggregate_records' { $types.groupby.type -ceq 'array' -and $types.having.type -ceq 'object' }
                'describe_entities' { $types.entities.type -ceq 'array' }
                'read_records' { $types.orderby.type -ceq 'array' }
            }
            if (!$shape) { throw 'Review native tool schema before continuing.' }
        }
        & $Test $session
    } finally {
        if (!$p.HasExited) {
            $p.StandardInput.Close()
            if (!$p.WaitForExit(3000)) { $p.Kill($true); $p.WaitForExit() }
        }
        $p.Dispose()
    }
}

function Invoke-Count($Session, $Request) {
    $query = ConvertTo-Count $Request
    $reply = Invoke-DabRpc $Session tools/call @{name='aggregate_records';arguments=$query}
    if ($reply.content.Count -ne 1 -or $reply.content[0].type -cne 'text') { Stop-Invalid }
    return Read-CountResult $reply.content[0].text
}
