# 외부 구성요소와 배포 고지

## 배포 방식

1.0.0은 ZIP을 풀어 실행한다. 설치 마법사는 포함하지 않는다. 소스의 선택적 설치판 빌드 도구는 [NSIS](https://nsis.sourceforge.io/License)를 사용한다. WebDAV를 새로 설정할 때에는 별도 WinFsp가 필요하다. 기존 PC에 설치한 경우 그대로 사용한다.

## 화면 글꼴

[Pretendard 1.3.9](https://github.com/orioncactus/pretendard/tree/v1.3.9)의 Regular, Medium, SemiBold, Bold OTF를 변경 없이 WPF 리소스에 넣었다. 저작권 표시와 SIL Open Font License 1.1은 [Pretendard-OFL.txt](../licenses/Pretendard-OFL.txt)에 있다. 시스템 대화상자와 트레이 메뉴는 Windows 설정을 따른다.

## 지원 기준

- 첫 대상은 Windows 11 ARM64 Surface다. x64용 별도 배포본이 있다. Windows 10에서는 Microsoft의 .NET 10 지원 대상 에디션과 버전별 확인이 필요하다. 일반 Windows 10 전체에 대한 호환을 보증하지 않는다.
- .NET SDK 10.0.405로 빌드했다. 자체 포함 배포본은 .NET 10.0.16 Windows Desktop 런타임을 사용한다. ARM64용 런타임과 x64용 런타임을 섞지 않는다. 프로젝트에 별도 MVVM 라이브러리는 없다.
- rclone v1.76.1 공식 Windows 바이너리를 해당 아키텍처 패키지의 tools 폴더에 동봉했다. 수동 선택 시 1.76.0 이상을 요구하며 다른 버전에서의 동작은 검증 전이다. RC 시작 알림, cmount와 vfs/stats 필드가 필요하다.
- WinFsp는 **동봉하지 않는다.** [WinFsp 공식 설치 프로그램](https://winfsp.dev/rel/)에서 제공하는 서명된 드라이버를 설치한다. 확인한 MSI는 WinFsp 2026 v2.2, 파일 버전 2.2.26323이다. 설치에 관리자 권한이 필요할 수 있다. 앱은 표준 사용자로 실행한다.
- ARM64에서는 winfsp-a64.dll과 winfsp-a64.sys, x64에서는 winfsp-x64.dll과 winfsp-x64.sys를 검사한다. Windows가 설치한 드라이버 로드는 WinFsp가 관리한다.

SMB는 Windows에 포함된 mpr.dll 및 IP Helper API, Network List Manager를 사용한다. 별도 SMB 라이브러리나 파일시스템 드라이버를 배포하지 않는다. WinFsp와 rclone은 WebDAV 경로에서만 필요하다.

## 출처와 재배포

| 항목 | 출처 | 제공 방식과 주의점 |
| --- | --- | --- |
| .NET 런타임 및 WPF | [.NET](https://github.com/dotnet/runtime) · [WPF](https://github.com/dotnet/wpf) | MIT와 구성요소별 고지를 licenses 폴더에 포함했다. SDK나 런타임을 교체할 때 고지도 갱신한다. |
| rclone | [공식 배포본](https://downloads.rclone.org/v1.76.1/) · [해당 태그의 COPYING](https://github.com/rclone/rclone/blob/v1.76.1/COPYING) | MIT. 원본 저작권 표시와 허가문을 licenses/rclone-MIT.txt에 동봉했다. 두 실행 파일에서 확인한 Go 모듈 235개의 고지와 소스 링크를 함께 제공한다. |
| WinFsp | [라이선스 안내](https://winfsp.dev/com/) · [소스와 예외 조항](https://github.com/winfsp/winfsp/blob/v2.2/License.txt) | GPLv3와 FLOSS 예외, 별도 상용 라이선스가 있다. 사용자가 공식 MSI를 따로 설치한다. 앱은 rclone을 별도 프로세스로 실행한다. 향후 직접 링크, 드라이버 재배포 또는 상용 배포 전에 해당 형태의 조건과 예외 적용 여부를 확인한다. |

앱 이용 조건은 [LICENSE](../LICENSE), 전체 출처는 [제3자 고지](../THIRD-PARTY-NOTICES.txt), 모듈별 버전·체크섬·원본 링크는 [목록](../licenses/rclone-modules.tsv), 원문은 [통합 고지](../licenses/rclone-dependencies.txt)를 참고한다. [rclone 소스와 재빌드 절차](https://github.com/willowonion/DamgowaDrive-Releases/releases/download/v1.0.0/rclone-1.76.1-source.zip)에는 LGPL 및 MPL 구성요소를 포함했다. 앱과 독립된 실행 파일로 동작하며 재빌드한 호환 버전은 별도 폴더에서 설정으로 지정할 수 있다.

## 확인한 SHA-256

| 파일 | SHA-256 |
| --- | --- |
| rclone-v1.76.1-windows-arm64.zip | 66b5f01604aa913284689a6b0c1111523c4d8317d47650232cf995a9fe50f805 |
| rclone-v1.76.1-windows-amd64.zip | dd427474e0cdb8bf1461c742340c893f153ec7bede92e5c1c80659248ec1dfa8 |
| rclone.exe ARM64 | 1de2dd43c0345bcb279917af88ff54bc3a00fe178433d0f490f0348f8cb89028 |
| rclone.exe x64 | a85e45ea173c71fba29698c784a2af6173a3baafc522e67b409c3de6c4ad80c7 |
| winfsp-2.2.26323.msi | 36ce01f9eedbbe6842b7fb4bedc79d7d4f71983e8aceb6877b46a07b331c7e19 |

공식 ZIP과 MSI 해시를 각각 배포처의 값과 비교했다. 실행 파일 해시는 검증한 ZIP을 풀어 계산했다. 빌드 스크립트와 앱에 고정한 rclone 해시는 버전을 바꿀 때 함께 갱신한다.

## 기술 자료

- [Windows와 .NET 지원 범위](https://learn.microsoft.com/ko-kr/dotnet/core/install/windows)
- [Windows DPAPI ProtectedData](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.protecteddata?view=windowsdesktop-10.0)
- [rclone mount와 Windows 네트워크 모드, VFS](https://rclone.org/commands/rclone_mount/)
- [rclone 제어 API](https://rclone.org/rc/) · [WebDAV](https://rclone.org/webdav/) · [obscure](https://rclone.org/commands/rclone_obscure/)
- [WinFsp ARM64](https://winfsp.dev/doc/WinFsp-on-ARM64/) · [WinFsp v2.2](https://github.com/winfsp/winfsp/releases/tag/v2.2)
- [Modern Standby와 데스크톱 앱](https://learn.microsoft.com/en-us/windows-hardware/design/device-experiences/integrating-apps-with-modern-standby)
- [Windows 전원 알림](https://learn.microsoft.com/en-us/windows/win32/power/power-setting-guids)


---

WinFsp - Windows File System Proxy, Copyright (C) Bill Zissimopoulos · [WinFsp](https://github.com/winfsp/winfsp)
