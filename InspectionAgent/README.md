# InspectionAgent

Windows Local PC에서 실행되는 C# Worker Service입니다. 시간별 demo 데이터를 SQLite outbox에 먼저 저장한 뒤 InspectionServer로 전송합니다.

## 실행 파일과 콘솔 Setup

Windows x64 self-contained 배포본은 `..\release\InspectionAgent`에 있습니다. Local PC에 `InspectionAgent` 폴더 전체를 복사한 뒤 아래 순서로 진행합니다.

1. `Setup-InspectionAgent.cmd`를 더블클릭합니다.
2. 콘솔 창에서 Server URL, Machine ID, Local PC IP, API Key, queue 저장 위치를 입력합니다.
3. API Key는 Server Setup에서 입력한 API Key와 같아야 합니다.
4. `Check-InspectionAgent.cmd`를 더블클릭해 Server `/healthz` 연결을 확인합니다.
5. 초기 확인은 `InspectionAgent.exe`를 실행해 콘솔 로그를 확인합니다.
6. 확인 후 Windows Service로 등록합니다.

현재 설정을 비밀값을 가린 형태로 보려면 다음 명령을 실행합니다.

```powershell
.\InspectionAgent.exe --show-config
```

Check가 `Server did not respond within 5 seconds`로 실패하면 다음 순서로 확인합니다.

1. Server PC에서 `InspectionServer.exe`가 실행 중인지 확인합니다.
2. Server PC에서 `http://127.0.0.1:18080/healthz`를 브라우저로 열어 `{"status":"ok"}` 응답을 확인합니다.
3. Agent Setup의 Server URL이 `http://서버PC의_LAN_IP:18080`인지 확인합니다. Agent PC에서 `localhost`는 Agent PC 자신입니다.
4. Server PC 방화벽에서 TCP 18080 인바운드를 허용합니다.

## 동작 방식

- 완료된 시간 구간의 데이터를 생성합니다. 예를 들어 `10:00~11:00` 데이터는 `11:00` 이후 전송 대상이 됩니다.
- 각 설비는 `0~10분`의 결정적 jitter를 가져 전송 시점이 분산됩니다.
- 전송 전 `C:\ProgramData\InspectionAgent\outbox.db`에 기록합니다.
- Server가 `success` 또는 `unregistered`와 `saved: true`를 응답할 때만 sent 처리합니다.
- timeout, 네트워크 오류, Server 오류는 outbox에 남기고 최대 30분까지 exponential backoff로 재시도합니다.
- 시작 직후에는 새 데이터를 만들기 전에 미전송 outbox부터 전송합니다.
- `unregistered` 수신 시 PC 성능과 프로그램 버전을 담은 snapshot을 추가로 전송합니다.
- `model_history` polling 요청은 model change report 저장과 ack가 모두 성공해야 완료됩니다.

현재 데이터 소스는 `DemoDataGenerator`입니다. 검사 로그 파서가 준비되면 `IInspectionDataGenerator` 구현만 교체하면 됩니다.

## 설정

`appsettings.json`에서 Local PC별 값을 수정합니다.

```json
{
  "server_url": "http://10.233.117.10:18080",
  "machine_id": "LINE01_FASTEN",
  "machine_ip": "10.233.117.119",
  "api_key": "agent-specific-key"
}
```

현재 InspectionServer 구현은 `Security:ApiKey` 한 개를 검증하므로, Agent의 `api_key`도 Server 설정의 해당 값과 같아야 합니다. Server에 Agent별 API Key 저장 기능을 추가하면 각 PC마다 다른 키를 사용할 수 있습니다.

추가 설정:

| 키 | 기본값 | 설명 |
| --- | --- | --- |
| `data_directory` | `C:\ProgramData\InspectionAgent` | SQLite queue와 로그 저장 위치 |
| `http_timeout_seconds` | `4` | HTTP timeout. 3~5초 범위 |
| `poll_interval_seconds` | `60` | Server request polling 주기(초) |
| `hourly_jitter_max_minutes` | `10` | 시간별 보고서의 최대 jitter |
| `hourly_catchup_hours` | `24` | 시작 후 보완 생성할 과거 시간 구간 수 |
| `queue_retention_days` | `30` | 이 기간이 지난 sent/unsent queue 항목 삭제 |
| `max_backoff_minutes` | `30` | 재시도 최대 backoff |
| `log_retention_days` | `14` | 날짜별 로그 파일 보관 기간 |

## 개발 실행

```powershell
dotnet restore
dotnet run
```

로그는 `C:\ProgramData\InspectionAgent\logs\agent-YYYYMMDD.log`에 날짜별로 저장됩니다. Server가 꺼져 있어도 `outbox.db`에 데이터가 쌓이며, Server가 복구되면 다음 재시도 시점에 전송됩니다.

## Windows Service 등록

관리자 PowerShell에서 publish합니다.

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o C:\InspectionAgent
```

`C:\InspectionAgent\appsettings.json`의 설비별 설정을 확인한 뒤 서비스를 등록하고 시작합니다.

```powershell
New-Service -Name "InspectionAgent" -BinaryPathName "C:\InspectionAgent\InspectionAgent.exe" -DisplayName "Inspection Agent" -StartupType Automatic
Start-Service InspectionAgent
```

상태와 로그를 확인합니다.

```powershell
Get-Service InspectionAgent
Get-Content C:\ProgramData\InspectionAgent\logs\agent-$(Get-Date -Format yyyyMMdd).log -Tail 50
```

설정을 변경할 때는 서비스를 중지하고 `C:\InspectionAgent\appsettings.json`을 수정한 뒤 다시 시작합니다.

```powershell
Stop-Service InspectionAgent
Start-Service InspectionAgent
```

서비스 삭제:

```powershell
Stop-Service InspectionAgent -ErrorAction SilentlyContinue
sc.exe delete InspectionAgent
```
