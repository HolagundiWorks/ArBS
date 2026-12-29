; Per-user installer. Build the app into installer\app first (see README).
Unicode true
!include "MUI2.nsh"
!define VERSION "0.7.1"
!define UNINST "Software\Microsoft\Windows\CurrentVersion\Uninstall\ArBS"

Name "Architect's Billing Solution"
OutFile "ArBS-Setup-${VERSION}.exe"
InstallDir "$LOCALAPPDATA\Programs\ArBS"
InstallDirRegKey HKCU "${UNINST}" "InstallLocation"
RequestExecutionLevel user
SetCompressor /SOLID lzma

!define MUI_ICON "..\src\ArBS.App\Brand\arbs.ico"
!define MUI_UNICON "..\src\ArBS.App\Brand\arbs.ico"
!define MUI_FINISHPAGE_RUN "$INSTDIR\ArBS.exe"
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "Architect's Billing Solution"
VIAddVersionKey "CompanyName" "Holagundi Works"
VIAddVersionKey "FileDescription" "ArBS setup"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "Holagundi Works"

Section
  SetOutPath "$INSTDIR"
  File /r "app\*.*"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateShortcut "$SMPROGRAMS\Architect's Billing Solution.lnk" "$INSTDIR\ArBS.exe"
  CreateShortcut "$DESKTOP\ArBS.lnk" "$INSTDIR\ArBS.exe"
  WriteRegStr HKCU "${UNINST}" "DisplayName" "Architect's Billing Solution"
  WriteRegStr HKCU "${UNINST}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINST}" "Publisher" "Holagundi Works"
  WriteRegStr HKCU "${UNINST}" "DisplayIcon" "$INSTDIR\ArBS.exe"
  WriteRegStr HKCU "${UNINST}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINST}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKCU "${UNINST}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINST}" "NoRepair" 1
SectionEnd

; Company files are in Documents and are never touched. Only the files installed are removed.
Section "Uninstall"
  ; The sign-in entry is removed only if it starts this installation.
  ReadRegStr $0 HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "ArBS"
  StrCmp $0 '"$INSTDIR\ArBS.exe" --tray' 0 +2
    DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "ArBS"
  !include "files-to-remove.nsh"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  Delete "$SMPROGRAMS\Architect's Billing Solution.lnk"
  Delete "$DESKTOP\ArBS.lnk"
  DeleteRegKey HKCU "${UNINST}"
SectionEnd
