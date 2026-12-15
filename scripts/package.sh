#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
dir="$PWD/dist"
test -s out/JSPhotoSelect.exe
mkdir -p "$dir"
cat > "$dir/setup.nsi" <<'NSI'
Unicode true
Name "J♡S 1.0.1-test.1"
OutFile "JSPhotoSelect-1.0.1-test.1-win-x64-Setup.exe"
RequestExecutionLevel user
InstallDir "$LOCALAPPDATA\Programs\JSPhotoSelect-Test-1.0.1"
SetCompressor /FINAL lzma
Icon "../App/JS.ico"
!include "x64.nsh"
!include "MUI2.nsh"
!define KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\JSPhotoSelect-Test-1.0.1"
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "Korean"
Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_OK "Windows x64 required"
    Abort
  ${EndIf}
FunctionEnd
Section
  SetOutPath "$INSTDIR"
  File /r /x *.pdb "../out/*"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateShortcut "$SMPROGRAMS\J♡S 1.0.1 Test.lnk" "$INSTDIR\JSPhotoSelect.exe"
  WriteRegStr HKCU "${KEY}" "DisplayName" "J♡S 1.0.1 Test"
  WriteRegStr HKCU "@KEY" "DisplayVersion" "1.0.1-test.1"
  WriteRegStr HKCU "@KEY" "DisplayIcon" "$INSTDIR\JSPhotoSelect.exe"
  WriteRegStr HKCU "@KEY" "UninstallString" '"$INSTDIR\Uninstall.exe"'
SectionEnd
Section "Uninstall"
  ClearErrors
  Delete "$INSTDIR\JSPhotoSelect.exe"
  IfErrors locked
  ClearErrors
NSI
python3 - "$dir/setup.nsi" <<'PY'
from pathlib import Path
import sys
p=Path(sys.argv[1])
s=p.read_text().replace('@KEY','$'+'{KEY}')
for f in sorted(Path('out').rglob('*'),reverse=True):
    if f.suffix=='.pdb' or f.name=='JSPhotoSelect.exe': continue
    name=str(f.relative_to('out')).replace('/','\\')
    assert not set(name).intersection('"$\n*?')

    if not f.is_dir(): s+='Delete "$INSTDIR\\'+name+'"\n'
s+='  IfErrors locked\n'
for d in sorted(Path("out").rglob("*"),reverse=True):
    if d.is_dir(): s+='RMDir "$INSTDIR\\'+str(d.relative_to('out')).replace('/','\\')+'"\n'
s+=r'''  Delete "$SMPROGRAMS\J♡S 1.0.1 Test.lnk"
  DeleteRegKey HKCU "${KEY}"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  Goto done
locked:
  MessageBox MB_OK|MB_ICONEXCLAMATION "Close J♡S and retry uninstall." /SD IDOK
  SetErrorLevel 1
  Abort
done:
SectionEnd
'''
p.write_text(s)
PY
makensis -V2 "$dir/setup.nsi"
cd "$dir"
7z t JSPhotoSelect-1.0.1-test.1-win-x64-Setup.exe
(cd ../out && zip -q -r "$dir/JSPhotoSelect-1.0.1-test.1-win-x64-Portable.zip" . -x '*.pdb')
sha256sum JSPhotoSelect-1.0.1-test.1-win-x64-{Setup.exe,Portable.zip} > SHA256SUMS.txt
cd ..
check=$(mktemp -d)
7z x "$dir/JSPhotoSelect-1.0.1-test.1-win-x64-Setup.exe" -o"$check" >/dev/null
unzip -qq "$dir/JSPhotoSelect-1.0.1-test.1-win-x64-Portable.zip" -d "$check/portable"
python3 - "$check" <<'PY'
import sys,pathlib
base=pathlib.Path(sys.argv[1])
files=[p for p in pathlib.Path("out").rglob("*") if p.is_file() and p.suffix!=".pdb"]
for p in files:
    assert p.read_bytes()==(base/p.relative_to("out")).read_bytes()==(base/"portable"/p.relative_to("out")).read_bytes(),p
print(len(files),"files verified")
PY
