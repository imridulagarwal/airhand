; Builds one setup file for the current user. It never asks for admin rights.
#define Version "1.1.0"
#define Name "Airhand"

[Setup]
AppId={{6C1B7A1E-5B0C-4C55-9E0B-5D1F6C2A9B41}
AppName={#Name}
AppVersion={#Version}
AppPublisher={#Name}
; An update stays in the folder where the app is, also from the time when it was called SkydiveWin.
DefaultDirName={localappdata}\Programs\{#Name}
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir=..\dist
OutputBaseFilename={#Name}-Setup-{#Version}
SetupIconFile=..\src\app.ico
UninstallDisplayIcon={app}\{#Name}.exe
UninstallDisplayName={#Name}
Compression=lzma2/fast
LZMANumBlockThreads=4
LZMAUseSeparateProcess=yes
WizardStyle=modern
; The running app holds this name, so setup asks to close it first.
AppMutex=Local\SkydiveWin,Local\{#Name}
CloseApplications=yes
UsePreviousAppDir=yes

[Tasks]
Name: startup; Description: "Start {#Name} when I sign in"; Flags: unchecked
Name: desktop; Description: "Put a shortcut on the desktop"; Flags: unchecked

[Files]
Source: "..\build\app\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion
Source: "..\tools\codex\codex-app-server-x86_64-pc-windows-msvc.exe"; DestDir: "{app}\codex"; Flags: ignoreversion
Source: "..\tools\codex\codex-code-mode-host.exe"; DestDir: "{app}\codex"; Flags: ignoreversion
Source: "..\tools\whisper\Release\whisper-server.exe"; DestDir: "{app}\voice"; Flags: ignoreversion
Source: "..\tools\whisper\Release\whisper.dll"; DestDir: "{app}\voice"; Flags: ignoreversion
Source: "..\tools\whisper\Release\ggml*.dll"; DestDir: "{app}\voice"; Flags: ignoreversion
; Already compressed, so trying again only takes time.
Source: "..\tools\models\ggml-small-q5_1.bin"; DestDir: "{app}\voice"; Flags: ignoreversion nocompression
; The program that runs a model. The model itself is 3.4 GB, so the app downloads it, or keeps the one that is there.
Source: "..\tools\llama\llama-server.exe"; DestDir: "{app}\local-ai"; Flags: ignoreversion
Source: "..\tools\llama\llama-server-impl.dll"; DestDir: "{app}\local-ai"; Flags: ignoreversion
Source: "..\tools\llama\llama-common.dll"; DestDir: "{app}\local-ai"; Flags: ignoreversion
Source: "..\tools\llama\llama.dll"; DestDir: "{app}\local-ai"; Flags: ignoreversion
Source: "..\tools\llama\mtmd.dll"; DestDir: "{app}\local-ai"; Flags: ignoreversion
Source: "..\tools\llama\ggml.dll"; DestDir: "{app}\local-ai"; Flags: ignoreversion
Source: "..\tools\llama\ggml-base.dll"; DestDir: "{app}\local-ai"; Flags: ignoreversion
Source: "..\tools\llama\ggml-vulkan.dll"; DestDir: "{app}\local-ai"; Flags: ignoreversion
Source: "..\tools\llama\ggml-cpu-*.dll"; DestDir: "{app}\local-ai"; Flags: ignoreversion
Source: "..\tools\llama\libomp.dll"; DestDir: "{app}\local-ai"; Flags: ignoreversion
Source: "..\tools\llama\LICENSE-LLVM-OpenMP"; DestDir: "{app}\local-ai"; Flags: ignoreversion
; For computers without internet: model.gguf, mmproj.gguf and model.txt (its name) in a folder "local-ai" beside the setup file.
Source: "{src}\local-ai\model.*"; DestDir: "{app}\local-ai"; Flags: external skipifsourcedoesntexist ignoreversion
Source: "{src}\local-ai\mmproj.gguf"; DestDir: "{app}\local-ai"; Flags: external skipifsourcedoesntexist ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\licenses\*"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "..\THIRD_PARTY_NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion

[InstallDelete]
; The model of version 0.1. The new one replaces it.
Type: files; Name: "{app}\local-ai\*Qwen3VL-2B*"
; The app under its old name.
Type: files; Name: "{app}\SkydiveWin.*"
Type: files; Name: "{autoprograms}\SkydiveWin.lnk"
Type: files; Name: "{autodesktop}\SkydiveWin.lnk"
Type: files; Name: "{userstartup}\SkydiveWin.lnk"

[Icons]
Name: "{autoprograms}\{#Name}"; Filename: "{app}\{#Name}.exe"
Name: "{autodesktop}\{#Name}"; Filename: "{app}\{#Name}.exe"; Tasks: desktop
Name: "{userstartup}\{#Name}"; Filename: "{app}\{#Name}.exe"; Tasks: startup

[Run]
Filename: "{app}\{#Name}.exe"; Description: "Start {#Name}"; Flags: nowait postinstall skipifsilent
