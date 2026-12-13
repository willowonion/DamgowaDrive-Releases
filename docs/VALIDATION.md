# 1.0.0 무설치판 검사 기록

## 정식판 변경 검증

- 해제·전환 시 동일 세션 재확인과 마지막 전송 상태, 합산 범위 초과 처리 및 보류한 상태 알림을 검사했다.
- 공식 rclone 실행 파일 2개에서 확인한 모듈 235개의 원본과 Go 체크섬을 대조했다. 별도 소스 묶음으로 두 아키텍처용 rclone을 오프라인으로 빌드했다. 배포에는 공식 바이너리를 사용한다.
- 아래 368개에는 Linux 로컬 WebDAV 및 rclone 통합 시험이 포함된다. 외부 실행 파일이 없는 환경에서는 검사 수가 달라진다.

## 확인한 항목

- .NET SDK 10.0.405로 Windows ARM64와 x64 앱 및 검사기를 빌드했다. .NET Windows Desktop 10.0.16, rclone 1.76.1을 각 CPU에 맞게 포함했다.
- 자동 검사 368개가 통과했다. 기존 단독 드라이브와 SMB 묶음 불러오기, 폴더와 문자 대응, 공통 경로, 자격 증명 및 캐시 분리, 재연결과 종료 조건을 포함한다.
- Linux의 임시 WebDAV 서버에서 여러 공유 이름과 한글 폴더를 조회했다. Photos, Videos, Documents, 가족 사진의 하위 폴더를 각각 확인했다. 없는 공유 이름으로 접속하면 상위 경로를 열지 않고 오류가 발생했다.
- 모의 전환 시험에서 여러 드라이브의 전송 확인은 겹쳐서 진행하고 실제 전환 단계는 순서대로 진입했다. 첫 연결이 인증 오류로 중지되면 대기 중인 다음 전환을 보류했다.
- 로컬 WebDAV 업로드 대기 중 시험 작업을 강제로 중지한 뒤 같은 캐시로 다시 시작했다. 서버에 도착한 파일이 원본과 바이트 단위로 일치했다. 별도 rclone 작업은 유지했다.
- 전체 해제 시험에 미연결·일부 연결·전체 연결, 체크 선택 우선, 사용 중인 드라이브만 보류, 재시도, 확인 도중 세션 교체, 공통 WebDAV 해제 및 이전 자동 복구 예약 취소를 포함했다. 연결 로직의 모의 시험과 실행 파일 정적 검사 결과다.
- 한 드라이브 모드의 모의 시험에서 두 폴더만 선택한 뒤 외부망으로 바꾸면 SMB 두 개가 먼저 해제되고 WebDAV 하나만 실행됐다. 내부망으로 돌아와 전환을 확인하면 선택했던 두 폴더가 복원됐다. 해제 실패와 중복 네트워크 알림, 드라이브 문자 충돌도 검사했다.
- 오버레이에서 체크한 폴더와 연결 가능한 폴더를 구별하고, 체크한 항목이 작업 중일 때 전체 연결로 바뀌지 않는지 검사했다. 확인 전에 창을 닫거나 대상을 바꾸면 승인되지 않는지 확인 절차를 시험했다.
- 100%, 125%, 150%, 175%, 200%, 250% 배율에서 사방의 작업 표시줄과 음수 좌표 보조 화면을 고려했다. 150% 기준 오버레이 본체의 예상 폭은 477px이다. 메인 창의 명시적 열기 동작과 별도의 오버레이 코드를 정적으로 확인했다.
- 트레이 팝업 위치 계산은 보조 모니터와 작업 표시줄 위치, 작은 화면을 포함해 검사했다. 한글 첫 화면 설명은 Pretendard Regular 13 기준 예상 너비 325 DIP, 내용 영역 최대 550 DIP다. 실제 렌더링은 Windows에서 확인해야 한다.
- WPF의 한·영·일 리소스와 버튼 순서, 포함된 Pretendard 네 굵기, 아이콘, Windows 네이티브 구성요소의 아키텍처를 정적으로 확인했다.

## WinFsp 안내와 감지

WebDAV 전용, 자동 선택, SMB 전용의 설치 안내 조건을 검사했다. 누락된 rclone, 잘못된 아키텍처, 무결성 오류는 분리했다. ARM64 및 x64 형식의 PE 파일을 임시 경로에 복사해서 DLL 또는 SYS 누락, 불완전한 파일, 다른 아키텍처, 설치 폴더 혼합, 설치 후 재확인을 모의 시험했다. 실제 드라이버를 설치하거나 로드하지 않았다.

배포본의 한·영·일 안내 문구와 버튼 이벤트, 공식 다운로드 페이지 주소, 설치 확인 경로를 정적으로 확인했다. Windows에서 MSI 설치 전후의 UI, 레지스트리, 드라이버 동작은 [실기 시험 절차](TESTING.md)에 명시했다.

## 트레이 클릭 재현

0.6.2에 동봉된 ARM64와 x64의 System.Windows.Forms.dll에서 NotifyIcon.WmMouseUp의 OnMouseClick 호출을 확인했다. MouseEventArgs의 클릭 횟수가 0이었다. 이전 버전과 수정 버전의 실제 이벤트 처리 메서드를 독립적인 모의 입력으로 비교했다. 왼쪽 버튼과 횟수 0을 보냈을 때 이전 코드는 무시하고 수정 코드는 표시를 한 번 요청했다. 두 아키텍처의 새 앱 어셈블리 모두 get_Clicks에 의존하지 않는지도 검사했다. WPF 창이 화면에 그려지는 단계는 이 시험에 포함되지 않았다.

## 트레이에 남은 연결 확인

메인 창을 만들지 않고 트레이에서 시작하는 조건과 창 정리 경로를 정적으로 검사했다. ARM64와 x64 앱에 각각 메모리 절약 설정 5와 3이 들어 있는지 확인했다. 오버레이 재사용 시간, 화면 표시 중 수집 금지와 최소 수집 간격을 자동 검사했다. Linux에서 WebDAV 업로드 대기 중 앱과 동일한 방식으로 관리 힙을 정리한 뒤 기존 rclone 프로세스가 계속 실행되고 전송 결과가 원본과 일치하는지 검사했다.

## 0.6.4에서 측정한 WebDAV 읽기 버퍼 비교

Linux x64에서 rclone 1.76.1 한 프로세스에 로컬 WebDAV 서버를 연결했다. 앱의 인증과 VFS 쓰기 캐시 설정을 적용하고 루프백 WebDAV로 읽었다. 매회 새 작업으로 시작해 폴더를 한 번 조회하고 1초 뒤 메모리를 측정했다. 32 MiB 파일 세 개를 동시에 열고 0.9초 대기한 뒤 모두 읽었다. SHA-256이 원본과 일치하는지 매번 확인하고, 읽기가 끝난 뒤 약 5초에 메모리를 다시 측정했다.

| 파일별 버퍼 설정 | 읽기 전 | 읽기 완료 5초 뒤 | 기존 대비 차이 |
| --- | ---: | ---: | ---: |
| 0.6.3 기본값 16 MiB | 68.4 MiB | 116.6 MiB | 기준 |
| 0.6.4 ARM64에 적용한 4 MiB | 68.8 MiB | 81.0 MiB | 35.6 MiB 감소 |
| 0.6.4 x64에 적용한 8 MiB | 68.1 MiB | 92.4 MiB | 24.2 MiB 감소 |

수치는 /proc/PID/smaps_rollup에서 집계한 PSS의 3회 중앙값이다. 공유 페이지는 사용하는 프로세스 사이에 비례 배분한다. 세 설정 모두 같은 Linux x64 장비에서 측정했다. 파일을 읽기 전 메모리는 거의 같았고, 읽은 뒤에는 버퍼 설정에 따른 차이가 드러났다. 장시간 유휴 상태에서 같은 차이가 지속된다는 의미는 아니다.

위 표의 대상은 WebDAV 작업 한 개다. WPF 본체, Windows ARM64, WinFsp, 시험 서버와 클라이언트는 측정 범위에 포함하지 않았다. 실제 사용 중인 PC의 수치는 트레이 우클릭 메뉴에서 확인한다. 메뉴에 표시하는 전용 작업 집합과 PSS는 측정 기준이 다르다.

## Windows에서 남은 확인

실제 Windows WPF 화면과 글꼴 렌더링, 트레이 팝업 조작과 모니터 간 배율 변경, WinFsp 마운트, SMB 공유 조회 및 드라이브 해제, ASUSTOR의 접근 권한, 네트워크 이동과 절전 복귀는 실기 검증 전이다. 전환 중 열린 문서를 유지하거나 모든 미전송 파일을 복구한다고 보장할 수 없다. [실기 시험 절차](TESTING.md)에 따라 복사본으로 확인한다.

## 자동 검사 출력

```text
PASS UTF-8 path
PASS literal path
PASS no password in profile display
PASS BadHost
PASS BadHost
PASS BadLetter
PASS BadName
PASS BadLogin
PASS BadPath
PASS BadHost
PASS BadCache
PASS Duplicate
PASS Duplicate
PASS cache identity
PASS network mount, volume and read-only options
PASS block unsafe unmount
PASS fail closed
PASS battery-aware backoff stops
PASS limit reconnect triggers
PASS 0.1 profile defaults to WebDAV
PASS one letter and matching share
PASS hybrid binding round trip
PASS both network and hardware must match
PASS new local target requires re-entry
PASS reject non-LAN or ambiguous address 8.8.8.8
PASS reject non-LAN or ambiguous address 172.32.0.3
PASS reject non-LAN or ambiguous address 127.0.0.1
PASS reject non-LAN or ambiguous address 169.254.4.2
PASS reject non-LAN or ambiguous address 192.168.1.2:445
PASS reject non-LAN or ambiguous address nas.example.com
PASS reject non-LAN or ambiguous address 10.4
PASS reject non-LAN or ambiguous address ::ffff:192.168.1.24
PASS reject non-LAN or ambiguous address 192.168.01.1
PASS private IPv4 range boundaries
PASS reject self, off-link, network and broadcast
PASS prevent automatic downgrade
PASS prevent different folder
PASS require verified identity
PASS reject invalid device
PASS reject path in share name
PASS no false SMB read-only guarantee
PASS automatic prefers trusted SMB
PASS automatic HTTPS fallback
PASS unclean WebDAV session takes priority
PASS read-only stays on WebDAV
PASS legacy WebDAV never selects SMB
PASS SMB-only selection
PASS SMB-only never falls back
PASS unclean cache locks out SMB
PASS do not steal conflicting mapping
PASS no unnecessary remount
PASS unknown transfers block switch
PASS busy cannot be overridden
PASS ask about open files
PASS confirmed idle switch
PASS SMB requires native non-force cancellation
PASS explain IP SAN mismatch
PASS explain DNS mismatch
PASS explain expiration
PASS explain trust chain
PASS explain wrong protocol
PASS separate port and authentication
PASS Explorer claim unused Z
PASS Explorer claim D
PASS Explorer exclude C
PASS Explorer reject invalid letter
PASS Explorer keep HKLM icon
PASS Explorer keep HKCU icon
PASS Explorer keep non-string
PASS Explorer keep empty user value
PASS Explorer same icon without ownership
PASS Explorer idempotent refresh
PASS Explorer normal disconnect
PASS Explorer machine override while live
PASS Explorer changed by user
PASS Explorer interrupted write
PASS Explorer no change on spare drive
PASS 0.2 settings and credentials survive with Explorer icon enabled
PASS Explorer icon opt-out persists
PASS 0.3 profiles preserved without servers
PASS WebDAV root plus P V D
PASS WebDAV identity untouched
PASS single local identity
PASS SMB UNC
PASS group uses only local SMB
PASS group connection settings
PASS credential stored once and not displayed
PASS group round trip, disabled share retained
PASS reject reserved letter
PASS change selection without mutating another lease
PASS remove group keeps WebDAV
PASS disable all shares retains NAS only
PASS empty list
PASS case insensitive duplicate
PASS duplicate within NAS
PASS collision with WebDAV
PASS reject nested share
PASS reject traversal
PASS reject IPC
PASS protect ID of another profile
PASS reject nonlocal server
PASS require confirmed network
PASS require confirmed MAC
PASS reject missing secret
PASS same share name across two NAS
PASS one account per IP
PASS invalid updates leave current configuration intact
PASS password bound to account and confirmed NAS
PASS photo video document shortcuts
PASS fallback to free letter
PASS no free letters
PASS only ordinary shared folders offered
PASS automatic LAN handling LanPublic
PASS automatic LAN handling LanArp
PASS automatic LAN handling LanSubnet
PASS automatic LAN handling LanChanged
PASS wait for continuous idle despite delayed write
PASS ordinary idle shutdown
PASS persistent queue blocks normal close
PASS upload blocks normal close
PASS active file blocks normal close
PASS cache error is not generic busy
PASS out of space is not generic busy
PASS statistics failure blocks normal close
PASS match verified worker
PASS refuse unverified process
PASS refuse missing marker
PASS refuse replaced session
PASS refuse reused PID
PASS refuse wrong process
PASS refuse other installation
PASS hybrid group preserves standalone root and excludes unchecked rows
PASS all grouped drives have one common HTTPS origin
PASS SMB share and WebDAV child correspond exactly
PASS trusted LAN, away, then pending DAV recovery
PASS identical drive letters on both transports
PASS one DAV remote per selected share
PASS UTF-8 collection names
PASS root expands into separate child collections
PASS reuse parent from editor without doubling a leaf
PASS disabled rows have no allocated drive
PASS group password and endpoint stored once and round trip
PASS legacy SMB stays local when an endpoint was never registered
PASS saved credential never moves to a newly entered DAV server
PASS unchanged targets keep IDs after a name or password change
PASS root change isolates all cache IDs including unchecked rows
PASS switch to local only detaches prior cache identity
PASS same share name at two servers keeps distinct DAV volume labels
PASS one switch approval per NAS only
PASS switch approval cannot extend to a different identity
PASS separate scheme and host
PASS reject invalid port
PASS reject empty path segments
PASS reject parent path
PASS require absolute collection
PASS prohibit unexpected nested paths
PASS case mismatches are blocked
PASS never allow automatic downgrade
PASS reject truncated folder list
PASS only ordinary unique top-level folders are offered
PASS parallel idle checks, one remount at a time
PASS later drive keeps its mount during the first switch
PASS failed login cancels waiting switches before detaching
PASS keep existing Z and add four local letters plus one root reservation
PASS only one WebDAV root, without any share suffix
PASS selected local rows are native SMB only
PASS disabled share remains only in preferences
PASS unified layout and single credential round trip
PASS 0.5 data stays on the original per-share mode
PASS changing parent path isolates root cache, preserving SMB targets
PASS password update reuses unchanged root identity
PASS disallow overlapping root and share letters
PASS root cannot take standalone drive letter
PASS root cannot borrow standalone cache
PASS no root without WebDAV endpoint
PASS require at least one enabled SMB folder
PASS reject system root drive letter
PASS manual start displays local choices without connecting
PASS quick pick connects selected shares exactly once
PASS connect all never toggles an existing connection off
PASS outside switch releases selected shares before a single root mount
PASS outside list collapses to one drive
PASS duplicate network events do not remount the root
PASS an active transfer blocks premature return
PASS wait for one confirmation before returning to native SMB
PASS return restores only the chosen SMB subset
PASS connect all fills gaps only
PASS busy native mapping blocks dual access and schedules a retry
PASS one root mount after busy state clears
PASS failed root disconnect retains selection
PASS manually disconnected local drive stays disconnected
PASS explicit disconnect cancels automatic return
PASS away startup creates only one active drive
PASS queued DAV recovery takes priority even at home
PASS authentication failure prevents repeated logins
PASS use one root when no share is available
PASS a selection cannot alter a different NAS
PASS global release counts only the actual remote root
PASS after root release all SMB choices are available again
PASS busy local folders can have a network retry queued
PASS global stop cancels retry without forcing busy mounts
PASS no WebDAV fallback after successful explicit global stop
PASS offline batch offers connect all only
PASS explicit selection takes priority when offline
PASS connect all changes the same control to disconnect all
PASS one confirmation covers all attached letters
PASS cancel leaves every connection intact
PASS same letter with a new session invalidates the pending disconnect
PASS partially connected list keeps disconnect all and skips offline folders
PASS individual checked folders still connect in a mixed list
PASS new connection while dialog is open invalidates approval
PASS independent idle checks run concurrently and each drive is requested once
PASS busy drive stays connected and button remains disconnect all
PASS a second release attempt targets only the remaining drive
PASS last release restores connect all
PASS stale session is never sent to the release routine
PASS a lingering lease is not counted as released
PASS older profiles retain normal window startup
PASS tray startup preserves both NAS modes and all target identities
PASS overlay sends only checked available folders
PASS overlay all skips online and busy connections
PASS unavailable checked folder cannot trigger connect-all
PASS empty overlay never initiates login
PASS unchanged confirmation allows original targets
PASS replaced profile cannot use stale confirmation
PASS no extra share joins an open switch prompt
PASS disconnect waits for explicit confirmation
PASS second request cannot replace the displayed prompt
PASS clicking outside cancels disconnect
PASS late click cannot approve a hidden prompt
PASS escape cancels SMB switch
PASS visible acceptance resolves exactly once
PASS 150 percent visible panel width matches the reference
PASS empty and single-drive surfaces stay compact
PASS five drives fit without scrolling
PASS SMB return button gets its own row
PASS long list remains bounded
PASS bottom taskbar and auto-hide
PASS detect top taskbar
PASS detect left taskbar
PASS detect right taskbar
PASS 150 percent overlay on monitor with negative origin
PASS top bar anchors at right
PASS right bar anchors above tray corner
PASS left bar anchors above tray corner
PASS all edges stay within mixed-DPI work area at 100 percent
PASS all edges stay within mixed-DPI work area at 125 percent
PASS all edges stay within mixed-DPI work area at 150 percent
PASS all edges stay within mixed-DPI work area at 175 percent
PASS all edges stay within mixed-DPI work area at 200 percent
PASS all edges stay within mixed-DPI work area at 250 percent
PASS left click opens hidden overlay without a click-count requirement
PASS a second click closes an open overlay
PASS right click is reserved for the tray menu
PASS no new quick window during shutdown or a modal dialog
PASS shell focus loss before mouse-up cannot reopen the dismissed overlay
PASS dismissing elsewhere or previously does not block the next tray click
PASS SMB-only snapshot does not invent WebDAV workers
PASS private RAM totals include each owned process once
PASS all rows use the same working-set metric on fallback
PASS RAM totals are 64-bit
PASS current process sampled on demand
PASS 64-bit EX2 working set field offsets
PASS ARM64 popup retained for less time than x64
PASS no collection loop on hidden startup
PASS skip collection if another window is visible
PASS skip collection during a connection command
PASS idle cleanup allowed after window release
PASS an idle window cleanup cannot repeat unprompted
PASS rapid popup use does not repeatedly compact
PASS later cleanup allowed after cooldown
PASS ARM64 uses 4 MiB and x64 uses 8 MiB per open reader
PASS quiet tray has no queued polling
PASS do not lose exit while a mount is busy
PASS worker follow-up does not manufacture a network change
PASS coalesce network requests while preserving worker wakeup
PASS network update delivered once
PASS unchanged idle mount can release
PASS lost or swapped mount blocks release after idle check
PASS new queued upload blocks release
PASS new write in progress blocks release
PASS new transfer blocks release
PASS last-moment cache fault blocks release
PASS invalid transfer counter handled conservatively
PASS invalid transfer counter handled conservatively
PASS single disconnect cannot reuse an earlier approval
PASS normal exit preserves a replacement session
PASS missing WinFsp is distinct from a missing engine
PASS WebDAV editor offers installation
PASS automatic selection offers installation
PASS SMB-only setup needs no driver prompt
PASS installed driver hides setup across all modes
PASS missing rclone gets its own fix
PASS wrong rclone architecture keeps the original message
PASS integrity warnings take priority
PASS missing driver is not retried on a timer
PASS installation link is the fixed public WinFsp page
PASS empty installation list is handled
PASS ignore relative installation paths
PASS WebDAV root and Z letter retained on either network
PASS win-arm64 optional WebDAV setup included
PASS win-arm64 tray lifetime is independent of windows
PASS win-arm64 no forced process working set trim
PASS win-arm64 compiled tray listens for the button and does not read Clicks
PASS win-arm64 includes quick dispatch and RAM menu
PASS Arm64 missing driver rejected
PASS Arm64 incomplete driver rejected
PASS Arm64 recheck sees a newly completed pair
PASS Arm64 wrong CPU rejected despite matching names
PASS Arm64 missing library rejected
PASS Arm64 cannot combine partial installations
PASS Arm64 falls through to complete installation
PASS native Arm64 DamgowaDrive.exe
PASS native Arm64 Drive.Checks.exe
PASS native Arm64 rclone.exe
PASS native Arm64 coreclr.dll
PASS native Arm64 wpfgfx_cor3.dll
PASS native Arm64 hostfxr.dll
PASS native Arm64 hostpolicy.dll
PASS win-x64 optional WebDAV setup included
PASS win-x64 tray lifetime is independent of windows
PASS win-x64 no forced process working set trim
PASS win-x64 compiled tray listens for the button and does not read Clicks
PASS win-x64 includes quick dispatch and RAM menu
PASS X64 missing driver rejected
PASS X64 incomplete driver rejected
PASS X64 recheck sees a newly completed pair
PASS X64 wrong CPU rejected despite matching names
PASS X64 missing library rejected
PASS X64 cannot combine partial installations
PASS X64 falls through to complete installation
PASS native X64 DamgowaDrive.exe
PASS native X64 Drive.Checks.exe
PASS native X64 rclone.exe
PASS native X64 coreclr.dll
PASS native X64 wpfgfx_cor3.dll
PASS native X64 hostfxr.dll
PASS native X64 hostpolicy.dll
rclone 1.76.1
PASS reject untrusted TLS certificate TlsTrust
PASS reject wrong password Auth
PASS live DAV listing returns all direct Unicode folders and excludes files
PASS same child folder visible under P:
PASS same child folder visible under V:
PASS same child folder visible under D:
PASS same child folder visible under F:
PASS missing child reports missing folder without mounting the parent
PASS real WebDAV listing with Unicode password
PASS credential isolation
PASS running WebDAV worker accepted the selected read buffer
PASS live rclone and reattached handle count once in RAM snapshot
PASS authenticated daemon and PID recovery
PASS recovery probe checks WebDAV root
PASS real WebDAV PUT
PASS real WebDAV GET, byte equality
PASS real VFS idle snapshot
PASS VFS accepts app cache parameters
PASS VFS locally accepted a file that is not on NAS yet
PASS same WebDAV process retained across managed cleanup
PASS VFS deferred write completed byte-for-byte
PASS VFS read-only GET
PASS VFS read-only rejects PUT
PASS orderly rcd shutdown
PASS cross-session stop refused
PASS force test begins before deferred upload
PASS force exit touches the selected rclone worker only
PASS force path preserves cache directory
PASS exited worker is not reattached
PASS queued file replayed byte-for-byte from the retained cache
368 checks passed.
UI resources 267 per language, 157 static keys, 7 XAML documents
Exit layout OK, red ForceExitButton follows NormalExit in horizontal stack
Pretendard-Bold.otf weight 700 Korean glyphs OK
Pretendard-Medium.otf weight 500 Korean glyphs OK
Pretendard-Regular.otf weight 400 Korean glyphs OK
Pretendard-SemiBold.otf weight 600 Korean glyphs OK
win-arm64 native 22 managed 451 fonts/strings/icon/rclone OK
win-x64 native 23 managed 451 fonts/strings/icon/rclone OK
Welcome text advances in DIPs 376.1 -> 324.7
Welcome width before shaping at 100 percent: 316 px; available 550 px
Welcome width before shaping at 125 percent: 404 px; available 688 px
Welcome width before shaping at 150 percent: 492 px; available 825 px
Welcome width before shaping at 200 percent: 643 px; available 1100 px
Overlay XAML and actions OK. One explicit route to the dashboard, no popup message box.
Tray start opt-in and deferred error controls OK.
Batch bindings OK, estimated Korean title + disconnect button 240 of 290 DIP
Both .NET desktop runtimes match the binaries inspected for NotifyIcon. No click-count dependency.
v0.6.2 left event, Clicks=0: suppressed
v1.0.0 left event, Clicks=0: one request
Right click, count=1, close, deactivation before mouse-up: OK
Verified win-arm64 System.GC.ConserveMemory 5
Verified win-x64 System.GC.ConserveMemory 3
Tray-first start, main view disposal and session-independent overlay cleanup checks OK.
ko setup button width before shaping 302.9 of 450 DIP, wrapping enabled
en setup button width before shaping 403.0 of 450 DIP, wrapping enabled
WebDAV setup UI, fixed download URL, non-interactive startup and component-only refresh paths checked.
```


---

WinFsp - Windows File System Proxy, Copyright (C) Bill Zissimopoulos · [WinFsp](https://github.com/winfsp/winfsp)
