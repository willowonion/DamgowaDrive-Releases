<h1 align="center">
  <img src="https://willowonion.github.io/drive.png" width="96" height="96" alt=""><br>
  담고와 Drive · Damgowa Drive
</h1>

<p align="center">Windows 11 파일 탐색기에서 NAS를 여세요.</p>
<p align="center"><a href="https://willowonion.github.io/">WillowOnion</a> · <a href="https://willowonion.github.io/drive/">한국어</a> · <a href="https://willowonion.github.io/drive/en/">English</a> · <a href="https://willowonion.github.io/drive/ja/">日本語</a> · <a href="https://willowonion.github.io/drive/privacy/">개인정보처리방침</a></p>

## 내 PC에 맞는 버전 선택하기

Windows **설정 → 시스템 → 정보 → 시스템 종류**에서 프로세서를 확인하고 아래 표에서 ZIP을 받으세요. x64 기반 PC는 x64, ARM 기반 PC는 ARM64를 선택하세요.

| 제품 | 탐색기에서 사용하는 방법 | x64 | ARM64 |
| --- | --- | --- | --- |
| **Drive Mount 1.0.0** | NAS에 `Z:`처럼 드라이브 문자를 지정합니다. | [ZIP 받기](https://github.com/willowonion/DamgowaDrive-Releases/releases/download/mount-v1.0.0/DamgowaDrive-Mount-1.0.0-win-x64-github.zip) | [ZIP 받기](https://github.com/willowonion/DamgowaDrive-Releases/releases/download/mount-v1.0.0/DamgowaDrive-Mount-1.0.0-win-arm64-github.zip) |
| **Drive Cloud 1.0.0 · Beta 5** | NAS를 폴더로 열고 필요한 파일만 내려받습니다. | 미지원 | [ZIP 받기](https://github.com/willowonion/DamgowaDrive-Releases/releases/download/cloud-v1.0.0-beta.5/DamgowaDrive-Cloud-1.0.0-beta.5-win-arm64.zip) |

ZIP 전체를 새 폴더에 풀어 주세요. 두 제품 모두 Windows 게시자 서명이 없어 실행할 때 경고가 나타날 수 있습니다. [다운로드 파일 확인하기](#github-build-verification)

### Mount로 드라이브 연결하기

1. **DamgowaDrive.exe**를 실행하고 **드라이브 추가**를 누르세요. 공유 폴더마다 다른 문자를 지정하려면 **여러 폴더 연결**을 선택하세요.
2. 같은 네트워크에서 SMB만 쓰면 바로 연결할 수 있습니다. WebDAV 또는 자동 선택을 사용하려면 [WinFsp](https://winfsp.dev/rel/)를 설치하세요.
3. NAS 주소와 계정을 입력하고 드라이브 문자를 정하세요. 연결한 뒤 탐색기의 **내 PC**에서 해당 드라이브를 여세요.

[Mount 설정과 사용법](https://github.com/willowonion/DamgowaDrive-Releases/blob/main/docs/MOUNT.md) · [인증서 확인과 네트워크 전환](https://github.com/willowonion/DamgowaDrive-Releases/blob/main/docs/HYBRID.md)

### Cloud로 폴더 열기

1. **DamgowaDrive.Cloud.exe**를 실행하세요. WinFsp는 필요 없습니다. 이 베타의 화면은 한국어로 표시됩니다.
2. **NAS 추가**에서 HTTPS WebDAV 기본 주소와 계정을 입력하세요. WebDAV만 사용한다면 로컬 SMB 주소는 비워 두세요.
3. **공유 폴더 불러오기**를 누르고 원하는 폴더를 고르세요. **선택한 폴더 저장 및 연결 → 탐색기 열기**를 누르면 파일을 열 때 내용을 내려받습니다.

**탐색기 자동 업로드는 기본적으로 꺼져 있습니다.** 한 번만 보내려면 **파일 업로드**로 사본을 올리세요. 자동 업로드를 켜면 보관함에 등록된 모든 공유가 대상입니다. NAS에 있는 폴더와 연결된 위치에 PC에만 저장해 둔 파일까지 올라갈 수 있으니 테스트용 공유 하나로 먼저 확인하세요.

자동으로 업로드하려면 HTTPS WebDAV 쓰기 권한이 필요합니다. 원본이 달라졌거나 안전하게 교체할 수 없으면 별도 사본을 만듭니다. 연결이 끊기면 재전송할 수 있도록 PC 파일을 제자리에 두세요. PC에서 파일을 지우거나 폴더를 만들어도 NAS에는 반영되지 않습니다. NAS에서 바꾼 내용도 이미 받은 파일에 자동으로 반영되지 않습니다.

[Cloud 사용법과 제한 사항](https://github.com/willowonion/DamgowaDrive-Releases/blob/beta/cloud-2.0-arm64/src/CloudReadme.md) · [NAS에서 확인할 항목](https://github.com/willowonion/DamgowaDrive-Releases/blob/beta/cloud-2.0-arm64/src/CloudReadme.md#nas에서-확인할-항목)

## 연결을 마칠 때

두 제품 모두 창을 닫으면 트레이에서 계속 실행됩니다. 전송이 끝나고 NAS에 파일이 저장된 것을 확인한 뒤 트레이 메뉴에서 **종료**를 선택하세요. 강제 종료하면 전송 중인 파일을 잃을 수 있습니다.

<a name="github-build-verification"></a>

## 다운로드 파일 확인하기

GitHub 빌드 증명으로 ZIP의 출처와 무결성을 확인할 수 있습니다. [GitHub CLI](https://cli.github.com/)를 사용한다면 다운로드 폴더에서 **받은 파일에 해당하는 명령 하나**를 실행하세요.

```powershell
gh attestation verify .\DamgowaDrive-Mount-1.0.0-win-x64-github.zip --repo willowonion/DamgowaDrive-Releases
gh attestation verify .\DamgowaDrive-Mount-1.0.0-win-arm64-github.zip --repo willowonion/DamgowaDrive-Releases
gh attestation verify .\DamgowaDrive-Cloud-1.0.0-beta.5-win-arm64.zip --repo willowonion/DamgowaDrive-Releases
```

| 제품 | 빌드 증명 | 파일 해시 | 구성요소와 라이선스 |
| --- | --- | --- | --- |
| Mount | [Windows x64 · ARM64](https://github.com/willowonion/DamgowaDrive-Releases/releases/download/mount-v1.0.0/DamgowaDrive-provenance.jsonl) | [SHA-256](https://github.com/willowonion/DamgowaDrive-Releases/releases/download/mount-v1.0.0/SHA256SUMS-github.txt) | [외부 구성요소](https://github.com/willowonion/DamgowaDrive-Releases/blob/main/THIRD-PARTY-NOTICES.txt) |
| Cloud | [Windows ARM64](https://github.com/willowonion/DamgowaDrive-Releases/releases/download/cloud-v1.0.0-beta.5/DamgowaDrive-provenance.jsonl) | [SHA-256](https://github.com/willowonion/DamgowaDrive-Releases/releases/download/cloud-v1.0.0-beta.5/SHA256SUMS-github.txt) | [외부 구성요소](https://github.com/willowonion/DamgowaDrive-Releases/blob/cloud-v1.0.0-beta.5/src/CloudNotices.txt) |

[MIT 라이선스](LICENSE) · [Mount 개인정보처리방침](https://github.com/willowonion/DamgowaDrive-Releases/blob/main/PRIVACY.txt) · [Cloud 개인정보처리방침](https://github.com/willowonion/DamgowaDrive-Releases/blob/cloud-v1.0.0-beta.5/src/CloudPrivacy.txt) · [rclone 소스](https://github.com/willowonion/DamgowaDrive-Releases/releases/download/v1.0.0/rclone-1.76.1-source.zip)

## 소스와 지원

[Mount 소스](https://github.com/willowonion/DamgowaDrive-Releases/tree/main) · [Cloud 소스](https://github.com/willowonion/DamgowaDrive-Releases/tree/beta/cloud-2.0-arm64) · [Mount 빌드 방법](https://github.com/willowonion/DamgowaDrive-Releases/blob/main/docs/MOUNT.md#소스에서-빌드) · [Cloud 빌드 방법](https://github.com/willowonion/DamgowaDrive-Releases/blob/beta/cloud-2.0-arm64/src/CloudReadme.md#빌드와-고지)

[WillowOnion에 문의하기](mailto:willowonion.contact@gmail.com) · 문의할 때는 NAS 주소, 계정, 비밀번호와 개인 파일명을 제외해 주세요.

WinFsp - Windows File System Proxy, Copyright (C) Bill Zissimopoulos · [WinFsp](https://github.com/winfsp/winfsp)
