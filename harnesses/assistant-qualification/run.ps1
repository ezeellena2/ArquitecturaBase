param(
    [switch]$Live,
    [switch]$Mock,
    [switch]$Resume,
    [string]$RunId,
    [ValidateSet("home-existing", "channel-stage5", "audio-es-en", "stage5-all", "home-authoring", "channel-authoring", "ia-authoring", "channel-dictation", "home-spreadsheets", "channel-spreadsheets", "ia-spreadsheets", "document-reading", "channel-agent", "home-documents", "channel-documents", "forms-documents", "channel-support", "channel-form-load", "helpdesk-classification", "mcp-read")]
    [string]$CaseSet = "stage5-all",
    [string]$OutputDirectory
)
$ErrorActionPreference = "Stop"
$taskProject = Join-Path $PSScriptRoot "AssistantQualification.csproj"
$taskRepository = (Resolve-Path (Join-Path $PSScriptRoot "../..")).Path
$taskArguments = @("run", "--project", $taskProject, "--")
if ($Mock -and $Live) { throw "Choose either mock or live qualification." }
if ($Mock) {
    $taskArguments += @("--mock", "--case-set", $CaseSet)
} elseif ($Live) {
    if ([string]::IsNullOrWhiteSpace($RunId) -or [string]::IsNullOrWhiteSpace($OutputDirectory)) {
        throw "Live qualification requires a run identifier and an output directory."
    }
    $taskArguments += @("--live", "--run-id", $RunId, "--repository", $taskRepository, "--case-set", $CaseSet, "--output", $OutputDirectory)
    if ($Resume) { $taskArguments += "--resume" }
} else {
    $taskArguments += @("--list", "--case-set", $CaseSet)
}
# Connection strings, key-ring values and API credentials are never arguments, printed, listed or exported.
& dotnet @taskArguments
exit $LASTEXITCODE
