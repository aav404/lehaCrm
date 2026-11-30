Unicode true
!include "MUI2.nsh"
!include "x64.nsh"

!define ProductName "Реестр счетов"
!define AppExe "РеестрСчетов.exe"
!define UninstallKey "Software\Microsoft\Windows\CurrentVersion\Uninstall\LehaCrm"

Name "${ProductName}"
OutFile "${AppOutput}"
InstallDir "$LOCALAPPDATA\LehaCrm"
InstallDirRegKey HKCU "${UninstallKey}" "InstallLocation"
RequestExecutionLevel user
SetCompressor lzma
Icon "..\PaymentRegistry\Assets\Registry.ico"
UninstallIcon "..\PaymentRegistry\Assets\Registry.ico"
VIProductVersion "${AppVersion}.0"
VIAddVersionKey /LANG=1049 "ProductName" "${ProductName}"
VIAddVersionKey /LANG=1049 "FileDescription" "Установщик реестра счетов"
VIAddVersionKey /LANG=1049 "FileVersion" "${AppVersion}"
VIAddVersionKey /LANG=1049 "ProductVersion" "${AppVersion}"

!define MUI_FINISHPAGE_RUN "$INSTDIR\${AppExe}"
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "Russian"

Function .onInit
    ${IfNot} ${RunningX64}
        MessageBox MB_OK|MB_ICONSTOP "Для установки нужна 64-разрядная Windows."
        Abort
    ${EndIf}
FunctionEnd

Section
    SetShellVarContext current
    SetOutPath "$INSTDIR"
    File /r "${AppFiles}\*"
    WriteUninstaller "$INSTDIR\Uninstall.exe"
    CreateShortcut "$SMPROGRAMS\${ProductName}.lnk" "$INSTDIR\${AppExe}"

    WriteRegStr HKCU "${UninstallKey}" "DisplayName" "${ProductName}"
    WriteRegStr HKCU "${UninstallKey}" "DisplayVersion" "${AppVersion}"
    WriteRegStr HKCU "${UninstallKey}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKCU "${UninstallKey}" "DisplayIcon" "$INSTDIR\${AppExe}"
    WriteRegStr HKCU "${UninstallKey}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
    WriteRegDWORD HKCU "${UninstallKey}" "NoModify" 1
    WriteRegDWORD HKCU "${UninstallKey}" "NoRepair" 1
SectionEnd

Section "Uninstall"
    SetShellVarContext current
    !include "${AppCleanup}"
    Delete "$SMPROGRAMS\${ProductName}.lnk"
    DeleteRegKey HKCU "${UninstallKey}"
    Delete "$INSTDIR\Uninstall.exe"
    RMDir "$INSTDIR"
SectionEnd
