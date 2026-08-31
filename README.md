# Inspection Server

Windows 설비 PC의 검사 데이터를 사내 서버로 모으는 프로젝트 모음입니다.
집계 리포트를 보내는 ASP.NET Core 계열과, 체결 최종 이미지를 보내는 Flask 대시보드 계열 두 갈래가 있습니다.

## 프로젝트

### 리포트 수집 (ASP.NET Core + PostgreSQL)

- `InspectionServer`: ASP.NET Core Web API, Swagger, PostgreSQL, 웹 대시보드
- `InspectionAgent`: Windows Worker Service, SQLite outbox queue, 재시도 전송
- `InspectionControlPanel`: Setup, Check, 실행 상태를 표시하는 Windows 제어판

### 이미지 수집 (Flask + SQLite)

- `WebDashboard`: 생산·품질 데이터 Flask 대시보드. 체결 최종 이미지 업로드 API와 세트 검사 이미지 화면을 포함합니다.
- `DashboardImageAgent`: 현장 설비 PC에서 이미지를 축소해 `WebDashboard`로 보내는 WinForms 도구입니다.

이미지는 DB BLOB이 아니라 파일로 저장하고, DB에는 경로와 크기만 둡니다.
현장 무선망이 느려 해상도를 1/4로 낮추면 전 구간 지연이 21배 줄어드는 것을 실측했습니다.

## 시작

```powershell
Copy-Item .\InspectionServer\appsettings.example.json .\InspectionServer\appsettings.json
Copy-Item .\InspectionAgent\appsettings.example.json .\InspectionAgent\appsettings.json
.\publish-windows.ps1
```

실제 DB 비밀번호와 API Key는 Git에 올리지 않습니다. 각 PC에서 Setup을 실행해 `appsettings.json`에 입력합니다.

세부 설치 및 운영 방법은 각 프로젝트의 README를 참고합니다.

## WebDashboard 실행

```powershell
cd WebDashboard
python -m venv .venv
.\.venv\Scripts\Activate.ps1
pip install -r requirements.txt
Copy-Item .env.example .env   # AGENT_API_KEY, SECRET_KEY 변경
python -m waitress --host=0.0.0.0 --port=8000 run:app
```

`requirements.txt`의 gunicorn은 Linux 전용입니다. Windows에서는 waitress를 씁니다.

## DashboardImageAgent 빌드

```powershell
cd DashboardImageAgent
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o ..\release\DashboardImageAgent
```

빌드된 exe는 Releases에서도 받을 수 있습니다.
