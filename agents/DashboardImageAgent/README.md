# Dashboard Image Agent (테스트용)

현장 설비 PC에 두고 체결 최종 이미지를 축소해 웹 대시보드로 보내는 테스트 도구입니다.
정식 Agent(`InspectionAgent`)와 달리 서비스로 돌지 않고, 사람이 폴더와 날짜를 골라 한 번씩 보냅니다.

## 빌드

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o ..\release\DashboardImageAgent
```

`--self-contained`라 현장 PC에 .NET 런타임을 따로 깔지 않아도 됩니다. exe 하나(약 110MB)만 복사하면 됩니다.

## 사용

1. `DashboardImageAgent.exe` 실행
2. **서버** — 주소(예: `http://192.168.0.10:8000`)와 API Key 입력 후 **연결 테스트**
3. **이미지 폴더** — 루트 폴더를 고르고 날짜를 선택합니다.
   - `루트 아래 날짜 폴더 사용`이 켜져 있으면 실제 대상은 `<루트>\yyyy-MM-dd` 입니다.
   - 끄면 루트 폴더를 그대로 읽습니다.
4. **전송 설정** — 해상도(1/1, 1/2, 1/4, 1/8)와 JPEG 품질을 고릅니다.
5. **전송 시작** — 파일마다 인코딩 / 업로드 / 서버 처리 시간이 로그에 찍히고, 끝나면 합계가 나옵니다.

## Serial과 프레임 규칙

세트 하나는 VIEW 4장입니다. 파일명에서 다음 순서로 정합니다.

| 조건 | serial | frame |
|---|---|---|
| `Serial 덮어쓰기`에 값을 넣음 | 그 값 | 폴더 내 순번 % 4 |
| 파일명이 `<serial>_<0~3>` 형태 | 앞부분 | 뒷숫자 |
| 그 외 | 파일명(확장자 제외) | 0 |

`Serial 덮어쓰기`는 대시보드 검사이력 화면에 실제로 뜨는 serial을 넣어 화면으로 확인할 때 씁니다.
serial에 쓸 수 없는 문자(공백, 한글 등)는 `_`로 바뀝니다.

## 확인

대시보드에 로그인해 해당 공정·날짜의 검사이력에서 그 serial을 클릭하면
**세트 검사 이미지** 패널에 올라간 이미지와 `이미지 4장 XXXms · XXXKB` 표시가 나옵니다.

## 제한

- 재시도 큐, 스케줄 전송, 오프라인 보관은 없습니다. 정식 수집은 `InspectionAgent` 쪽에 붙입니다.
- API Key는 설정 파일에 저장하지 않습니다. 실행할 때마다 입력합니다.
- 나머지 설정은 `%LOCALAPPDATA%\DashboardImageAgent\settings.json`에 남습니다.
