; Each setup carries one native application and a matching rclone.
Unicode true
!if "${RID}" == "win-x64"
 Target amd64-unicode
!else if "${RID}" == "win-arm64"
 Target x86-unicode
!else
 !error "Unsupported RID"
!endif
!include "MUI2.nsh"
!include "x64.nsh"
!include "LogicLib.nsh"
!define ARP "Software\Microsoft\Windows\CurrentVersion\Uninstall\WillowOnion.DamgowaDrive"
!define ROOT "$LOCALAPPDATA\Programs\WillowOnion\Damgowa Drive"
!define STATE "$LOCALAPPDATA\WillowOnion\DamgowaDrive"
!define MAIN "DamgowaDrive.exe"
!define LINK "담고와 Drive.lnk"
!define ICON "${PAYLOAD}\Assets\DamgowaDrive.ico"
!define MUI_ICON "${ICON}"
!define MUI_UNICON "${ICON}"
!define MUI_WELCOMEFINISHPAGE_BITMAP "sidebar.bmp"
!define MUI_UNWELCOMEFINISHPAGE_BITMAP "sidebar.bmp"
!define MUI_ABORTWARNING
!define MUI_COMPONENTSPAGE_NODESC
Name "담고와 Drive"
OutFile "${OUTPUT}"
InstallDir "${ROOT}"
RequestExecutionLevel user
ManifestDPIAware true
SetCompressor /SOLID lzma
SetCompressorDictSize 32
CRCCheck force
BrandingText "WillowOnion  ·  ${VERSION}  ·  ${RID}"
VIProductVersion "${VERSION}.0"
VIAddVersionKey /LANG=1033 "FileDescription" "Damgowa Drive Setup (${RID})"
VIAddVersionKey /LANG=1033 "ProductName" "Damgowa Drive"
VIAddVersionKey /LANG=1033 "CompanyName" "WillowOnion"
VIAddVersionKey /LANG=1033 "LegalCopyright" "© WillowOnion"
VIAddVersionKey /LANG=1033 "FileVersion" "${VERSION}.0"
VIAddVersionKey /LANG=1033 "ProductVersion" "${VERSION}"

!define MUI_WELCOMEPAGE_TEXT "$(StartText)"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\${MAIN}"
!define MUI_FINISHPAGE_TEXT "$(CompleteText)"
!define MUI_FINISHPAGE_LINK "$(DriverLink)"
!define MUI_FINISHPAGE_LINK_LOCATION "https://winfsp.dev/rel/"
!define MUI_FINISHPAGE_LINK_COLOR "006E71"
!insertmacro MUI_PAGE_FINISH
!define MUI_UNCONFIRMPAGE_TEXT_TOP "$(RemovalText)"
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_UNPAGE_FINISH
!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "Korean"
!insertmacro MUI_LANGUAGE "Japanese"

LangString StartText ${LANG_KOREAN} "현재 Windows 계정에 담고와 Drive를 설치합니다.$\r$\n$\r$\n기존 앱이 실행 중이면 전송을 마치고 트레이 메뉴에서 종료하세요. 저장된 연결 설정은 그대로 사용할 수 있습니다.$\r$\n$\r$\nWebDAV 사용 시 WinFsp가 필요합니다. 이미 설치했다면 다시 설치할 필요가 없습니다."
LangString StartText ${LANG_ENGLISH} "Install Damgowa Drive for this Windows account.$\r$\n$\r$\nFinish transfers and exit the previous app from the system tray. Existing profiles are kept.$\r$\n$\r$\nWebDAV requires WinFsp. If it is already installed, keep your current installation."
LangString StartText ${LANG_JAPANESE} "この Windows アカウントにダムゴワ Drive をインストールします。$\r$\n$\r$\n転送を完了し、トレイから旧版を終了してください。接続設定は保持されます。$\r$\n$\r$\nWebDAV には WinFsp が必要です。すでに導入済みの場合は再インストール不要です。"
LangString CompleteText ${LANG_KOREAN} "시작 메뉴에서 담고와 Drive를 열 수 있습니다.$\r$\n$\r$\nWebDAV를 처음 사용한다면 아래 링크에서 WinFsp를 설치한 후 앱을 실행하세요."
LangString CompleteText ${LANG_ENGLISH} "Open Damgowa Drive from Start.$\r$\n$\r$\nFor a new WebDAV setup, install WinFsp from the official site below before opening the app."
LangString CompleteText ${LANG_JAPANESE} "スタートメニューから開けます。$\r$\n$\r$\n初めて WebDAV を使う場合は下のリンクから WinFsp を導入してから起動してください。"
LangString DriverLink ${LANG_KOREAN} "WinFsp 공식 설치 페이지 열기"
LangString DriverLink ${LANG_ENGLISH} "Open the official WinFsp download page"
LangString DriverLink ${LANG_JAPANESE} "WinFsp 公式ダウンロードページを開く"
LangString RemovalText ${LANG_KOREAN} "담고와 Drive와 바로 가기를 제거합니다. 저장된 NAS 설정과 로컬 캐시, WinFsp는 유지합니다. NAS의 파일은 삭제되지 않습니다."
LangString RemovalText ${LANG_ENGLISH} "Remove the application and shortcuts. Saved profiles, local caches, WinFsp and files on the NAS are kept."
LangString RemovalText ${LANG_JAPANESE} "アプリとショートカットを削除します。接続設定、キャッシュ、WinFsp、NAS 上のファイルは保持されます。"
LangString Busy ${LANG_KOREAN} "파일 전송을 마친 후 시스템 트레이에서 담고와 Drive를 완전히 종료하고 다시 시도하세요."
LangString Busy ${LANG_ENGLISH} "Finish file transfers and exit Damgowa Drive from the system tray, then retry."
LangString Busy ${LANG_JAPANESE} "ファイルの転送を完了し、トレイからダムゴワ Drive を終了して再試行してください。"
LangString WrongArch ${LANG_KOREAN} "이 설치 파일은 ${RID} 전용입니다. Windows 설정의 시스템 종류에 맞는 파일을 사용하세요."
LangString WrongArch ${LANG_ENGLISH} "This setup is for ${RID}. Check System type in Windows Settings and use the matching setup."
LangString WrongArch ${LANG_JAPANESE} "このファイルは ${RID} 用です。Windows のシステムの種類に合ったファイルを選択してください。"
LangString Desktop ${LANG_KOREAN} "바탕 화면에 바로 가기 만들기"
LangString Desktop ${LANG_ENGLISH} "Create a desktop shortcut"
LangString Desktop ${LANG_JAPANESE} "デスクトップにショートカットを作成"
LangString Base ${LANG_KOREAN} "담고와 Drive 및 시작 메뉴 바로 가기"
LangString Base ${LANG_ENGLISH} "Damgowa Drive and Start menu shortcut"
LangString Base ${LANG_JAPANESE} "ダムゴワ Drive とスタートメニューのショートカット"

Var InstanceLock
Var SetupLock
!macro Prepare
 SetShellVarContext current
 SetRegView 64
 StrCpy $INSTDIR "${ROOT}"
 System::Call 'kernel32::CreateMutexW(p 0, i 0, w "Local\WillowOnion.DamgowaDrive.Setup") p .r0 ?e'
 Pop $1
 StrCpy $SetupLock $0
 ${If} $1 == 183
 ${OrIf} $0 == 0
   SetErrorLevel 1618
   Abort
 ${EndIf}
!macroend

Function .onInit
 !insertmacro Prepare
 !if "${RID}" == "win-arm64"
  ${IfNot} ${IsNativeARM64}
 !else
  ${IfNot} ${IsNativeAMD64}
 !endif
  MessageBox MB_OK|MB_ICONSTOP "$(WrongArch)" /SD IDOK
  SetErrorLevel 1633
  Abort
 ${EndIf}
FunctionEnd

Function un.onInit
 !insertmacro Prepare
FunctionEnd

; Older portable installations use the same exclusive, per-account lock.
!macro Acquire
 IfFileExists "${STATE}\running.lock" 0 acquired
 retryLock:
 System::Call 'kernel32::CreateFileW(w "${STATE}\running.lock", i 0x80000000, i 0, p 0, i 3, i 0x80, p 0) p .r0'
 StrCpy $InstanceLock $0
 ${If} $0 == -1
  MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "$(Busy)" /SD IDCANCEL IDRETRY retryLock
  SetErrorLevel 32
  Abort
 ${EndIf}
 acquired:
!macroend

!macro Release
 ${If} $InstanceLock != ""
  StrCpy $0 $InstanceLock
  System::Call 'kernel32::CloseHandle(p r0)'
  StrCpy $InstanceLock ""
 ${EndIf}
!macroend

Section "$(Base)" SecCore
 SectionIn RO
 !insertmacro Acquire
 SetOutPath "$INSTDIR"
 SetOverwrite on
 File /r "${PAYLOAD}\*"
 WriteUninstaller "$INSTDIR\Uninstall.exe"
 CreateShortcut "$SMPROGRAMS\${LINK}" "$INSTDIR\${MAIN}" "" "$INSTDIR\${MAIN}" 0
 WriteRegStr HKCU "${ARP}" "DisplayName" "담고와 Drive"
 WriteRegStr HKCU "${ARP}" "DisplayVersion" "${VERSION}"
 WriteRegStr HKCU "${ARP}" "Publisher" "WillowOnion"
 WriteRegStr HKCU "${ARP}" "InstallLocation" "$INSTDIR"
 WriteRegStr HKCU "${ARP}" "DisplayIcon" '"$INSTDIR\${MAIN}",0'
 WriteRegStr HKCU "${ARP}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
 WriteRegStr HKCU "${ARP}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
 WriteRegDWORD HKCU "${ARP}" "EstimatedSize" ${KIB}
 WriteRegDWORD HKCU "${ARP}" "NoModify" 1
 WriteRegDWORD HKCU "${ARP}" "NoRepair" 1
 !insertmacro Release
SectionEnd

Section /o "$(Desktop)" Shortcut
 CreateShortcut "$DESKTOP\${LINK}" "$INSTDIR\${MAIN}" "" "$INSTDIR\${MAIN}" 0
 WriteRegDWORD HKCU "${ARP}" "HasDesktopLink" 1
SectionEnd

!macro ReleaseIcon Letter
 !define Slot "Software\Classes\Applications\Explorer.exe\Drives\${Letter}\DefaultIcon"
 ReadRegStr $0 HKCU "${Slot}" "WillowOnion.DamgowaDrive.Icon.v1"
 ${If} $0 == "$INSTDIR\Assets\DamgowaDrive.ico"
  ReadRegStr $1 HKCU "${Slot}" ""
  ${If} $1 == $0
   DeleteRegValue HKCU "${Slot}" ""
   StrCpy $2 1
  ${EndIf}
  DeleteRegValue HKCU "${Slot}" "WillowOnion.DamgowaDrive.Icon.v1"
  DeleteRegKey /ifempty HKCU "${Slot}"
 ${EndIf}
 !undef Slot
!macroend

Section "Uninstall"
 !insertmacro Acquire
 ReadRegDWORD $0 HKCU "${ARP}" "HasDesktopLink"
 ${If} $0 == 1
  Delete "$DESKTOP\${LINK}"
 ${EndIf}
 Delete "$SMPROGRAMS\${LINK}"
 StrCpy $2 0
 ; Generated from the exact payload. Never recursively remove the installation or profile tree.
 !include "${REMOVE}"
 ${If} $2 == 1
  System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'
 ${EndIf}
 Delete "$INSTDIR\Uninstall.exe"
 RMDir "$INSTDIR"
 RMDir "$LOCALAPPDATA\Programs\WillowOnion"
 DeleteRegKey HKCU "${ARP}"
 !insertmacro Release
SectionEnd
