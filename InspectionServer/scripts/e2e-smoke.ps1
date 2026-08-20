param(
    [string]$ServerUrl = "http://localhost:18080",
    [Parameter(Mandatory)] [string]$ApiKey,
    [string]$MachineId = "E2ESMOKE_FASTEN"
)

$health = Invoke-RestMethod -Uri "$($ServerUrl.TrimEnd('/'))/healthz"
if ($health.status -ne "ok") { throw "Health check failed." }

$now = [DateTimeOffset]::UtcNow
$periodEnd = [DateTimeOffset]::new($now.Year, $now.Month, $now.Day, $now.Hour, 0, 0, [TimeSpan]::Zero)
$payload = @{
    machine_id = $MachineId
    period_start = $periodEnd.AddHours(-1).ToString("O")
    period_end = $periodEnd.ToString("O")
    class_count = @{ ok = 10; ng = 0 }
    cluster = @{ smoke = 10 }
} | ConvertTo-Json -Depth 4

$headers = @{ "X-API-Key" = $ApiKey }
$first = Invoke-RestMethod -Method Post -Uri "$($ServerUrl.TrimEnd('/'))/api/v1/reports/hourly" -Headers $headers -ContentType "application/json" -Body $payload
$second = Invoke-RestMethod -Method Post -Uri "$($ServerUrl.TrimEnd('/'))/api/v1/reports/hourly" -Headers $headers -ContentType "application/json" -Body $payload
if (-not $first.saved -or -not $second.saved -or $first.received_id -ne $second.received_id) {
    throw "Hourly duplicate self-check failed."
}

Write-Output "PASS: health, hourly save, and duplicate handling ($($first.status), id=$($first.received_id))."
