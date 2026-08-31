# Inspection Server

현장 설비 PC의 검사 데이터를 사내 서버 한 곳으로 모으고, 웹 브라우저로 보는 시스템입니다.

처음 설치하시는 분을 위해 명령어를 그대로 복사해 붙여넣을 수 있게 적었습니다.
컴퓨터 용어를 몰라도 순서대로 따라 하면 됩니다.

---

## 무엇이 무엇인지

| 이름 | 어디에 설치 | 하는 일 |
|---|---|---|
| **server** | 사내 서버 PC 한 대 (`10.233.23.56`) | 데이터를 받아 저장하고, 웹 화면을 보여 줍니다 |
| **agents/InspectionAgent** | 설비 PC마다 | 1시간마다 검사 집계를 서버로 자동 전송합니다 |
| **agents/DashboardImageAgent** | 설비 PC마다 | 체결 최종 이미지를 축소해 서버로 보냅니다 |

서버는 **한 대**, Agent는 **설비 대수만큼** 설치합니다.

```
설비 PC ── InspectionAgent ──────┐
  (집계)                          │
                                  ├──▶  10.233.23.56:8000  ──▶  PostgreSQL
설비 PC ── DashboardImageAgent ──┘         (server)              (데이터 보관)
  (이미지)                                     │
                                               ▼
                                    사무실 PC 브라우저에서 조회
```

---

## 1부. 서버 PC 설치

**서버 PC에서 한 번만** 하는 작업입니다. `ServerControlPanel.exe` 창 하나로 끝납니다.
PowerShell 명령으로 직접 하고 싶으면 맨 아래 [명령어로 직접 설치하기](#부록-명령어로-직접-설치하기)를 보세요.

이 문서는 서버 주소를 `10.233.23.56`으로 적었습니다. 주소가 다르면 실제 주소로 바꿔 읽으세요.

### 1-1. 프로그램 내려받기

[Releases](https://github.com/Mo-oN-JICK/Inspection_Server/releases)에서 최신 zip을 받아
`C:\Inspection_Server`에 풀거나, Git이 있으면 아래를 실행합니다.

```powershell
cd C:\
git clone https://github.com/Mo-oN-JICK/Inspection_Server.git
```

### 1-2. 관리 앱 열기

`release\ServerControlPanel\ServerControlPanel.exe`를 더블 클릭합니다.
창이 뜨면 위에서부터 순서대로 내려가면 됩니다. 각 줄 왼쪽의 동그라미가 **초록**이면 그 단계는 끝난 것입니다.

### 1-3. 준비 상태 (창의 1번)

| 빨간 불 | 누를 버튼 | 설명 |
|---|---|---|
| Python 이 없습니다 | **Python 받기** | 설치 화면 첫 장의 **Add python.exe to PATH** 를 반드시 켜세요. 설치 후 **다시 확인** |
| 가상환경이 없습니다 | **가상환경 만들기 / 패키지 설치** | 몇 분 걸립니다. 아래 로그창이 멈추면 끝난 것입니다 |

PostgreSQL 을 쓸 예정이면 **PostgreSQL 받기**도 눌러 설치합니다.
설치 중 물어보는 **postgres 비밀번호를 적어 두세요.** 1-5에서 씁니다.

혼자 시험만 할 거라면 PostgreSQL 없이 SQLite 로 바로 진행해도 됩니다.

### 1-4. 설정 (창의 2번)

| 항목 | 할 일 |
|---|---|
| 서버 포트 | 기본 `8000` 그대로 둡니다 |
| Agent 열쇠 | **새 열쇠 만들기** 를 누르고, **열쇠 복사** 로 받아 둡니다. 2부에서 설비 PC 에 넣을 값입니다 |
| 관리자 비밀번호 | 대시보드에 `admin` 으로 로그인할 비밀번호를 정합니다 |

**설정 저장** 을 누릅니다. `server\.env` 파일에 기록됩니다.

### 1-5. 데이터베이스 (창의 3번)

**PostgreSQL** 을 고르고 비밀번호 칸에 이 시스템이 쓸 비밀번호를 정해 넣습니다.
(설비가 여러 대 동시에 보내도 견딥니다. 혼자 시험만 하면 **SQLite** 로 두고 이 단계를 건너뜁니다.)

1. **DB·계정 만들기** — postgres 비밀번호를 물어봅니다. 1-3에서 적어 둔 값입니다
2. **연결 테스트** — `데이터베이스 연결에 성공했습니다` 가 나오면 됩니다

바꿨으면 2번의 **설정 저장** 을 한 번 더 누릅니다.

### 1-6. 서버 켜기 (창의 4번)

**서버 시작** 을 누릅니다. 신호등이 초록으로 바뀌고 옆에 `http://10.233.23.56:8000` 처럼 주소가 뜹니다.
**이 주소가 2부에서 설비 PC 에 넣을 값입니다.**

**브라우저로 열기** 를 눌러 로그인 화면이 뜨는지 확인합니다. 아이디는 `admin`, 비밀번호는 1-4에서 정한 값입니다.

### 1-7. 다른 PC 에서 접속되게 열기 (창의 5번)

**방화벽 열기** 를 누릅니다. 관리자 권한 창이 뜨면 **예** 를 누르세요.
이걸 해야 설비 PC 와 사무실 PC 에서 접속됩니다.

### 1-8. 재부팅해도 켜지게 (창의 5번, 선택)

**부팅 시 자동 실행 등록** 을 누릅니다. 역시 관리자 권한 창에서 **예** 를 누릅니다.

등록하지 않으면, 관리 앱 창을 닫을 때 서버도 함께 꺼집니다.

> **설정을 바꾸면 서버를 중지했다가 다시 시작하세요.** 설정은 서버가 켜질 때 한 번만 읽습니다.

## 2부. 설비 PC 설치

**설비 PC마다** 반복합니다. 설비 PC에는 아무것도 미리 깔 필요가 없습니다.
Agent는 필요한 것을 안에 다 담고 있습니다.

### 2-1. 실행 파일 내려받기

GitHub의 [Releases](https://github.com/Mo-oN-JICK/Inspection_Server/releases) 페이지에서
최신 zip 파일을 받아 `C:\InspectionAgent\`에 풀어 놓습니다.

| 받을 파일 | 용도 |
|---|---|
| `InspectionAgent-...-win-x64.zip` | 1시간마다 집계를 자동 전송 |
| `DashboardImageAgent-...-win-x64.zip` | 체결 이미지를 골라서 전송 |

(서버 PC 에 쓰는 `ServerControlPanel-...-win-x64.zip` 은 설비 PC 에 필요 없습니다.)

집계만 필요하면 앞의 것만, 이미지 시험만 할 거면 뒤의 것만 받아도 됩니다.

### 2-2. InspectionAgent 설정 (집계 자동 전송)

`C:\InspectionAgent\` 폴더에서 `Setup-InspectionAgent.cmd`를 더블 클릭합니다.
검은 창이 뜨면서 차례로 물어봅니다. 답을 입력하고 Enter를 누르세요.

| 물어보는 것 | 넣을 값 | 설명 |
|---|---|---|
| Server URL | `http://10.233.23.56:8000` | 1부에서 만든 서버 주소 |
| Machine ID | `LINE01_FASTEN` | **밑줄 하나**로 라인과 공정을 구분합니다. 설비마다 다르게 |
| Machine IP | 이 설비 PC의 주소 | 모르면 `ipconfig`를 입력해 IPv4 주소를 확인 |
| API Key | 1-4에서 복사해 둔 열쇠 | 서버와 똑같아야 합니다 |

연결이 되는지 확인합니다.

```
Check-InspectionAgent.cmd
```

`OK`가 나오면 성공입니다. `FAIL`이 나오면 아래 [문제 해결](#문제-해결)을 보세요.

확인이 끝나면 `InspectionAgent.exe`를 더블 클릭해 실행합니다.
창을 열어 둔 채로 두면 1시간마다 알아서 보냅니다.

### 2-3. DashboardImageAgent 설정 (이미지 전송)

`DashboardImageAgent.exe`를 더블 클릭하면 창이 뜹니다.

1. **서버** — 주소에 `http://10.233.23.56:8000`, API Key에 1-4에서 복사해 둔 열쇠를 넣고 **연결 테스트**를 누릅니다.
   `연결 성공 · HTTP 200`이 나와야 합니다.
2. **이미지 폴더** — **찾아보기**로 이미지가 들어 있는 폴더를 고르고, 날짜를 선택합니다.
   `루트 아래 날짜 폴더 사용`이 켜져 있으면 실제로는 `고른폴더\2026-08-31` 안을 읽습니다.
   날짜별로 나뉘어 있지 않으면 이 체크를 끄세요.
3. **전송 설정** — 해상도는 **1/4**, JPEG 품질은 **80**으로 시작하는 것을 권합니다.
   원본 그대로 보내면 무선망에서 26배 느립니다.
4. **전송 시작** — 파일마다 걸린 시간이 아래 로그에 찍힙니다.

---

## 3부. 잘 들어오는지 확인

사무실 PC 브라우저에서 `http://10.233.23.56:8000`에 접속해 로그인합니다.

**집계 데이터** — 화면 왼쪽에서 공정을 고르면 날짜별 수량과 NG율이 보입니다.

**이미지** — 공정과 날짜를 고른 뒤 **검사 이력** 표에서 Serial을 클릭하면,
**세트 검사 이미지** 패널에 사진 4장이 뜹니다. 패널 제목 옆에
`이미지 4장 312ms · 118KB`처럼 브라우저가 그리기까지 걸린 시간이 표시됩니다.

두 번째부터는 브라우저가 사진을 기억해서 빠르게 나옵니다. 진짜 시간을 재려면
`F12` → `Network` 탭 → `Disable cache` 체크 후 새로고침하세요.

---

## 문제 해결

| 이런 증상 | 이유 | 이렇게 하세요 |
|---|---|---|
| Agent에 `FAIL` 또는 `연결 실패` | 방화벽에 막혔거나 주소가 틀림 | 관리 앱 5번의 **방화벽 열기**를 눌렀는지 확인. 설비 PC에서 `Test-NetConnection 10.233.23.56 -Port 8000` 입력해 `TcpTestSucceeded : True`가 나오는지 확인 |
| Agent에 `HTTP 401` | 열쇠가 다름 | 관리 앱 2번의 **열쇠 복사**로 값을 받아 Agent에 그대로 넣으세요. **서버에서 값을 고쳤으면 서버를 껐다 켜야 합니다** |
| Agent에 `HTTP 400` | Machine ID 형식 오류 | `LINE01_FASTEN`처럼 밑줄이 정확히 하나 있어야 합니다. 공백은 안 됩니다 |
| Agent에 `HTTP 413` | 사진 한 장이 25MB를 넘음 | 해상도를 낮추거나 품질을 내리세요 |
| 화면에 사진이 안 뜸 | 올린 Serial이 화면 목록과 다름 | 화면 표의 Serial 값을 그대로 복사해 `Serial 덮어쓰기`에 넣고 다시 보내세요 |
| 서버가 `사이트에 연결할 수 없음` | 관리 앱 창을 닫아 서버도 꺼짐 | 관리 앱을 열고 **서버 시작**. 자주 그러면 1-8로 자동 실행 등록 |
| `password authentication failed` | DB 비밀번호가 틀림 | 관리 앱 3번에서 비밀번호를 다시 넣고 **연결 테스트**. 맞으면 2번의 **설정 저장** |
| 전송이 유난히 느림 | 무선 AP 구간이 포화 | 해상도를 한 단계 더 낮추세요. 아래 실측표 참고 |

그래도 안 되면 관리 앱 아래 로그창의 마지막 몇 줄과 Agent 로그를 함께 보고하세요.
Agent 로그는 `C:\ProgramData\InspectionAgent\logs\` 에 날짜별로 쌓입니다.

---

## 해상도를 얼마로 할지

무선 AP를 통해 보내므로 사진 크기가 곧 속도입니다. 2026-08-31 실측값입니다.
합성 원본 1224×1024, JPEG 품질 80, 업 8Mbps / 다운 20Mbps / RTT 25ms 조건이며 세트(4장) 기준입니다.

| 해상도 | 세트 용량 | 보내기 | 화면에 뜨기까지 | 하루 1000세트면 |
|---|---:|---:|---:|---:|
| 원본 | 3,083 KB | 3,206 ms | 4,536 ms | 3.0 GB |
| 1/2 | 630 KB | 651 ms | 964 ms | 615 MB |
| **1/4** | **120 KB** | **127 ms** | **217 ms** | **117 MB** |

1/4로 줄이면 용량은 26배, 화면에 뜨는 시간은 21배 빨라집니다.
서버가 저장하는 데 걸리는 시간은 해상도와 상관없이 세트당 40ms 정도라, 느린 원인은 전부 무선 구간입니다.

현장 사진으로 다시 재려면 서버 PC에서 아래를 실행하세요.

```powershell
cd C:\Inspection_Server
server\.venv\Scripts\python.exe tools\image_latency_test.py --api-key <AGENT_API_KEY> `
    --source C:\사진\한장.jpg --scales 1,0.5,0.25
```

---

## 폴더 구조

```
Inspection_Server/
├─ server/                     사내 서버에 설치하는 웹 대시보드 (Python Flask)
│  ├─ run.py                   서버 실행 진입점
│  ├─ app/routes.py            사람이 보는 화면과 조회 API
│  ├─ app/agent_api.py         Agent 가 데이터를 보내는 API
│  ├─ app/models.py            데이터베이스 표 정의
│  └─ tests/                   자동 검사
├─ agents/
│  ├─ InspectionAgent/         집계 자동 전송 (C# 서비스)
│  └─ DashboardImageAgent/     이미지 전송 (C# 화면)
└─ tools/
   ├─ ServerControlPanel/      서버 설정과 시작을 맡는 관리 앱 (C# 화면)
   ├─ publish-apps.ps1         배포용 실행 파일 만들기
   └─ image_latency_test.py    해상도별 전송 시간 측정
```

이미지 파일은 데이터베이스가 아니라 서버의 `server/instance/inspection_images/` 폴더에 저장됩니다.
데이터베이스에는 파일 위치와 크기만 들어갑니다. 이렇게 하면 데이터베이스가 커지지 않아
백업이 가볍고, 브라우저가 사진을 기억해 두 번째부터는 다시 받지 않습니다.

---

## 개발자용

- `server/README.md` — 대시보드 기능, 데이터 이관, 백업/복구, 입력 형식
- `agents/InspectionAgent/README.md` — 아웃박스 큐, 재시도, 서비스 등록
- `agents/DashboardImageAgent/README.md` — 파일명 규칙, 빌드
- `tools/ServerControlPanel/README.md` — 관리 앱 화면 설명

Agent 가 서버에 보내는 규격입니다. 다른 언어로 직접 만들 때 참고하세요.

```
POST /api/v1/reports/hourly          집계 (snake_case JSON, X-API-Key 헤더)
POST /api/v1/reports/model-changes   기종 변경
POST /api/v1/reports/snapshots       PC 상태
GET  /api/v1/agent-requests?machine_id=...   서버가 시킨 일 가져가기
POST /api/v1/agent-requests/<id>/ack         처리 완료 알리기
POST /api/agent/images/<serial>/<frame>      JPEG 바이트를 본문에 그대로
GET  /healthz                        연결 확인 (인증 불필요)
```

테스트 실행:

```powershell
cd server
.\.venv\Scripts\Activate.ps1
python -m pytest -q
```

Agent 빌드:

```powershell
.\tools\publish-apps.ps1
```

---

## 부록. 명령어로 직접 설치하기

관리 앱을 쓰지 않고 PowerShell 로 같은 일을 할 때의 순서입니다.
아래 명령어의 `10.233.23.56` 은 실제 서버 주소로 바꿔 쓰세요.

### 1. 준비물 두 가지 설치

인터넷에서 받아 설치합니다. 설치 중 선택지는 모두 기본값 그대로 두면 됩니다.

| 프로그램 | 받는 곳 | 설치할 때 주의 |
|---|---|---|
| Python 3.12 이상 | python.org/downloads | 첫 화면의 **Add python.exe to PATH** 체크박스를 반드시 켜세요 |
| PostgreSQL 16 | postgresql.org/download/windows | 설치 중 물어보는 **postgres 비밀번호를 적어 두세요.** 나중에 씁니다 |

설치가 끝나면 **PowerShell**을 엽니다. 시작 메뉴에서 `powershell`을 검색하면 나옵니다.

다음을 입력해 Python이 제대로 깔렸는지 확인합니다.

```powershell
python --version
```

`Python 3.12.x` 처럼 나오면 성공입니다. `찾을 수 없습니다`가 나오면 PATH 체크를 빠뜨린 것이니
Python을 다시 설치하세요.

### 2. 데이터를 담을 그릇 만들기

PostgreSQL에 이 시스템이 쓸 공간과 계정을 만듭니다. 아래를 통째로 복사해 붙여넣으세요.
`설비데이터비밀번호` 부분만 원하는 비밀번호로 바꾸고, **그 값을 적어 두세요.**

```powershell
$env:PGPASSWORD = "PostgreSQL 설치할 때 정한 postgres 비밀번호"
& "C:\Program Files\PostgreSQL\16\bin\psql.exe" -U postgres -c "CREATE USER inspection WITH PASSWORD '설비데이터비밀번호';"
& "C:\Program Files\PostgreSQL\16\bin\psql.exe" -U postgres -c "CREATE DATABASE inspection OWNER inspection;"
```

`CREATE ROLE`, `CREATE DATABASE`가 차례로 나오면 성공입니다.

### 3. 프로그램 내려받기

```powershell
cd C:\
git clone https://github.com/Mo-oN-JICK/Inspection_Server.git
cd C:\Inspection_Server\server
```

`git`이 없다는 오류가 나오면, GitHub 페이지의 초록색 **Code** 버튼에서 **Download ZIP**을 받아
`C:\Inspection_Server`에 풀어도 됩니다.

### 4. 실행 환경 만들기

```powershell
python -m venv .venv
.\.venv\Scripts\Activate.ps1
pip install -r requirements.txt
```

마지막 줄에서 여러 줄이 흘러가다가 `Successfully installed ...`가 나오면 성공입니다.

`이 시스템에서 스크립트를 실행할 수 없으므로` 라는 오류가 나오면, PowerShell에 다음을 한 번 입력한 뒤
위 명령을 다시 실행하세요.

```powershell
Set-ExecutionPolicy -Scope CurrentUser RemoteSigned
```

### 5. 설정 파일 채우기

```powershell
Copy-Item .env.example .env
notepad .env
```

메모장이 열리면 다음 네 줄을 고칩니다.

```env
SECRET_KEY=아무거나_긴_문자열_예를들면_kQ8xR2mV7pL4
AGENT_API_KEY=현장Agent와_공유할_열쇠_예를들면_fasten2026key
DATABASE_URL=postgresql+psycopg://inspection:설비데이터비밀번호@localhost:5432/inspection
ADMIN_PASSWORD=대시보드에_로그인할_비밀번호
```

- `설비데이터비밀번호` — 부록 2에서 정한 값
- `AGENT_API_KEY` — 서버와 모든 Agent가 **똑같이** 쓰는 열쇠입니다. 이 값을 적어 두세요. 2부에서 씁니다.

저장하고 메모장을 닫습니다.

### 6. 서버 켜기

```powershell
.\.venv\Scripts\Activate.ps1
python -m waitress --host=0.0.0.0 --port=8000 run:app
```

`Serving on http://0.0.0.0:8000`이 나오면 켜진 것입니다.
**이 PowerShell 창을 닫으면 서버가 꺼집니다.** 창을 그대로 두세요.

브라우저에서 `http://localhost:8000`에 들어가 로그인 화면이 뜨는지 확인합니다.
아이디는 `admin`, 비밀번호는 1-5에서 정한 값입니다.

### 7. 다른 PC에서 접속되게 열어 주기

Windows 방화벽이 막고 있어서 이대로는 설비 PC에서 접속되지 않습니다.

시작 메뉴에서 `powershell`을 검색하고, **마우스 오른쪽 클릭 → 관리자 권한으로 실행**합니다.
그 창에 아래를 붙여넣습니다.

```powershell
New-NetFirewallRule -DisplayName "Inspection Dashboard 8000" -Direction Inbound -Protocol TCP -LocalPort 8000 -Action Allow
```

이제 사무실 아무 PC에서나 `http://10.233.23.56:8000`으로 접속됩니다.

### 8. 컴퓨터를 켤 때 자동으로 실행되게 (선택)

서버 PC를 재부팅해도 알아서 켜지게 하려면, 작업 스케줄러에 등록합니다.
관리자 PowerShell에서 아래를 한 번 실행하세요.

```powershell
$action = New-ScheduledTaskAction -Execute "C:\Inspection_Server\server\.venv\Scripts\python.exe" `
  -Argument "-m waitress --host=0.0.0.0 --port=8000 run:app" -WorkingDirectory "C:\Inspection_Server\server"
$trigger = New-ScheduledTaskTrigger -AtStartup
Register-ScheduledTask -TaskName "InspectionDashboard" -Action $action -Trigger $trigger `
  -RunLevel Highest -User "SYSTEM" -Description "생산 품질 대시보드 서버"
```

---

