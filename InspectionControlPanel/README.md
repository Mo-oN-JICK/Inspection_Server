# Inspection Control Panel

`InspectionControlPanel.exe`는 같은 `release` 폴더의 `InspectionServer`와 `InspectionAgent`를 관리하는 간단한 Windows 화면입니다.

## 사용

1. `release\InspectionControlPanel\InspectionControlPanel.exe`를 실행합니다.
2. **Setup** 버튼은 기존 설정 콘솔을 열어 Server 또는 Agent 값을 입력합니다.
3. **Check** 버튼은 PostgreSQL 또는 Server 연결을 검사해 화면 하단에 결과를 표시합니다.
4. **Start Server**는 실행 중이 아닐 때만 Server를 시작합니다. **Start Agent**는 로그를 볼 수 있도록 콘솔 창으로 Agent를 실행합니다.
5. 초록불은 Server health check 성공, Agent 프로세스 실행, Agent 설정의 Server 주소 연결 가능 상태를 뜻합니다. 빨간불은 해당 검사가 실패했거나 프로세스가 없다는 뜻입니다.

## 제한

- Agent가 Windows Service로 실행된 경우에도 프로세스 이름으로 실행 여부를 표시합니다. Agent가 실제로 데이터를 전송했는지는 Server 대시보드 또는 Agent 로그에서 확인해야 합니다.
- Setup 입력 화면은 기존 콘솔 방식입니다. 비밀번호와 API Key를 GUI에 저장하거나 표시하지 않습니다.
- Windows Service 등록/삭제와 방화벽 규칙 변경은 관리자 권한이 필요하므로 이 도구에 넣지 않았습니다.
