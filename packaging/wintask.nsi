; WinTask NSIS installer script (0.1.0)
; Build via scripts/release.ps1 or:
;   makensis /DVERSION=0.1.0 /DPUBLISH_DIR=<stage dir> /DOUT_FILE=<setup.exe> packaging\wintask.nsi
; The installer only copies the single WinTask.exe, docs and an uninstaller; no services or drivers.

Unicode true
!ifndef VERSION
  !define VERSION "0.1.0"
!endif
!ifndef PUBLISH_DIR
  !define PUBLISH_DIR "artifacts\release\wintask-0.1.0-win-x64"
!endif
!ifndef OUT_FILE
  !define OUT_FILE "artifacts\release\WinTask-0.1.0-setup.exe"
!endif
!ifndef ICON_FILE
  !define ICON_FILE "assets\branding\wintask.ico"
!endif

!define APP_NAME "WinTask"
!define APP_PUBLISHER "WinTask contributors"
!define APP_REG_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\WinTask"

VIProductVersion "${VERSION}.0"
VIAddVersionKey /LANG=1033 "ProductName" "${APP_NAME}"
VIAddVersionKey /LANG=1033 "FileDescription" "${APP_NAME} ${VERSION} Setup"
VIAddVersionKey /LANG=1033 "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=1033 "FileVersion" "${VERSION}.0"
VIAddVersionKey /LANG=1033 "CompanyName" "${APP_PUBLISHER}"
VIAddVersionKey /LANG=1033 "LegalCopyright" "MIT License"

Name "${APP_NAME} ${VERSION}"
Caption "${APP_NAME} ${VERSION} Setup"
Icon "${ICON_FILE}"
UninstallIcon "${ICON_FILE}"
OutFile "${OUT_FILE}"
InstallDir "$PROGRAMFILES64\${APP_NAME}"
InstallDirRegKey HKLM "Software\${APP_NAME}" "InstallDir"
RequestExecutionLevel admin
SetCompressor /SOLID lzma
ShowInstDetails show
ShowUninstDetails show

Page directory
Page instfiles
UninstPage uninstConfirm
UninstPage instfiles

Section "Install ${APP_NAME}" SecInstall
  SetRegView 64
  SetShellVarContext all
  SetOutPath "$INSTDIR"
  File "${PUBLISH_DIR}\WinTask.exe"
  File "${PUBLISH_DIR}\README.md"
  File "${PUBLISH_DIR}\LICENSE"
  File "${PUBLISH_DIR}\RELEASE-NOTES.md"
  File "${PUBLISH_DIR}\THIRD-PARTY-NOTICES.md"
  WriteUninstaller "$INSTDIR\Uninstall.exe"

  CreateDirectory "$SMPROGRAMS\${APP_NAME}"
  CreateShortcut "$SMPROGRAMS\${APP_NAME}\${APP_NAME}.lnk" "$INSTDIR\WinTask.exe"
  CreateShortcut "$SMPROGRAMS\${APP_NAME}\Uninstall ${APP_NAME}.lnk" "$INSTDIR\Uninstall.exe"

  WriteRegStr HKLM "Software\${APP_NAME}" "InstallDir" "$INSTDIR"
  WriteRegStr HKLM "${APP_REG_KEY}" "DisplayName" "${APP_NAME}"
  WriteRegStr HKLM "${APP_REG_KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKLM "${APP_REG_KEY}" "Publisher" "${APP_PUBLISHER}"
  WriteRegStr HKLM "${APP_REG_KEY}" "DisplayIcon" "$INSTDIR\WinTask.exe"
  WriteRegStr HKLM "${APP_REG_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${APP_REG_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKLM "${APP_REG_KEY}" "NoModify" 1
  WriteRegDWORD HKLM "${APP_REG_KEY}" "NoRepair" 1
  WriteUninstaller "$INSTDIR\Uninstall.exe"
SectionEnd

Section "Uninstall"
  SetRegView 64
  SetShellVarContext all
  Delete "$INSTDIR\WinTask.exe"
  Delete "$INSTDIR\README.md"
  Delete "$INSTDIR\LICENSE"
  Delete "$INSTDIR\RELEASE-NOTES.md"
  Delete "$INSTDIR\THIRD-PARTY-NOTICES.md"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"

  Delete "$SMPROGRAMS\${APP_NAME}\${APP_NAME}.lnk"
  Delete "$SMPROGRAMS\${APP_NAME}\Uninstall ${APP_NAME}.lnk"
  RMDir "$SMPROGRAMS\${APP_NAME}"

  DeleteRegKey HKLM "${APP_REG_KEY}"
  DeleteRegKey HKLM "Software\${APP_NAME}"
SectionEnd
