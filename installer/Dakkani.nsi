; DAKKANI | دكاني — NSIS Windows 10/11 Installer
; NOTE: User data lives in %LOCALAPPDATA%\DAKKANI and is NEVER deleted by install, upgrade, or uninstall.

Unicode true
SetCompressor /SOLID lzma

!include "MUI2.nsh"
!include "x64.nsh"
!include "FileFunc.nsh"
!include "LogicLib.nsh"

!ifndef SOURCE_DIR
  !define SOURCE_DIR "..\publish\win-x64-fd"
!endif
!ifndef OUT_FILE
  !define OUT_FILE "Output\DAKKANI-Setup-1.1.0.exe"
!endif

!define APP_NAME "DAKKANI | دكاني"
!define APP_SHORT "DAKKANI"
!define APP_SHORTCUT "DAKKANI - دكاني"
!define APP_VERSION "1.1.0"
!define APP_PUBLISHER "DAKKANI"
!define APP_EXE "DAKKANI.exe"
!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APP_SHORT}"

Name "${APP_NAME}"
OutFile "${OUT_FILE}"
InstallDir "$PROGRAMFILES64\${APP_SHORT}"
InstallDirRegKey HKLM "${UNINSTALL_KEY}" "InstallLocation"
RequestExecutionLevel admin
BrandingText "DAKKANI | دكاني — تجارتك بين يديك"

; Installer UI
!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN "$INSTDIR\${APP_EXE}"
!define MUI_FINISHPAGE_RUN_TEXT "تشغيل برنامج دكاني الآن"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "Arabic"

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP|MB_OK "هذا البرنامج يتطلب نظام Windows 10 أو Windows 11 بمعمارية 64-bit."
    Abort
  ${EndIf}
FunctionEnd

Function CheckDotNet8Desktop
  ; Check common .NET 8 x64 Desktop Runtime folder
  FindFirst $0 $1 "$PROGRAMFILES64\dotnet\shared\Microsoft.WindowsDesktop.App\8.*"
  ${If} $1 != ""
    FindClose $0
    Return
  ${EndIf}
  FindClose $0

  ; Check 32-bit view / user-level dotnet fallback
  ReadEnvStr $2 "USERPROFILE"
  FindFirst $0 $1 "$2\.dotnet\shared\Microsoft.WindowsDesktop.App\8.*"
  ${If} $1 != ""
    FindClose $0
    Return
  ${EndIf}
  FindClose $0

  MessageBox MB_ICONINFORMATION|MB_YESNO "لم يتم العثور على .NET 8.0 Desktop Runtime (x64) على جهازك.$\r$\nهل تريد فتح صفحة التحميل الرسمية من مايكروسوفت لتثبيته مرة واحدة فقط؟" IDYES open_dotnet IDNO skip_dotnet
  open_dotnet:
    ExecShell "open" "https://dotnet.microsoft.com/en-us/download/dotnet/8.0"
  skip_dotnet:
FunctionEnd

Section "Install" SecMain
  SetShellVarContext all
  SetOutPath "$INSTDIR"

  ; Install all published application files (preserves %LOCALAPPDATA%\DAKKANI completely)
  File /r "${SOURCE_DIR}\*.*"

  ; Create uninstaller
  WriteUninstaller "$INSTDIR\Uninstall.exe"

  ; Shortcuts
  CreateDirectory "$SMPROGRAMS\${APP_SHORT}"
  CreateShortcut "$SMPROGRAMS\${APP_SHORT}\${APP_SHORTCUT}.lnk" "$INSTDIR\${APP_EXE}"
  CreateShortcut "$SMPROGRAMS\${APP_SHORT}\إلغاء تثبيت دكاني.lnk" "$INSTDIR\Uninstall.exe"
  CreateShortcut "$DESKTOP\${APP_SHORTCUT}.lnk" "$INSTDIR\${APP_EXE}"

  ; Add/Remove Programs registration
  WriteRegStr HKLM "${UNINSTALL_KEY}" "DisplayName" "${APP_NAME}"
  WriteRegStr HKLM "${UNINSTALL_KEY}" "DisplayVersion" "${APP_VERSION}"
  WriteRegStr HKLM "${UNINSTALL_KEY}" "Publisher" "${APP_PUBLISHER}"
  WriteRegStr HKLM "${UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${UNINSTALL_KEY}" "DisplayIcon" "$INSTDIR\${APP_EXE}"
  WriteRegStr HKLM "${UNINSTALL_KEY}" "UninstallString" "$INSTDIR\Uninstall.exe"
  WriteRegDWORD HKLM "${UNINSTALL_KEY}" "NoModify" 1
  WriteRegDWORD HKLM "${UNINSTALL_KEY}" "NoRepair" 1

  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  IntFmt $0 "0x%08X" $0
  WriteRegDWORD HKLM "${UNINSTALL_KEY}" "EstimatedSize" "$0"

  !ifndef SKIP_DOTNET_CHECK
    Call CheckDotNet8Desktop
  !endif
SectionEnd

Section "Uninstall"
  SetShellVarContext all

  ; Remove shortcuts and program files ONLY.
  ; NEVER touch %LOCALAPPDATA%\DAKKANI so store databases & backups are preserved!
  Delete "$DESKTOP\${APP_SHORTCUT}.lnk"
  RMDir /r "$SMPROGRAMS\${APP_SHORT}"
  RMDir /r "$INSTDIR"

  DeleteRegKey HKLM "${UNINSTALL_KEY}"
SectionEnd
