# 1.0.0 지원 범위

Windows 11 ARM64와 x64에 각각 무설치 ZIP을 제공한다. 설정과 캐시는 Windows 계정별로 저장한다. WebDAV 연결은 WinFsp를 별도로 설치해야 한다. SMB만 사용하는 경우 추가 설치는 없다.

## 이번 버전에서 확인할 사항

- 첫 실행과 업데이트 시 기존 프로필을 불러오는지 확인한다.
- ARM64와 x64에서 트레이 한 번 클릭, 다중 공유 해제, 절전 복귀 후 전환을 확인한다.
- 강제 종료 후에는 원본과 NAS 반영 상태를 확인할 때까지 캐시를 유지한다.
- 이 배포본에 코드 서명이나 자동 업데이트, 설치 마법사는 포함되지 않는다.

[검사 기록](VALIDATION.md) · [Windows 시험 절차](TESTING.md) · [의존성](DEPENDENCIES.md)


---

WinFsp - Windows File System Proxy, Copyright (C) Bill Zissimopoulos · [WinFsp](https://github.com/winfsp/winfsp)
