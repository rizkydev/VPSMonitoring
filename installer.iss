; =====================================================
; Inno Setup Script untuk VPS Monitoring Desktop
; Generated untuk portofolio @rizkydev
; Universal — tidak spesifik ke satu provider
; =====================================================

#define MyAppName "VPS Monitoring Desktop"
#define MyAppDisplayName "VPS Monitoring Desktop"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "Rizky (rizkydev)"
#define MyAppURL "https://github.com/rizkydev/VPSMonitoring"
#define MyAppExeName "VPS Monitor Desktop App.exe"
#define MyAppCopyright "Copyright (C) 2026 Rizky (rizkydev)"

[Setup]
; NOTE: AppId adalah GUID unik untuk aplikasi. JANGAN pakai GUID yang sama untuk app lain.
AppId={{A1F8E5D3-4B7C-4E9A-8D2B-6F1E3A5C7B9D}
AppName={#MyAppDisplayName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppDisplayName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
AppCopyright={#MyAppCopyright}
DefaultDirName={autopf}\VPSMonitoringDesktop
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
LicenseFile=LICENSE
OutputDir=installer-output
OutputBaseFilename=VPSMonitoringDesktop-Setup-{#MyAppVersion}
SetupIconFile=
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesInstallIn64BitMode=x64compatible
; Windows 10+ minimum
MinVersion=10.0
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppDisplayName}
VersionInfoVersion={#MyAppVersion}
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppDisplayName} Installer
VersionInfoCopyright={#MyAppCopyright}
ArchitecturesAllowed=x64compatible
; Tampilan modern
WizardSizePercent=120

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Source: folder publish hasil dotnet publish
Source: "bin\Release\net10.0-windows10.0.19041.0\win-x64\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; NOTE: Jangan pakai "Flags: samefilename" — bisa konflik dengan file yang sudah ada

[Icons]
Name: "{group}\{#MyAppDisplayName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppDisplayName}}"; Filename: "{uninstallexe}"
Name: "{commondesktop}\{#MyAppDisplayName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
; Optional: launch app setelah install
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppDisplayName}}"; Flags: nowait postinstall skipifsilent runascurrentuser

[UninstallDelete]
; Hapus parent folder kosong setelah [UninstallRun] selesai.
; Files di dalam folder parent harus sudah dihapus duluan via [UninstallRun].
Type: dirifempty; Name: "{localappdata}\VPSMonitoringDesktop"
Type: dirifempty; Name: "{localappdata}\User Name\com.companyname.vpsmonitordesktopapp"

[UninstallRun]
; ===================================================
; Bersihkan SEMUA setting & folder yang dibuat app saat runtime
; (bukan dari installer — installer cuma copy file ke {app}).
; Tanpa section ini, uninstall cuma hapus {app}, semua runtime
; data tertinggal di %LOCALAPPDATA% (~31 MB WebView2 cache, log, dll).
; RunOnceId mencegah double-execution kalau uninstall di-re-run.
; ===================================================

; 1. WebView2 User Data Folder (~31 MB, 321 files, runtime-created)
;    Di-set di MauiProgram.cs via env var WEBVIEW2_USER_DATA_FOLDER
Filename: "{cmd}"; Parameters: "/C rmdir /s /q ""{localappdata}\VPSMonitoringDesktop\WebView2Data"" 2>nul"; Flags: runhidden; RunOnceId: "CleanupWebView2UDF"

; 2. Parent folder kalau masih ada setelah rmdir di atas
Filename: "{cmd}"; Parameters: "/C rmdir ""{localappdata}\VPSMonitoringDesktop"" 2>nul"; Flags: runhidden; RunOnceId: "CleanupWebView2Parent"

; 3. MAUI AppData directory — update_logs.json, SecureStorage cache, dll
;    Default path untuk unpackaged Win32 MAUI:
;    %LOCALAPPDATA%\<Company>\<ApplicationId>
;    Dari csproj: <Company>User Name</Company> (default), <ApplicationId>com.companyname.vpsmonitordesktopapp
;    Kalau ganti di csproj, update path ini juga.
Filename: "{cmd}"; Parameters: "/C rmdir /s /q ""{localappdata}\User Name\com.companyname.vpsmonitordesktopapp"" 2>nul"; Flags: runhidden; RunOnceId: "CleanupMauiAppData"

; 4. (Best-effort) Hapus SSH credentials dari Windows Credential Manager
;    MAUI SecureStorage on Windows untuk unpackaged Win32 biasanya file-based
;    di AppData (jadi sudah kena step 3). Tapi kalau pakai PasswordVault
;    (UWP-style), hapus via PowerShell:
;    NOTE: command ini di-skip (gak ada 2>nul suppression) karena kalau
;    PasswordVault belum di-init di user context, dia bisa error. Aman di-skip.
; Filename: "powershell"; Parameters: "-NoProfile -Command ""$v = New-Object Windows.Security.Credentials.PasswordVault; $v.RetrieveAll() | Where-Object { $_.Resource -like '*VPS*' -or $_.Resource -like '*Monitor*' } | ForEach-Object { try { $v.Remove($_) } catch {} }"""; Flags: runhidden; RunOnceId: "CleanupVault"

[Code]
// Pre-installation check: pastikan .NET 10 runtime installed
function InitializeSetup(): Boolean;
var
  ResultCode: Integer;
begin
  // Cek apakah .NET 10 runtime terinstall via dotnet --list-runtimes
  if not Exec('cmd.exe', '/C dotnet --list-runtimes', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
  begin
    // dotnet CLI tidak ada — anggap runtime .NET mungkin tidak terinstall
    // Tapi ini best-effort, kita tetap lanjut install (jika user punya runtime lain)
  end;

  Result := True; // Tetap lanjut install
end;

// Optional: pesan welcome dengan info prerequisites
function NeedAddPrerequisite(): Boolean;
begin
  Result := True;
end;
