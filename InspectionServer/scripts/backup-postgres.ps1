param(
    [string]$DbHost = "localhost",
    [int]$Port = 5432,
    [string]$Database = "inspection_server",
    [string]$Username = "postgres",
    [string]$OutputDir = "C:\InspectionServerBackups",
    [string]$PgDump = "pg_dump"
)

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
$file = Join-Path $OutputDir ("{0}_{1}.dump" -f $Database, (Get-Date -Format "yyyyMMdd_HHmmss"))
& $PgDump -h $DbHost -p $Port -U $Username -F c -f $file $Database
if ($LASTEXITCODE -ne 0) {
    throw "pg_dump failed with exit code $LASTEXITCODE."
}

Write-Output "Backup created: $file"
