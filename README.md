<h1 align="center">
  <img src="https://willowonion.github.io/drive.png" width="96" height="96" alt=""><br>
  담고와 Drive · Damgowa Drive
</h1>

<p align="center">Windows 11 탐색기에서 NAS 파일을 여세요. 드라이브 문자가 필요한 경우 Mount를, 필요한 파일만 내려받아 폴더에서 작업하려면 Cloud를 선택하세요.</p>
<p align="center"><a href="https://willowonion.github.io/drive/">다운로드와 사용법</a> · <a href="https://willowonion.github.io/drive/en/">English</a> · <a href="https://willowonion.github.io/drive/ja/">日本語</a> · <a href="https://willowonion.github.io/drive/privacy/">개인정보처리방침</a></p>

| 버전 | Windows 11 | 탐색기 사용 방식 |
| --- | --- | --- |
| **담고와 Drive Mount 1.0.0** | x64 · ARM64 | Z: 등 드라이브 문자로 연결합니다. SMB만 쓰면 추가 설치가 필요 없고 WebDAV와 자동 선택에는 [WinFsp](https://winfsp.dev/rel/)가 필요합니다. |
| **담고와 Drive Cloud 1.0.0** · 베타 | ARM64 | Cloud Files API로 NAS를 폴더로 열고 파일을 필요할 때 내려받습니다. [Cloud 안내 및 코드](https://github.com/willowonion/DamgowaDrive-Releases/blob/beta/cloud-2.0-arm64/src/CloudReadme.md) |

두 버전은 따로 업데이트합니다. [GitHub Releases](https://github.com/willowonion/DamgowaDrive-Releases/releases)에서 제품명과 CPU에 맞는 무설치 ZIP을 선택하세요. 이전 [v1.0.0 배포본](https://github.com/willowonion/DamgowaDrive-Releases/releases/tag/v1.0.0)은 Mount의 이전 명칭으로 보존합니다.

### 실행과 빌드 확인

기존 앱의 전송이 끝나면 트레이에서 종료하고 새 폴더에 압축을 전부 풀어 주세요. Mount는 **DamgowaDrive.exe**, Cloud는 **DamgowaDrive.Cloud.exe**를 실행합니다. 저장된 설정과 로컬 파일 경로는 버전별로 구분됩니다.

Windows 게시자 서명이 없어 경고가 나타날 수 있습니다. GitHub 빌드 증명은 배포 ZIP의 출처와 무결성을 확인하는 용도입니다. [GitHub CLI](https://cli.github.com/)로 검증할 때는 아래의 파일명을 실제 받은 파일명으로 바꾸세요.

```powershell
gh attestation verify .\DamgowaDrive-Mount-1.0.0-win-arm64-github.zip --repo willowonion/DamgowaDrive-Releases
```

[MIT 라이선스](LICENSE) · [Mount 개인정보처리방침](PRIVACY.txt) · [구성요소와 저작권](THIRD-PARTY-NOTICES.txt) · [rclone 소스](https://github.com/willowonion/DamgowaDrive-Releases/releases/download/v1.0.0/rclone-1.76.1-source.zip)

## Drive Cloud 1.0.0 · Beta 5

이 브랜치는 ARM64용 Cloud 버전입니다. 이전 실험판 2.0.0-beta.4의 보관함과 설정을 이어서 사용합니다. Mount 버전은 [main](https://github.com/willowonion/DamgowaDrive-Releases/tree/main)에서 관리합니다.

**탐색기 자동 업로드**를 켜면 등록한 공유의 기존 NAS 폴더에서 추가하거나 수정한 파일을 HTTPS WebDAV로 전송합니다. PC에만 있던 파일도 대상입니다. 연결이 끊기면 파일을 그대로 두고 다시 연결하세요. 충돌하면 별도 사본을 저장하며 삭제와 새 폴더 생성은 전파하지 않습니다. [사용법과 제한 사항](src/CloudReadme.md) · [개인정보처리방침](src/CloudPrivacy.txt) · [구성요소 및 라이선스](src/CloudNotices.txt)
