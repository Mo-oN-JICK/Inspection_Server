# Inspection Server

Windows 설비 PC의 InspectionAgent가 hourly report, model change report, machine snapshot을 전송하면 PostgreSQL에 저장하는 ASP.NET Core Server와 Windows Agent 프로젝트입니다.

## 프로젝트

- `InspectionServer`: ASP.NET Core Web API, Swagger, PostgreSQL, 웹 대시보드
- `InspectionAgent`: Windows Worker Service, SQLite outbox queue, 재시도 전송
- `InspectionControlPanel`: Setup, Check, 실행 상태를 표시하는 Windows 제어판

## 시작

```powershell
Copy-Item .\InspectionServer\appsettings.example.json .\InspectionServer\appsettings.json
Copy-Item .\InspectionAgent\appsettings.example.json .\InspectionAgent\appsettings.json
.\publish-windows.ps1
```

실제 DB 비밀번호와 API Key는 Git에 올리지 않습니다. 각 PC에서 Setup을 실행해 `appsettings.json`에 입력합니다.

세부 설치 및 운영 방법은 각 프로젝트의 README를 참고합니다.
