; Unicode per-user installer. Keep the original Inno AppId/data/shortcut identity.
Unicode true
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "WinVer.nsh"
!include "x64.nsh"
!include "FileFunc.nsh"
!include "Sections.nsh"
!ifndef MyAppVersion
 !error "Supply MyAppVersion from Directory.Build.props"
!endif
!ifndef MyAppRelease
 !error "Supply MyAppRelease from Directory.Build.props"
!endif
!ifndef PublishDir
 !error "Supply the checked Windows publish folder"
!endif
!define AppKey "Software\Microsoft\Windows\CurrentVersion\Uninstall\{657DCFD1-3CCB-46E7-9BB1-534F69B57C36}_is1"
!define RunKey "Software\Microsoft\Windows\CurrentVersion\Run"
!define ChromeKey "Software\Google\Chrome\NativeMessagingHosts\com.nasaat.clipdrop.downloads"
Name "ClipDrop ${MyAppRelease} Preview"
OutFile "${OutputFile}"
InstallDir "$LOCALAPPDATA\Programs\ClipDrop"
InstallDirRegKey HKCU "${AppKey}" "InstallLocation"
RequestExecutionLevel user
SetCompressor /SOLID lzma
SetCompressorDictSize 32
SetDatablockOptimize on
CRCCheck force
ManifestDPIAware true
ManifestDPIAwareness PerMonitorV2,PerMonitor,System
VIProductVersion "${MyAppVersion}.0"
VIAddVersionKey /LANG=1033 "ProductName" "ClipDrop"
VIAddVersionKey /LANG=1033 "ProductVersion" "${MyAppVersion}"
VIAddVersionKey /LANG=1033 "FileVersion" "${MyAppVersion}"
VIAddVersionKey /LANG=1033 "FileDescription" "ClipDrop ${MyAppRelease} Preview Setup"
VIAddVersionKey /LANG=1033 "CompanyName" "NasaatR"
VIAddVersionKey /LANG=1033 "LegalCopyright" "Made by Nasaat"
!define MUI_ICON "..\src\ClipDrop.Windows\Assets\ClipDrop.ico"
!define MUI_UNICON "..\src\ClipDrop.Windows\Assets\ClipDrop.ico"
BrandingText "Made by Nasaat"
!define MUI_DIRECTORYPAGE_TEXT_TOP "Choose the ClipDrop program folder. Updates keep the existing folder; clips and settings remain in your separate user-data folder."
!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN "$INSTDIR\ClipDrop.exe"
!define MUI_FINISHPAGE_RUN_PARAMETERS "--show"
!define MUI_FINISHPAGE_RUN_TEXT "Open ClipDrop"
!insertmacro MUI_PAGE_LICENSE "..\LICENSE"
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"
Var SetupMutex
Var PreviousRun

!macro AcquireSetupLock
 System::Call 'kernel32::CreateMutexW(p 0, i 0, w "Local\NasaatR.ClipDrop.Setup") p.r0 ?e'
 Pop $1
 StrCpy $SetupMutex $0
 ${If} $1 == 183
 ${OrIf} $SetupMutex == 0
  IfSilent +2
  MessageBox MB_OK|MB_ICONEXCLAMATION "Another ClipDrop setup is running or the setup lock is unavailable."
  SetErrorLevel 2
  Abort
 ${EndIf}
!macroend

!macro InitSilent
 ${GetParameters} $0
 ClearErrors
 ${GetOptions} $0 "/VERYSILENT" $1
 ${IfNot} ${Errors}
  SetSilent silent
 ${EndIf}
!macroend

; Do not terminate a process with unsaved state. Ask it to quit normally and
; block file replacement until its actual single-instance mutex is released.
!macro CloseClipDrop Prefix
Function ${Prefix}CloseClipDrop
 StrCpy $2 0
 ; Signal the app's quit request without running a file from a user-selected folder.
 System::Call 'kernel32::OpenEventW(i 2, i 0, w "Local\NasaatR.ClipDrop.Quit") p.r0'
 ${If} $0 != 0
  System::Call 'kernel32::SetEvent(p r0)'
  System::Call 'kernel32::CloseHandle(p r0)'
 ${EndIf}
 check_${Prefix}:
 System::Call 'kernel32::OpenMutexW(i 0x100001, i 0, w "Local\NasaatR.ClipDrop") p.r0'
 ${If} $0 == 0
  Return
 ${EndIf}
 System::Call 'kernel32::WaitForSingleObject(p r0, i 0) i.r1'
 ${If} $1 == 0
 ${OrIf} $1 == 128
  System::Call 'kernel32::ReleaseMutex(p r0)'
  System::Call 'kernel32::CloseHandle(p r0)'
  Return
 ${EndIf}
 System::Call 'kernel32::CloseHandle(p r0)'
 IntOp $2 $2 + 1
 ${If} $2 < 40
  Sleep 250
  Goto check_${Prefix}
 ${EndIf}
 IfSilent cancel_${Prefix}
 MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "ClipDrop is still open. Save any pending work and quit ClipDrop from the tray, then choose Retry." IDRETRY retry_${Prefix}
 cancel_${Prefix}:
 SetErrorLevel 2
 Abort "ClipDrop is still running; no application files were replaced."
 retry_${Prefix}:
 StrCpy $2 0
 Goto check_${Prefix}
FunctionEnd
!macroend
!insertmacro CloseClipDrop ""
!insertmacro CloseClipDrop "un."

Function .onVerifyInstDir
 ClearErrors
 GetFullPathName $INSTDIR "$INSTDIR"
 ${If} ${Errors}
  SetErrorLevel 2
  Abort "The program folder path is incomplete."
 ${EndIf}
 StrCpy $0 "$INSTDIR" 2
 ${If} $0 == "\\"
  SetErrorLevel 2
  Abort "Choose a local program folder."
 ${EndIf}
 trim_slash:
 StrLen $1 $INSTDIR
 StrCpy $0 $INSTDIR 1 -1
 ${If} $1 > 3
 ${AndIf} $0 == "\"
  StrCpy $INSTDIR $INSTDIR -1
  Goto trim_slash
 ${EndIf}
 GetFullPathName $0 "$INSTDIR"
 GetFullPathName $1 "$LOCALAPPDATA\NasaatR\ClipDrop"
 ; Reject either tree containing the other. Compare complete components.
 StrCpy $2 "$0\"
 StrCpy $3 "$1\"
 StrLen $4 $3
 StrCpy $5 $2 $4
 StrLen $4 $2
 StrCpy $6 $3 $4
 ${If} $5 == $3
 ${OrIf} $6 == $2
  SetErrorLevel 2
  Abort "Choose a program folder separate from ClipDrop's user data."
 ${EndIf}
 StrLen $1 $0
 ${If} $1 < 4
  SetErrorLevel 2
  Abort "Choose a dedicated program folder."
 ${EndIf}
 ; A corrected choice on the directory page clears a prior validation error.
 SetErrorLevel 0
FunctionEnd

Section "ClipDrop application (required)" Core
 SectionIn RO
 SetShellVarContext current
 SetRegView 64
 Call .onVerifyInstDir
 ; Refuse an accidental downgrade; preserve future program/data versions.
 ClearErrors
 GetDLLVersion "$INSTDIR\ClipDrop.exe" $0 $1
 ${IfNot} ${Errors}
  ${If} $0 > ${NativeVersionMS}
   SetErrorLevel 2
   Abort "A newer ClipDrop is installed. Use that version."
  ${EndIf}
 ${EndIf}
 Call CloseClipDrop
 ; A documented Inno1.x uninstall preserves the separate NasaatR\ClipDrop
 ; data folder. Remove its engine registration before installing the same AppId.
 ReadRegStr $0 HKCU "${AppKey}" "Inno Setup: App Path"
 ReadRegStr $1 HKCU "${AppKey}" "ClipDropInstaller"
 ${If} $0 != ""
 ${AndIf} $1 != "NSIS"
  ; Only use the directory recorded by the old installer.
  StrCpy $2 "$0"
  StrLen $3 $2
  StrCpy $4 $2 1 -1
  ${If} $3 > 3
  ${AndIf} $4 == "\"
   StrCpy $2 $2 -1
  ${EndIf}
  IfFileExists "$2\unins000.exe" legacy_found legacy_missing
  legacy_found:
  ClearErrors
  ExecWait '$\"$2\unins000.exe$\" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART' $0
  ${If} ${Errors}
  ${OrIf} $0 != 0
   SetErrorLevel 2
   Abort "The previous installer could not finish the update. Your user data is kept."
  ${EndIf}
  ; Wait for the old self-delete helper before writing a new unins000.exe.
  StrCpy $1 0
  wait_legacy:
   IfFileExists "$2\unins000.exe" legacy_wait_more
   ReadRegStr $0 HKCU "${AppKey}" "DisplayVersion"
   ${If} $0 == ""
    Goto legacy_done
   ${EndIf}
   legacy_wait_more:
   IntOp $1 $1 + 1
   ${If} $1 > 40
    SetErrorLevel 2
    Abort "Previous uninstall cleanup is still running. Reopen this installer to continue."
   ${EndIf}
   Sleep 250
   Goto wait_legacy
  legacy_missing:
   SetErrorLevel 2
   Abort "The previous uninstaller is missing. Repair or remove that ClipDrop installation before continuing. User data is untouched."
  legacy_done:
 ${EndIf}
 ClearErrors
 SetOutPath "$INSTDIR"
 File /r "${PublishDir}\*"
 WriteUninstaller "$INSTDIR\unins000.exe"
 ${If} ${Errors}
  SetErrorLevel 2
  Abort "The application files could not be installed. Close ClipDrop and retry setup."
 ${EndIf}
 ClearErrors
 CreateDirectory "$SMPROGRAMS\ClipDrop"
 CreateShortcut "$SMPROGRAMS\ClipDrop\ClipDrop.lnk" "$INSTDIR\ClipDrop.exe" "--show"
 WriteRegStr HKCU "${AppKey}" "DisplayName" "ClipDrop ${MyAppRelease} Preview"
 WriteRegStr HKCU "${AppKey}" "DisplayVersion" "${MyAppVersion}"
 WriteRegStr HKCU "${AppKey}" "Publisher" "NasaatR"
 WriteRegStr HKCU "${AppKey}" "URLInfoAbout" "https://github.com/NasaatR/ClipDrop"
 WriteRegStr HKCU "${AppKey}" "InstallLocation" "$INSTDIR"
 ; Keep the previous-directory lookup used by Inno-based releases. This is a
 ; path compatibility value, not a claim that this setup uses the Inno engine.
 WriteRegStr HKCU "${AppKey}" "Inno Setup: App Path" "$INSTDIR"
 WriteRegStr HKCU "${AppKey}" "DisplayIcon" "$INSTDIR\ClipDrop.exe"
 WriteRegStr HKCU "${AppKey}" "UninstallString" '$\"$INSTDIR\unins000.exe$\"'
 WriteRegStr HKCU "${AppKey}" "QuietUninstallString" '$\"$INSTDIR\unins000.exe$\" /S'
 WriteRegStr HKCU "${AppKey}" "ClipDropInstaller" "NSIS"
 WriteRegDWORD HKCU "${AppKey}" "NoModify" 1
 WriteRegDWORD HKCU "${AppKey}" "NoRepair" 1
 WriteRegDWORD HKCU "${AppKey}" "EstimatedSize" ${InstalledSizeKB}
 SetRegView 32
 WriteRegStr HKCU "${ChromeKey}" "" "$INSTDIR\com.nasaat.clipdrop.downloads.json"
 SetRegView 64
 ${If} ${Errors}
  SetErrorLevel 2
  Abort "ClipDrop registration failed. Check folder permissions and run setup again."
 ${EndIf}
SectionEnd

Section /o "Create a desktop shortcut" Desktop
 CreateShortcut "$DESKTOP\ClipDrop.lnk" "$INSTDIR\ClipDrop.exe" "--show"
SectionEnd

Section /o "Start ClipDrop when I sign in" Startup
 WriteRegStr HKCU "${RunKey}" "ClipDrop" '$\"$INSTDIR\ClipDrop.exe$\" --background'
SectionEnd

Function un.onInit
 !insertmacro InitSilent
 !insertmacro AcquireSetupLock
 SetShellVarContext current
 SetRegView 64
 ReadRegStr $0 HKCU "${AppKey}" "InstallLocation"
 ReadRegStr $1 HKCU "${AppKey}" "DisplayVersion"
 ${If} $0 != $INSTDIR
 ${OrIf} $1 != "${MyAppVersion}"
  IfSilent +2
  MessageBox MB_OK|MB_ICONSTOP "Use the currently installed ClipDrop entry in Windows Apps. This uninstaller does not match it."
  SetErrorLevel 2
  Abort
 ${EndIf}
FunctionEnd

Section "Uninstall"
 Call un.CloseClipDrop
 SetRegView 32
 ReadRegStr $0 HKCU "${ChromeKey}" ""
 ${If} $0 == "$INSTDIR\com.nasaat.clipdrop.downloads.json"
  DeleteRegValue HKCU "${ChromeKey}" ""
  DeleteRegKey /ifempty HKCU "${ChromeKey}"
 ${EndIf}
 SetRegView 64
 ReadRegStr $0 HKCU "${RunKey}" "ClipDrop"
 ${If} $0 == '$\"$INSTDIR\ClipDrop.exe$\" --background'
  DeleteRegValue HKCU "${RunKey}" "ClipDrop"
 ${EndIf}
 ; Only exact packaged files are removed. Never recursively delete an install
 ; folder or touch originals, the data folder, clip assets or user-added files.
 !include "${UninstallFiles}"
 Delete "$INSTDIR\unins000.exe"
 Delete "$SMPROGRAMS\ClipDrop\ClipDrop.lnk"
 RMDir "$SMPROGRAMS\ClipDrop"
 Delete "$DESKTOP\ClipDrop.lnk"
 DeleteRegKey HKCU "${AppKey}"
 RMDir "$INSTDIR"
SectionEnd

Function .onInit
 !insertmacro InitSilent
 SetShellVarContext current
 SetRegView 64
 ${IfNot} ${RunningX64}
  IfSilent +2
  MessageBox MB_OK|MB_ICONSTOP "ClipDrop requires 64-bit Windows."
  SetErrorLevel 2
  Abort
 ${EndIf}
 ${IfNot} ${AtLeastWin10}
  IfSilent +2
  MessageBox MB_OK|MB_ICONSTOP "ClipDrop requires Windows 10 or later."
  SetErrorLevel 2
  Abort
 ${EndIf}
 ${IfNot} ${AtLeastBuild} 17763
  IfSilent +2
  MessageBox MB_OK|MB_ICONSTOP "ClipDrop requires Windows 10 version 1809 or later."
  SetErrorLevel 2
  Abort
 ${EndIf}
 !insertmacro AcquireSetupLock
 ReadRegStr $0 HKCU "${AppKey}" "InstallLocation"
 ${If} $0 == ""
  ReadRegStr $0 HKCU "${AppKey}" "Inno Setup: App Path"
 ${EndIf}
 ${If} $0 != ""
  StrCpy $INSTDIR $0
 ${EndIf}
 ReadRegStr $PreviousRun HKCU "${RunKey}" "ClipDrop"
 ${If} $PreviousRun != ""
  !insertmacro SelectSection ${Startup}
 ${EndIf}
 IfFileExists "$DESKTOP\ClipDrop.lnk" 0 +2
  !insertmacro SelectSection ${Desktop}
FunctionEnd
