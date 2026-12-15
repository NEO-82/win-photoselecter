# J♡S — Jeonggwang ♡ Seoa

Windows 10/11 x64 개발판. 기준은 NEO-82/Mac-photoselecter v1.0.0 (94ddcbe94fcf876d9329ad9f819c949704c7e240).
배포 커밋 afa827e869f8ec95a20189e32fbff09701f18d9e의 downloads/J-S-1.0.0-arm64.dmg SHA-256을 SHA256SUMS-1.0.0과 대조했다.
a97716f1cbc7445766123ef76e276dd961d3335c9a3e5117394895436e5cd646

## 이식 기준표

| Mac 소스와 테스트 범위 | 보존할 동작과 Windows 검증 기준 |
|---|---|
| App, FolderTree, WindowLayoutTests | 파일·보기·사진·윈도우, Ctrl+O/R/↑, 숨김 Ctrl+Shift+., 트리·그리드·미리보기, 상태 복원, 다크·라이트·시스템, 크레딧과 아이콘 |
| Browser, BrowserUITests | 혼합 파일 목록, 폴더 우선, Ctrl/Shift·전체·사각 선택, 자동 스크롤, Return·더블클릭, Esc |
| PhotoSorting, CustomSort | 이름·EXIF·크기 오름/내림, 누락 시간은 마지막, 사용자 지정 그룹 이동·삽입·취소, 폴더와 파일 식별, 추가·삭제·재실행·재연결 |
| PhotoActions | 역슬래시 태그, 빨간 사각형과 필터, JSON 원자 저장, 휴지통만 허용, 다중 확인과 부분 실패 |
| Viewer, ViewerInteractionTests | 화살표 전환, 누름·드래그 확대, +/- 100~200%, 물리 픽셀, 확대 중 삭제, Esc 복귀 |
| EmbeddedPreview, ImagePipeline, PhotoModel | 내장 JPEG, 방향·색상, 비동기 취소·선로딩, Mac 비트맵 512 MiB 및 압축 128 MiB 제한, 디코딩 실패 표시 |
| BatchRenameWindow, BatchRename, FilesystemRenameTests | 선택/전체, KJG·1·4·접미어, 현재 순서, 확장자, 이름 교환, 충돌·교체 차단, 중단 복구와 태그 보존 |
| FileCopy, FileTransferUI | 양방향 복사 전용 드래그, Ctrl+C/V, 폴더 재귀, 취소·검증·오류 보고, 메타데이터 보호 |

Mac의 inode·볼륨 UUID와 Windows 경로는 호환되지 않는다. Mac JSON을 경로만으로 자동 적용하지 않는다.

## 개발판 실행 및 검증

실제 사진 작업에 사용하기 전 백업된 복제본으로 시험하세요. Windows x64 .NET 10 SDK에서 PowerShell로 `./build.ps1`을 실행하면 합성 파일 검증, 독립 실행형 빌드, WPF 첫 렌더링 후 종료를 순서대로 수행합니다. 앱은 `out/JSPhotoSelect.exe`입니다. Linux에서는 `dotnet run --project Checks -c Release` 및 `dotnet publish App -c Release -r win-x64 --self-contained true -o out`까지 가능합니다.

Ctrl+O로 폴더를 열고 정렬한 뒤 행을 드래그하면 사용자 지정 순서가 저장됩니다. Ctrl+Z는 직전 이동에만 적용됩니다. 역슬래시로 태그합니다. 일괄 이름 변경에서 선택 범위를 확인하고 접두어|시작 번호|자릿수|접미어를 입력한 뒤 전체 미리보기를 검토하세요. 전체 범위에는 숨김 사진도 포함됩니다.

원본과 같은 폴더의 고유 임시명으로 모두 이동한 뒤 최종 이름을 적용합니다. 덮어쓰기를 허용하지 않습니다. %LOCALAPPDATA%/JSPhotoSelect 아래에 폴더별 JSON, 잠금, .pending 복구 기록을 둡니다. 중단 시 다른 앱의 작업을 종료하고 원래 드라이브 문자와 경로에서 Ctrl+R로 복구하세요. 커밋 기록 전이면 원래 이름으로 복귀하고 이후이면 태그와 순서 저장을 마칩니다. 충돌이나 해시 불일치 시 임시 파일과 저널을 보존하고 작업을 중단하세요. 다른 앱의 동시 수정, 장치 교체, 전원 손실 시 원자성은 보장되지 않습니다.

현재 범위는 사진 행 목록과 미리보기, 기본 확대, 태그·필터, 정렬, 이름 변경과 복구입니다. 정렬·태그 식별에는 이름, 크기, 시각, 세 구간 샘플을 사용하며 변경 계획과 복구 시 전체 SHA-256을 대조합니다. RAW 미리보기는 앞 32 MiB에서 내장 JPEG를 찾는 실험 단계입니다. 모든 카메라와 이미지 형식, 색 관리, 외장 장치, DPI, 실제 UI와 성능은 미검증입니다. 혼합 그리드·사각 선택, 복사·휴지통, 테마와 설정 복원, 설치 패키지는 미완성입니다. 서명되지 않은 개발판은 SmartScreen 경고가 나타날 수 있습니다. 보안 기능을 끄지 마세요.
