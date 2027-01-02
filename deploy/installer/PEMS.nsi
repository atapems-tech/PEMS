; The installer of PEMS: pages in Persian and English, and the files of the program. Everything that is more than asking and copying is done by the program
; itself (PEMS.Web.exe check, install, repair, remove), which is tested with the rest of the code. Made by Build-Installer.ps1, which gives the values:
;   VERSION (1.2.3), FILEVERSION (1.2.3.0), PROGRAM (the folder of the finished program), OUTFILE, SIGNED (1 when the list of files is signed),
;   AGREEMENTS (the folder with the agreement in both languages as UTF-16, which an installer reads with every letter)
; Silent: PEMS-Setup-1.2.3.exe /S /ANSWERS=C:\answers.env [/INSTANCE=PEMS] [/D=D:\PEMS]     /D comes last and has no quotes
; Without /INSTANCE a server that has installations is asked which one is meant, or how the next one is called
Unicode true
ManifestDPIAware true
RequestExecutionLevel admin
SetCompressor /SOLID lzma

!include "MUI2.nsh"
!include "nsDialogs.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"
!include "WordFunc.nsh"
!include "TextFunc.nsh"
!include "x64.nsh"

Name "PEMS ${VERSION}"
OutFile "${OUTFILE}"
InstallDir "$PROGRAMFILES64\PEMS"
BrandingText "PEMS ${VERSION}"
ShowInstDetails show
ShowUninstDetails show
VIProductVersion "${FILEVERSION}"
VIAddVersionKey /LANG=0 "ProductName" "PEMS"
VIAddVersionKey /LANG=0 "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=0 "FileVersion" "${FILEVERSION}"
VIAddVersionKey /LANG=0 "FileDescription" "PEMS Setup"

!define UNINSTALL "Software\Microsoft\Windows\CurrentVersion\Uninstall"

Var Instance
Var Kind            ; install or repair
Var Asks            ; yes when the page of the installations is shown
Var Test            ; checked for an installation that is for tests only
Var Proposed        ; the name the port and the database were proposed for
Var Unpacked
Var Read            ; yes when the agreement was shown to its end
Var Accepted        ; the tick below it
Var Given           ; the answers file of a silent installation
Var Answers
Var DataFolder
Var Address
Var Port
Var OwnCertificate
Var CertificateFile
Var CertificatePassword
Var Firewall
Var DatabaseServer
Var DatabaseName
Var SqlAccount
Var DatabaseUser
Var DatabasePassword
Var Said
Var C1              ; the fields of the page that is open
Var C2
Var C3
Var C4
Var C5
Var C6
Var C7

; ---------- pages
!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TEXT "$(WelcomeText)"
!insertmacro MUI_PAGE_WELCOME

Page custom ChoicePage ChoiceLeave

Page custom AgreementPage AgreementLeave

!define MUI_PAGE_CUSTOMFUNCTION_PRE SkipInRepair
!define MUI_PAGE_HEADER_TEXT "$(ProgramFolderTitle)"
!define MUI_PAGE_HEADER_SUBTEXT "$(ProgramFolderText)"
!define MUI_DIRECTORYPAGE_TEXT_TOP "$(ProgramFolderText)"
!insertmacro MUI_PAGE_DIRECTORY

!define MUI_PAGE_CUSTOMFUNCTION_PRE SkipInRepair
!define MUI_PAGE_HEADER_TEXT "$(DataFolderTitle)"
!define MUI_PAGE_HEADER_SUBTEXT "$(DataFolderText)"
!define MUI_DIRECTORYPAGE_TEXT_TOP "$(DataFolderText)"
!define MUI_DIRECTORYPAGE_VARIABLE $DataFolder
!insertmacro MUI_PAGE_DIRECTORY

Page custom DatabasePage DatabaseLeave
Page custom NetworkPage NetworkLeave
!define MUI_PAGE_CUSTOMFUNCTION_SHOW WorkShown
!insertmacro MUI_PAGE_INSTFILES
Page custom EndPage EndLeave

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "Farsi"
!insertmacro MUI_RESERVEFILE_LANGDLL
!include "texts.nsh"

; ---------- helpers
; Each call names the language of the pages; what the program says then comes as UTF-16, which nsExec reads with every letter
!define SPOKEN "--language=$(LanguageCode)"

; Runs the program from the unpacked files; then its exit code is on the stack, and below it what it said (at most 1024 letters)
!macro Ask ARGUMENTS
  nsExec::ExecToStack '"$PLUGINSDIR\program\PEMS.Web.exe" ${ARGUMENTS}'
!macroend

; A text of many lines that are broken at the edge; it is $C1
!macro TextBox HEIGHT
  nsDialogs::CreateControl EDIT ${DEFAULT_STYLES}|${WS_TABSTOP}|${WS_VSCROLL}|${ES_MULTILINE}|${ES_READONLY}|${ES_AUTOVSCROLL} ${__NSD_Text_EXSTYLE} 0 0 100% ${HEIGHT} ""
  Pop $C1
!macroend
!define TEXTBOX "!insertmacro TextBox"

; Puts the rest of the open file $R0, which is UTF-16, into $C1 and shows its beginning; a whole text is longer than a variable
Function ShowFile
  ${Do}
    ClearErrors
    FileReadUTF16LE $R0 $0
    ${If} ${Errors}
      ${ExitDo}
    ${EndIf}
    SendMessage $C1 ${EM_REPLACESEL} 0 "STR:$0"
  ${Loop}
  FileClose $R0
  SendMessage $C1 ${EM_SETSEL} 0 0
  SendMessage $C1 ${EM_SCROLLCARET} 0 0
FunctionEnd

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP|MB_OK "PEMS needs a 64-bit Windows." /SD IDOK
    SetErrorLevel 2
    Quit
  ${EndIf}
  SetRegView 64
  SetShellVarContext all
  InitPluginsDir
  StrCpy $Answers "$PLUGINSDIR\answers.env"
  StrCpy $Accepted ${BST_UNCHECKED}

  ${GetParameters} $R0
  ClearErrors
  ${GetOptions} $R0 "/INSTANCE=" $Instance
  ${If} ${Errors}
    StrCpy $Instance "PEMS"
    StrCpy $C2 ""
    Call EachInstallation
    ${If} $R9 > 0
      StrCpy $Asks "yes"
    ${EndIf}
  ${EndIf}
  ${GetOptions} $R0 "/ANSWERS=" $Given
  StrCpy $Test ${BST_UNCHECKED}

  StrCpy $Kind "install"
  ReadRegStr $R1 HKLM "${UNINSTALL}\$Instance" "InstallLocation"
  ${If} $R1 != ""
    StrCpy $Kind "repair"
    StrCpy $INSTDIR $R1
  ${ElseIf} $INSTDIR == "$PROGRAMFILES64\PEMS"   ; no /D was given
    StrCpy $INSTDIR "$PROGRAMFILES64\$Instance"
  ${EndIf}
  ${If} ${Silent}
    ${If} $Kind == "install"
    ${AndIf} $Given == ""
      SetErrorLevel 2
      Quit
    ${EndIf}
  ${Else}
    !insertmacro MUI_LANGDLL_DISPLAY
  ${EndIf}

  StrCpy $DataFolder "$APPDATA\$Instance"
  StrCpy $Port "443"
  ReadEnvStr $R0 COMPUTERNAME
  StrCpy $Address "https://$R0"
  StrCpy $OwnCertificate ${BST_UNCHECKED}
  StrCpy $Firewall ${BST_CHECKED}
  StrCpy $SqlAccount ${BST_UNCHECKED}
  StrCpy $DatabaseName "PEMSDB"
  ; the first SQL Server of this machine, when there is one
  StrCpy $DatabaseServer "."
  EnumRegValue $R0 HKLM "SOFTWARE\Microsoft\Microsoft SQL Server\Instance Names\SQL" 0
  ${If} $R0 != ""
  ${AndIf} $R0 != "MSSQLSERVER"
    StrCpy $DatabaseServer ".\$R0"
  ${EndIf}
FunctionEnd

; The names of the installations of this server: $R9 says how many, and each goes into the list $C2 when there is one
Function EachInstallation
  StrCpy $R8 0
  StrCpy $R9 0
  ${Do}
    EnumRegKey $R7 HKLM "${UNINSTALL}" $R8
    ${If} $R7 == ""
      ${ExitDo}
    ${EndIf}
    IntOp $R8 $R8 + 1
    ReadRegStr $R6 HKLM "${UNINSTALL}\$R7" "DisplayName"
    StrCpy $R6 $R6 6
    ReadRegStr $R5 HKLM "${UNINSTALL}\$R7" "InstallLocation"
    ${If} $R6 == "PEMS ("
    ${AndIf} $R5 != ""
      IntOp $R9 $R9 + 1
      ${If} $C2 != ""
        ${NSD_CB_AddString} $C2 "$R7"
      ${EndIf}
    ${EndIf}
  ${Loop}
FunctionEnd

; ---------- which installation
Function ChoicePage
  ${If} $Asks != "yes"
    Abort
  ${EndIf}
  !insertmacro MUI_HEADER_TEXT "$(ChoiceTitle)" "$(ChoiceText)"
  nsDialogs::Create 1018
  Pop $0
  nsDialogs::SetRTL $(^RTL)
  ${NSD_CreateRadioButton} 0 0 100% 12u "$(RepairChoice)"
  Pop $C1
  ${NSD_CreateDropList} 6% 15u 60% 60u ""
  Pop $C2
  Call EachInstallation
  SendMessage $C2 ${CB_SETCURSEL} 0 0
  ${NSD_CreateLabel} 6% 31u 94% 20u "$(UpdateNote)"
  Pop $0
  ${NSD_CreateRadioButton} 0 56u 100% 12u "$(NewChoice)"
  Pop $C3
  ${NSD_CreateLabel} 6% 73u 24% 12u "$(NameLabel)"
  Pop $0
  ${NSD_CreateText} 32% 71u 34% 12u "PEMS-Test"
  Pop $C4
  ${NSD_CreateCheckBox} 6% 88u 94% 12u "$(TestChoice)"
  Pop $C5
  ${NSD_Check} $C5
  ${If} $Kind == "repair"
    ${NSD_Check} $C1
  ${Else}
    ${NSD_Check} $C3
    ${NSD_SetText} $C4 $Instance
    ${NSD_SetState} $C5 $Test
  ${EndIf}
  nsDialogs::Show
FunctionEnd

Function ChoiceLeave
  ${NSD_GetState} $C1 $0
  ${If} $0 == ${BST_CHECKED}
    ${NSD_GetText} $C2 $Instance
    ReadRegStr $R2 HKLM "${UNINSTALL}\$Instance" "DisplayVersion"
    ${If} $R2 != "${VERSION}"
      MessageBox MB_ICONINFORMATION|MB_OK "$(OtherVersion) $R2"
      Abort
    ${EndIf}
    StrCpy $Kind "repair"
    ReadRegStr $INSTDIR HKLM "${UNINSTALL}\$Instance" "InstallLocation"
  ${Else}
    ${NSD_GetText} $C4 $R1
    ReadRegStr $R2 HKLM "${UNINSTALL}\$R1" "InstallLocation"
    ${If} $R1 == ""
    ${OrIf} $R2 != ""
      MessageBox MB_ICONEXCLAMATION|MB_OK "$(NameTaken)"
      Abort
    ${EndIf}
    ${If} $Kind == "repair"
    ${OrIf} $Instance != $R1   ; the folders follow the name, and stay when somebody only went back
      StrCpy $INSTDIR "$PROGRAMFILES64\$R1"
      StrCpy $DataFolder "$APPDATA\$R1"
    ${EndIf}
    StrCpy $Kind "install"
    StrCpy $Instance $R1
    ${NSD_GetState} $C5 $Test
  ${EndIf}
FunctionEnd

; ---------- the agreement, only at a first installation: to its end, then the tick, then Next
Function AgreementPage
  Call SkipInRepair
  !insertmacro MUI_HEADER_TEXT "$(AgreementTitle)" "$(AgreementText)"
  nsDialogs::Create 1018
  Pop $0
  nsDialogs::SetRTL $(^RTL)
  ${TEXTBOX} 110u
  File "/oname=$PLUGINSDIR\agreement.en.txt" "${AGREEMENTS}\agreement.en.txt"
  File "/oname=$PLUGINSDIR\agreement.fa.txt" "${AGREEMENTS}\agreement.fa.txt"
  FileOpen $R0 "$PLUGINSDIR\agreement.$(LanguageCode).txt" r
  Call ShowFile
  ${NSD_CreateCheckBox} 0 114u 100% 12u "$(AgreementAccept)"
  Pop $C2
  ${NSD_SetState} $C2 $Accepted
  ${NSD_OnClick} $C2 AgreementTick
  ${NSD_CreateLabel} 0 128u 100% 11u "$(AgreementHint)"
  Pop $C3
  ${If} $Read == "yes"
    ShowWindow $C3 ${SW_HIDE}
  ${Else}
    EnableWindow $C2 0
    ${NSD_CreateTimer} AgreementScrolled 200
  ${EndIf}
  Call AgreementNext
  nsDialogs::Show
FunctionEnd

; Mouse, keyboard and bar all move the bar, so its place says whether the end was seen; a text that fits as a whole was seen
Function AgreementScrolled
  System::Call '*(i 28, i 7, i, i, i, i, i) p .r1'   ; SCROLLINFO with range, page and place
  System::Call 'user32::GetScrollInfo(p $C1, i 1, p r1)'
  System::Call '*$1(i, i, i, i .r2, i .r3, i .r4, i)'
  System::Free $1
  IntOp $4 $4 + $3
  ${If} $4 > $2
  ${OrIf} $2 == 0
    ${NSD_KillTimer} AgreementScrolled
    StrCpy $Read "yes"
    EnableWindow $C2 1
    ShowWindow $C3 ${SW_HIDE}
  ${EndIf}
FunctionEnd

Function AgreementTick
  Pop $0
  ${NSD_GetState} $C2 $Accepted
  Call AgreementNext
FunctionEnd

Function AgreementNext
  GetDlgItem $0 $HWNDPARENT 1
  EnableWindow $0 0
  ${If} $Accepted == ${BST_CHECKED}
    EnableWindow $0 1
  ${EndIf}
FunctionEnd

Function AgreementLeave
  ${If} $Accepted != ${BST_CHECKED}
    Abort
  ${EndIf}
  Call Propose
FunctionEnd

; The port and the database that go with the name, from the program; what was changed on the pages stays as long as the name does
Function Propose
  Call Unpack
  ${If} $Proposed == $Instance
    Return
  ${EndIf}
  FileOpen $R0 "$Answers" w
  FileWriteUTF16LE /BOM $R0 "Install__Instance=$Instance$\r$\n"
  FileClose $R0
  !insertmacro Ask 'propose --answers "$Answers"'
  Pop $R1
  Pop $Said
  Delete "$Answers"
  ${If} $R1 != 0
    MessageBox MB_ICONEXCLAMATION|MB_OK "$Said"
    Abort
  ${EndIf}
  ${WordFind} "$Said" " " "+1" $Port
  ${WordFind} "$Said" " " "+2" $DatabaseName
  ReadEnvStr $R0 COMPUTERNAME
  StrCpy $Address "https://$R0"
  ${If} $Port != 443
    StrCpy $Address "$Address:$Port"
  ${EndIf}
  StrCpy $Proposed $Instance
FunctionEnd

Function SkipInRepair
  ${If} $Kind == "repair"
    Abort
  ${EndIf}
FunctionEnd

; The files are needed before the questions, because the program itself tests the answers
Function Unpack
  ${If} $Unpacked == "yes"
    Return
  ${EndIf}
  ${IfNot} ${Silent}
    Banner::show /set 76 "$(Wait)" "$(Unpacking)"
  ${EndIf}
  SetOutPath "$PLUGINSDIR\program"
  File /r "${PROGRAM}\*.*"
  SetOutPath "$PLUGINSDIR"
  StrCpy $Unpacked "yes"
  ${IfNot} ${Silent}
    Banner::destroy
  ${EndIf}
FunctionEnd

; UTF-16 with its mark, which the program reads, so that every letter of a path or a password arrives
Function WriteAnswers
  FileOpen $R0 "$Answers" w
  FileWriteUTF16LE /BOM $R0 "Install__Instance=$Instance$\r$\n"
  ${If} $Accepted == ${BST_CHECKED}
    FileWriteUTF16LE $R0 "Install__Agreement=accepted$\r$\n"
  ${EndIf}
  ${If} $Test == ${BST_CHECKED}
    FileWriteUTF16LE $R0 "Install__Test=yes$\r$\n"
  ${EndIf}
  FileWriteUTF16LE $R0 "Install__ProgramFolder=$INSTDIR$\r$\n"
  FileWriteUTF16LE $R0 "Data__Directory=$DataFolder$\r$\n"
  FileWriteUTF16LE $R0 "Install__Address=$Address$\r$\n"
  FileWriteUTF16LE $R0 "Install__Port=$Port$\r$\n"
  ${If} $OwnCertificate == ${BST_CHECKED}
    FileWriteUTF16LE $R0 "Install__Certificate=own$\r$\n"
    FileWriteUTF16LE $R0 "Install__CertificateFile=$CertificateFile$\r$\n"
    FileWriteUTF16LE $R0 "Install__CertificatePassword=$CertificatePassword$\r$\n"
  ${EndIf}
  ${If} $Firewall == ${BST_CHECKED}
    FileWriteUTF16LE $R0 "Install__Firewall=yes$\r$\n"
  ${EndIf}
  FileWriteUTF16LE $R0 "Install__DatabaseServer=$DatabaseServer$\r$\n"
  FileWriteUTF16LE $R0 "Install__DatabaseName=$DatabaseName$\r$\n"
  ${If} $SqlAccount == ${BST_CHECKED}
    FileWriteUTF16LE $R0 "Install__DatabaseUser=$DatabaseUser$\r$\n"
    FileWriteUTF16LE $R0 "Install__DatabasePassword=$DatabasePassword$\r$\n"
  ${EndIf}
  FileClose $R0
FunctionEnd

; ---------- the database
Function DatabasePage
  Call SkipInRepair
  !insertmacro MUI_HEADER_TEXT "$(DatabaseTitle)" "$(DatabaseText)"
  nsDialogs::Create 1018
  Pop $0
  nsDialogs::SetRTL $(^RTL)
  ${NSD_CreateLabel} 0 2u 30% 12u "$(DatabaseServerLabel)"
  Pop $0
  ${NSD_CreateText} 32% 0 68% 12u "$DatabaseServer"
  Pop $C1
  ${NSD_CreateLabel} 0 18u 30% 12u "$(DatabaseNameLabel)"
  Pop $0
  ${NSD_CreateText} 32% 16u 68% 12u "$DatabaseName"
  Pop $C2
  ${NSD_CreateRadioButton} 0 34u 100% 12u "$(WindowsSignIn)"
  Pop $C3
  ${NSD_CreateRadioButton} 0 48u 100% 12u "$(SqlSignIn)"
  Pop $C4
  ${NSD_CreateLabel} 0 66u 30% 12u "$(UserLabel)"
  Pop $0
  ${NSD_CreateText} 32% 64u 68% 12u "$DatabaseUser"
  Pop $C5
  ${NSD_CreateLabel} 0 82u 30% 12u "$(PasswordLabel)"
  Pop $0
  ${NSD_CreatePassword} 32% 80u 68% 12u "$DatabasePassword"
  Pop $C6
  ${NSD_CreateButton} 32% 100u 30% 15u "$(TestButton)"
  Pop $C7
  ${NSD_OnClick} $C3 DatabaseSignIn
  ${NSD_OnClick} $C4 DatabaseSignIn
  ${NSD_OnClick} $C7 DatabaseTest
  ${If} $SqlAccount == ${BST_CHECKED}
    ${NSD_Check} $C4
  ${Else}
    ${NSD_Check} $C3
  ${EndIf}
  Call DatabaseShow
  nsDialogs::Show
FunctionEnd

Function DatabaseSignIn
  Pop $0
  Call DatabaseShow
FunctionEnd

Function DatabaseShow
  ${NSD_GetState} $C4 $SqlAccount
  ${If} $SqlAccount == ${BST_CHECKED}
    EnableWindow $C5 1
    EnableWindow $C6 1
  ${Else}
    EnableWindow $C5 0
    EnableWindow $C6 0
  ${EndIf}
FunctionEnd

Function DatabaseLeave
  ${NSD_GetText} $C1 $DatabaseServer
  ${NSD_GetText} $C2 $DatabaseName
  ${NSD_GetState} $C4 $SqlAccount
  ${NSD_GetText} $C5 $DatabaseUser
  ${NSD_GetText} $C6 $DatabasePassword
FunctionEnd

Function DatabaseTest
  Pop $0
  Call DatabaseLeave
  Call WriteAnswers
  !insertmacro Ask 'check --only=database "$Answers"'
  Pop $R1
  Pop $Said
  Delete "$Answers"
  ${If} $R1 == 0
    MessageBox MB_ICONINFORMATION|MB_OK "$(DatabaseGood)$\r$\n$\r$\n$Said"
  ${Else}
    MessageBox MB_ICONEXCLAMATION|MB_OK "$(DatabaseBad)$\r$\n$\r$\n$Said"
  ${EndIf}
FunctionEnd

; ---------- the address and the certificate
Function NetworkPage
  Call SkipInRepair
  !insertmacro MUI_HEADER_TEXT "$(NetworkTitle)" "$(NetworkText)"
  nsDialogs::Create 1018
  Pop $0
  nsDialogs::SetRTL $(^RTL)
  ${NSD_CreateLabel} 0 2u 30% 12u "$(AddressLabel)"
  Pop $0
  ${NSD_CreateText} 32% 0 68% 12u "$Address"
  Pop $C1
  ${NSD_CreateLabel} 0 18u 30% 12u "$(PortLabel)"
  Pop $0
  ${NSD_CreateNumber} 32% 16u 20% 12u "$Port"
  Pop $C2
  ${NSD_CreateRadioButton} 0 34u 100% 12u "$(MadeCertificate)"
  Pop $C3
  ${NSD_CreateRadioButton} 0 48u 100% 12u "$(OwnCertificateLabel)"
  Pop $C4
  ${NSD_CreateFileRequest} 0 64u 80% 12u "$CertificateFile"
  Pop $C5
  ${NSD_CreateBrowseButton} 82% 63u 18% 14u "..."
  Pop $0
  ${NSD_OnClick} $0 CertificateBrowse
  ${NSD_CreateLabel} 0 82u 30% 12u "$(CertificatePasswordLabel)"
  Pop $0
  ${NSD_CreatePassword} 32% 80u 68% 12u "$CertificatePassword"
  Pop $C6
  ${NSD_CreateCheckBox} 0 100u 100% 12u "$(FirewallLabel)"
  Pop $C7
  ${NSD_SetState} $C7 $Firewall
  ${If} $OwnCertificate == ${BST_CHECKED}
    ${NSD_Check} $C4
  ${Else}
    ${NSD_Check} $C3
  ${EndIf}
  nsDialogs::Show
FunctionEnd

Function CertificateBrowse
  Pop $0
  nsDialogs::SelectFileDialog open "$CertificateFile" "*.pfx;*.p12|*.pfx;*.p12"
  Pop $R0
  ${If} $R0 != ""
    ${NSD_SetText} $C5 $R0
    ${NSD_Check} $C4
    ${NSD_Uncheck} $C3
  ${EndIf}
FunctionEnd

; All checks of the server with all answers; nothing is changed while one of them stops
Function NetworkLeave
  ${NSD_GetText} $C1 $Address
  ${NSD_GetText} $C2 $Port
  ${NSD_GetState} $C4 $OwnCertificate
  ${NSD_GetText} $C5 $CertificateFile
  ${NSD_GetText} $C6 $CertificatePassword
  ${NSD_GetState} $C7 $Firewall
  Call WriteAnswers
  Banner::show /set 76 "$(Wait)" "$(Checking)"
  !insertmacro Ask 'check --problems ${SPOKEN} "$Answers"'
  Pop $R1
  Pop $Said
  Delete "$Answers"
  Banner::destroy
  ${If} $R1 != 0
    MessageBox MB_ICONEXCLAMATION|MB_OK "$(ChecksBad)$\r$\n$\r$\n$Said"
    Abort
  ${EndIf}
FunctionEnd

; ---------- the work
Section
  Call Unpack
  ${If} $Kind == "repair"
    StrCpy $Answers "$INSTDIR\installation.env"
  ${ElseIf} $Given != ""
    ; the folder and the name of this call win over the lines of the file
    CopyFiles /SILENT "$Given" "$Answers"
    FileOpen $R0 "$Answers" a
    FileSeek $R0 0 END
    FileWrite $R0 "$\r$\nInstall__Instance=$Instance$\r$\nInstall__ProgramFolder=$INSTDIR$\r$\n"
    FileClose $R0
  ${Else}
    Call WriteAnswers
  ${EndIf}

  ; its lines, "Step 2 of 9: ...", come into the list at once; the report is for the last page
  DetailPrint "$(Working)"
  nsExec::ExecToLog '"$PLUGINSDIR\program\PEMS.Web.exe" $Kind --answers "$Answers" ${SPOKEN} "--page=$PLUGINSDIR\report.txt"'
  Pop $R1
  SetAutoClose true
  ${If} $Kind == "install"
    Delete "$Answers"
  ${EndIf}
  ${If} $R1 != 0
    SetErrorLevel 1
    Return   ; the last page says why
  ${EndIf}

  WriteUninstaller "$INSTDIR\uninstall.exe"
  WriteRegStr HKLM "${UNINSTALL}\$Instance" "DisplayName" "PEMS ($Instance)"
  WriteRegStr HKLM "${UNINSTALL}\$Instance" "DisplayVersion" "${VERSION}"
  WriteRegStr HKLM "${UNINSTALL}\$Instance" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${UNINSTALL}\$Instance" "UninstallString" '"$INSTDIR\uninstall.exe" /INSTANCE=$Instance'
  WriteRegStr HKLM "${UNINSTALL}\$Instance" "QuietUninstallString" '"$INSTDIR\uninstall.exe" /S /INSTANCE=$Instance'
  WriteRegDWORD HKLM "${UNINSTALL}\$Instance" "NoModify" 1
  WriteRegDWORD HKLM "${UNINSTALL}\$Instance" "NoRepair" 1
SectionEnd

; Nobody knows how long the program needs, so the bar moves for as long as it works
Function WorkShown
  FindWindow $0 "#32770" "" $HWNDPARENT
  GetDlgItem $0 $0 1004
  ${NSD_AddStyle} $0 0x08         ; PBS_MARQUEE
  SendMessage $0 0x40A 1 40       ; PBM_SETMARQUEE
FunctionEnd

; ---------- the end: the report of the program, after an installation also the licence key to send to the supplier; a program that checks no licence has a
; setup code in its place, which only this page and a file of the server show
Function EndPage
  StrCpy $Address ""
  StrCpy $Said ""
  ClearErrors
  FileOpen $R0 "$PLUGINSDIR\report.txt" r
  ${IfNot} ${Errors}
    FileReadUTF16LE $R0 $Address
    ${TrimNewLines} "$Address" $Address
  ${EndIf}
  ${If} $Address == ""
    !insertmacro MUI_HEADER_TEXT "$(StoppedTitle)" "$(StoppedText)"
  ${Else}
    !insertmacro MUI_HEADER_TEXT "$(ReadyTitle)" "$Address"
    ${If} $Kind == "install"
      StrCpy $Said "$(KeyText)"
      ClearErrors
      FileOpen $R1 "$DataFolder\secrets\licence-key.txt" r
      ${If} ${Errors}
        StrCpy $Said "$(CodeText)"
        ClearErrors
        FileOpen $R1 "$DataFolder\secrets\setup-code.txt" r
      ${EndIf}
      ${If} ${Errors}
        StrCpy $Said ""
      ${EndIf}
    ${EndIf}
  ${EndIf}
  nsDialogs::Create 1018
  Pop $0
  nsDialogs::SetRTL $(^RTL)
  StrCpy $0 118u
  ${If} $Said != ""
    StrCpy $0 72u
  ${EndIf}
  ${TEXTBOX} $0
  ${If} $R0 == ""
    ${NSD_SetText} $C1 "$(Failed)"
  ${Else}
    Call ShowFile
  ${EndIf}
  ${If} $Said != ""
    ${NSD_CreateLabel} 0 76u 100% 26u "$Said"
    Pop $0
    ${NSD_CreateText} 0 104u 76% 13u ""
    Pop $C3
    SendMessage $C3 ${EM_LIMITTEXT} 0 0
    ${Do}
      ClearErrors
      FileRead $R1 $0
      ${If} ${Errors}
        ${ExitDo}
      ${EndIf}
      ${TrimNewLines} "$0" $0
      SendMessage $C3 ${EM_REPLACESEL} 0 "STR:$0"   ; a key is longer than a variable
    ${Loop}
    FileClose $R1
    SendMessage $C3 ${EM_SETREADONLY} 1 0
    ${NSD_CreateButton} 78% 103u 22% 15u "$(CopyButton)"
    Pop $0
    ${NSD_OnClick} $0 CopyKey
  ${EndIf}
  StrCpy $C2 ""
  ${If} $Address != ""
    ${NSD_CreateCheckBox} 0 124u 100% 12u "$(OpenPage)"
    Pop $C2
    ${NSD_Check} $C2
  ${EndIf}
  nsDialogs::Show
FunctionEnd

Function CopyKey
  Pop $0
  SendMessage $C3 ${EM_SETSEL} 0 -1
  SendMessage $C3 ${WM_COPY} 0 0
  ${NSD_SetText} $0 "$(Copied)"
FunctionEnd

Function EndLeave
  ${If} $C2 == ""
    Return
  ${EndIf}
  ${NSD_GetState} $C2 $0
  ${If} $0 == ${BST_CHECKED}
    Exec '"$WINDIR\explorer.exe" "$Address"'   ; the browser of the person, without the rights of the installer
  ${EndIf}
FunctionEnd

; ---------- removal: the data folder and the database stay, and the program says where they are
Function un.onInit
  SetRegView 64
  ${GetParameters} $R0
  ClearErrors
  ${GetOptions} $R0 "/INSTANCE=" $Instance
  ${If} ${Errors}
    StrCpy $Instance "PEMS"
  ${EndIf}
FunctionEnd

Section "Uninstall"
  ; the version the service runs, which an update may have changed since
  ReadRegStr $R0 HKLM "SYSTEM\CurrentControlSet\Services\$Instance" "ImagePath"
  ${If} $R0 == ""
    StrCpy $R0 '"$INSTDIR\versions\${VERSION}\PEMS.Web.exe"'
  ${EndIf}
  ${If} ${FileExists} "$INSTDIR\installation.env"
    nsExec::ExecToLog '$R0 remove --answers "$INSTDIR\installation.env" ${SPOKEN}'
    Pop $R1
    ${If} $R1 != 0
      SetErrorLevel 1
      Abort "$(Failed)"
    ${EndIf}
  ${EndIf}
  RMDir /r "$INSTDIR\versions"
  Delete "$INSTDIR\uninstall.exe"
  RMDir "$INSTDIR"   ; only when nothing else lies in it
  DeleteRegKey HKLM "${UNINSTALL}\$Instance"
  SetAutoClose false
SectionEnd
