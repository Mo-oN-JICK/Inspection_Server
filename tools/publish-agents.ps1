# 설비 PC에 복사할 Agent 실행 파일을 만듭니다.
# 결과물은 release\ 아래에 나오고, 각 폴더를 통째로 설비 PC에 복사하면 됩니다.
# .NET 런타임을 안에 담으므로 설비 PC에는 아무것도 미리 설치하지 않아도 됩니다.

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root "release"

foreach ($name in @("InspectionAgent", "DashboardImageAgent")) {
    $project = Join-Path $root "agents\$name"
    $target = Join-Path $out $name
    Write-Host "Publishing $name..." -ForegroundColor Cyan
    dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o $target
    if ($LASTEXITCODE -ne 0) { throw "$name publish failed" }

    Remove-Item (Join-Path $target "*.pdb") -ErrorAction SilentlyContinue
    Copy-Item (Join-Path $project "README.md") $target -Force
    Get-ChildItem $project -Filter "*.cmd" | Copy-Item -Destination $target -Force

    $example = Join-Path $project "appsettings.example.json"
    if (Test-Path $example) { Copy-Item $example $target -Force }
}

Write-Host "`nDone. 배포할 폴더:" -ForegroundColor Green
Get-ChildItem $out -Directory | ForEach-Object { Write-Host "  $($_.FullName)" }
