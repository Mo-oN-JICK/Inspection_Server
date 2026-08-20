# InspectionServer

Inspection Agent용 ASP.NET Core Web API 서버입니다. TCP `18080` 포트로 수신하며, 보고서를 PostgreSQL에 저장하고 `/swagger`에서 API를 제공합니다.

## 실행 파일과 콘솔 Setup

Windows x64 self-contained 배포본은 `..\release\InspectionServer`에 있습니다. .NET Runtime을 별도로 설치하지 않아도 됩니다.

1. Server PC에 `InspectionServer` 폴더 전체를 복사합니다.
2. `Setup-InspectionServer.cmd`를 더블클릭합니다.
3. 콘솔 창에서 PostgreSQL host/port/database/user/password, API Key, Server URL을 입력합니다. Enter를 누르면 기존 값을 유지합니다.
4. `Check-InspectionServer.cmd`를 더블클릭해 PostgreSQL 연결을 확인합니다.
5. `InspectionServer.exe`를 실행합니다.

`--show-config`는 비밀번호와 API Key를 가린 상태로 현재 설정을 출력합니다.

```powershell
.\InspectionServer.exe --show-config
```

소스 변경 후 실행 파일을 다시 만들려면 workspace 루트에서 실행합니다.

```powershell
.\publish-windows.ps1
```

## PostgreSQL 준비

PostgreSQL 관리자 계정으로 데이터베이스와 최소 권한 로그인 계정을 생성합니다.

```sql
CREATE ROLE inspection_app LOGIN PASSWORD 'replace-this-password';
CREATE DATABASE inspection_server OWNER inspection_app;
```

실행 전에 연결 문자열과 API Key를 소스 코드 밖에서 설정합니다.

```powershell
$env:ConnectionStrings__InspectionDb = "Host=localhost;Port=5432;Database=inspection_server;Username=inspection_app;Password=replace-this-password"
$env:Security__ApiKey = "replace-with-a-long-random-secret"
```

`appsettings.json`의 값은 개발용 예시입니다. 서버 시작 시 EF Core migration이 적용되어 `machines`, `hourly_reports`, `model_change_reports`, `machine_snapshots`, `agent_requests` 테이블을 생성합니다. 수동 배포용 idempotent SQL 스크립트는 `Migrations/initial.sql`에 있습니다.

설비 등록은 PostgreSQL에서 수행합니다.

```sql
INSERT INTO machines (machine_id, display_name, created_at)
VALUES ('LINE01_FASTEN', 'Line 01 Fasten', NOW());
```

등록되지 않은 유효한 `machine_id`의 보고서도 `is_registered = false`로 저장되며, 응답은 `status: unregistered`입니다. 이는 저장 성공입니다.

## 실행

```powershell
dotnet restore
dotnet run
```

`http://localhost:18080/swagger`를 열고 **Authorize**에서 `X-API-Key` 값을 입력합니다. 요청 예시는 `InspectionServer.http`에 있습니다.

서버 PC의 인바운드 TCP 18080 방화벽 규칙을 추가합니다.

```powershell
New-NetFirewallRule -DisplayName "InspectionServer TCP 18080" -Direction Inbound -Protocol TCP -LocalPort 18080 -Action Allow
```

## API

`/api/v1/*`의 모든 엔드포인트에는 `X-API-Key` 헤더가 필요합니다.

| 메서드 | 엔드포인트 | 설명 |
| --- | --- | --- |
| POST | `/api/v1/reports/hourly` | 시간별 보고서 저장. 중복 키: `machine_id + period_start + period_end` |
| POST | `/api/v1/reports/model-changes` | 모델 변경 보고서 저장. 중복 키: `machine_id + change_time + model` |
| POST | `/api/v1/reports/snapshots` | 설비 스냅샷 저장. 중복 키: `machine_id + snapshot_time` |
| POST | `/api/v1/agent-requests` | Agent용 서버 요청 생성 |
| GET | `/api/v1/agent-requests?machine_id=LINE01_FASTEN` | 대기 중인 요청을 최대 50건 polling |
| POST | `/api/v1/agent-requests/{id}/ack` | polling한 요청을 확인 처리 |

모든 보고서 요청 본문은 `raw_payload`에 저장됩니다. `class_count`와 `cluster`는 별도로 PostgreSQL `jsonb` 컬럼에 저장됩니다. PostgreSQL unique index가 최종 중복 방지를 담당하며, 중복 요청도 기존 `received_id`와 함께 성공 응답을 반환합니다.

등록 설비 응답:

```json
{ "status": "success", "saved": true, "received_id": "..." }
```

미등록 설비 응답:

```json
{ "status": "unregistered", "saved": true, "received_id": "..." }
```

저장 실패 응답:

```json
{ "status": "error", "saved": false, "message": "..." }
```

## 웹 대시보드

Server가 실행 중인 PC에서 `http://localhost:18080/`를 열면 최근 24시간의 수신 건수와 최신 보고서를 확인할 수 있습니다. 다른 PC에서는 Server PC의 IP를 사용합니다. 예: `http://192.168.219.101:18080/`.

페이지 상단에 Server의 `Security:ApiKey` 값을 입력한 뒤 **연결**을 누릅니다. API Key는 브라우저에 저장하지 않으며, 새로고침하면 다시 입력해야 합니다.

## 하루 1회 백업

PostgreSQL 클라이언트 도구를 설치하여 `pg_dump`가 `PATH`에서 실행되도록 한 뒤 아래 스크립트를 실행합니다.

```powershell
.\scripts\backup-postgres.ps1 -DbHost localhost -Database inspection_server -Username inspection_app
```

`pg_dump`는 `%APPDATA%\postgresql\pgpass.conf`에서 비밀번호를 읽습니다. 예약 작업 명령에 비밀번호를 넣지 말고 PostgreSQL 비밀번호 파일 권한 지침을 적용합니다. 해당 파일을 소유한 계정으로 매일 02:00에 실행하는 예시는 다음과 같습니다.

```powershell
schtasks /Create /TN "InspectionServer PostgreSQL Backup" /SC DAILY /ST 02:00 /TR "powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\path\to\InspectionServer\scripts\backup-postgres.ps1 -Username inspection_app" /RU "DOMAIN\backup-user" /RP *
```

## End-to-End 테스트

테스트용 Server는 운영 포트와 분리해 `18081`에서 실행합니다.

```powershell
$env:Server__Url = "http://127.0.0.1:18081"
dotnet run --project .\InspectionServer
```

다른 PowerShell 창에서 등록 설비를 준비합니다. `postgres` 비밀번호는 환경 변수로만 전달합니다.

```powershell
$env:PGPASSWORD = "postgres-password"
& "C:\Program Files\PostgreSQL\18\bin\psql.exe" -h localhost -U postgres -d inspection_server -c "INSERT INTO machines (machine_id, display_name, created_at) VALUES ('E2E01_FASTEN', 'E2E', NOW()) ON CONFLICT (machine_id) DO NOTHING;"
Remove-Item Env:PGPASSWORD
```

Agent는 별도 queue 경로와 Server URL로 실행합니다. `api_key`는 Server의 `Security:ApiKey`와 같아야 합니다.

```powershell
$env:server_url = "http://127.0.0.1:18081"
$env:machine_id = "E2E01_FASTEN"
$env:machine_ip = "127.0.0.1"
$env:api_key = "change-this-before-production"
$env:data_directory = "C:\ProgramData\InspectionAgentE2E"
$env:hourly_jitter_max_minutes = "0"
$env:hourly_catchup_hours = "1"
dotnet run --project .\InspectionAgent
```

정상 전송은 Agent 로그의 `Sent hourly ... (success)`로 확인합니다. `machine_id`를 등록되지 않은 값으로 바꾸면 `Sent hourly ... (unregistered)` 뒤에 `Sent snapshot ... (unregistered)`가 출력됩니다.

Server를 `Ctrl+C`로 중지한 상태에서 Agent를 실행하면 `Deferred hourly`가 출력되고 SQLite outbox에 남습니다. Server를 다시 실행하면 Agent는 재시도 시점에 자동 전송합니다. Agent도 중지 후 같은 `data_directory`로 다시 실행하면 동일한 outbox를 재사용합니다.

간단한 HTTP/중복 self-check:

```powershell
.\InspectionServer\scripts\e2e-smoke.ps1 -ServerUrl "http://127.0.0.1:18081" -ApiKey "change-this-before-production"
```

`model_history` 요청은 Swagger 또는 아래 명령으로 생성합니다. Agent polling 후 `model_change_reports`에 보고서가 저장되고 해당 `agent_requests.status`는 `acknowledged`가 됩니다.

```powershell
$body = @{ machine_id = "E2E01_FASTEN"; request_type = "model_history"; payload = @{} } | ConvertTo-Json
Invoke-RestMethod -Method Post -Uri "http://127.0.0.1:18081/api/v1/agent-requests" -Headers @{ "X-API-Key" = "change-this-before-production" } -ContentType "application/json" -Body $body
```
