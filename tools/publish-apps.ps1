# 배포용 실행 파일을 만듭니다.
#   ServerControlPanel  서버 PC 에서 설정과 시작을 담당하는 관리 앱
#   InspectionAgent     설비 PC 의 집계 자동 전송
#   DashboardImageAgent 설비 PC 의 이미지 전송
# 결과물은 release\ 아래에 나오고, 각 폴더를 통째로 설비 PC에 복사하면 됩니다.
# .NET 런타임을 안에 담으므로 설비 PC에는 아무것도 미리 설치하지 않아도 됩니다.

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root "release"

foreach ($item in @(
    @{ Name = "ServerControlPanel";  Path = "tools" },
    @{ Name = "InspectionAgent";     Path = "agents" },
    @{ Name = "DashboardImageAgent"; Path = "agents" }
)) {
    $name = $item.Name
    $project = Join-Path $root "$($item.Path)\$name"
    $target = Join-Path $out $name
    Write-Host "Publishing $name..." -ForegroundColor Cyan
    dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o $target
    if ($LASTEXITCODE -ne 0) { throw "$name publish failed" }

    Remove-Item (Join-Path $target "*.pdb") -ErrorAction SilentlyContinue
    $readme = Join-Path $project "README.md"
    if (Test-Path $readme) { Copy-Item $readme $target -Force }
    Get-ChildItem $project -Filter "*.cmd" | Copy-Item -Destination $target -Force

    $example = Join-Path $project "appsettings.example.json"
    if (Test-Path $example) { Copy-Item $example $target -Force }
}

Write-Host "`nDone. 배포할 폴더:" -ForegroundColor Green
Get-ChildItem $out -Directory | ForEach-Object { Write-Host "  $($_.FullName)" }
