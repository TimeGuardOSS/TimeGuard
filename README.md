# TimeGuard

[Russian](README.ru.md) | English

TimeGuard is a parental control application for Windows. It enforces a shared daily screen-time
limit, applies per-application rules, protects settings with a PIN, and optionally supports
extra-time requests through a Telegram bot. Time is counted only while a tracked application is
in the foreground; when the limit is exhausted, tracked applications are closed and blocked from
launching.

The user interface is currently mostly in Russian; the added Updates section uses English
labels. A complete Russian user guide is available in [README.ru.md](README.ru.md).

The initial public release is **v3.0.0**.

## Requirements

- Windows 10 IoT Enterprise LTSC 2021 x64 (build 19044) or Windows 11 x64.
- Local administrator rights for installation, removal and initial setup.
- No separate .NET installation is required: the service, app, CLI, installer and uninstaller
  are self-contained `win-x64` builds.
- Windows PowerShell 5.1 for the installation scripts included in the zip archive.

## Installation

### Installer

1. Download `TimeGuard-Setup-<version>-win-x64.exe` from GitHub Releases and run it as
   administrator.
2. Follow the setup wizard. A PIN can be set during installation or later in the settings.
   For a silent installation, run:

   ```powershell
   .\TimeGuard-Setup-<version>-win-x64.exe --quiet
   ```

   Add `--desktop-shortcut` to create a `TimeGuard` settings shortcut on the public desktop.

The installer copies the application to `C:\Program Files\TimeGuard`, registers the
`TimeGuardSvc` service under `LocalSystem`, restricts write access for standard users,
registers TimeGuard in the installed-applications list and starts the service.

### Zip archive

`TimeGuard-<version>-win-x64.zip` is an alternative installation method using PowerShell scripts.

1. Extract the archive to a separate directory. It contains the `app\` binaries, the install and
   uninstall scripts, `README.md`, `README.ru.md` and `LICENSE`.
2. Open PowerShell as administrator, change to the extracted directory and run:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1
   ```

   Add `-DesktopShortcut` to also create a desktop shortcut. If a previous installation exists,
   remove it with `uninstall.ps1` first.

Application data and logs are stored in `C:\ProgramData\TimeGuard` and are accessible only to
`SYSTEM` and administrators by default.

### Updating

TimeGuard includes an update check in the service and an administrator-only **Updates**
section in the settings window:

- The service checks GitHub Releases once a day at startup (if it has not checked successfully
  today) and on each following local calendar day. A failed check is retried after one hour
  while automatic checks are enabled. The automatic check is enabled by default and can be
  disabled in **Settings → Updates**. A manual check can be started at any time.
- The check requests the latest stable release from the fixed public repository
  `TimeGuardOSS/TimeGuard`. It sends only the service version in the `User-Agent` header and
  does not send machine or user identifiers.
- **Settings → Updates** shows the installed version, check status, last check time and the
  automatic-check switch. The section and all update commands are available only to
  administrators; the child session does not show them.
- If a newer stable release contains `TimeGuard-Setup-<version>-win-x64.exe` and
  `SHA256SUMS`, **Download and install** downloads the installer over HTTPS from allow-listed
  GitHub hosts with progress and cancellation, verifies its SHA-256, and then starts the
  existing setup wizard through the Windows UAC prompt (`runas`) with no extra arguments.
  The application closes after the wizard starts. The wizard stops the service and agent,
  replaces files in `C:\Program Files\TimeGuard`, restarts the service and preserves
  `C:\ProgramData\TimeGuard`.
- The installer is checked again immediately before the elevated launch, including when a
  previously downloaded file is reused after UAC cancellation. A partial or invalid download
  is deleted; script and agent data in `C:\ProgramData\TimeGuard` are never removed.
- If a release has no installer or `SHA256SUMS`, or the checksum manifest cannot be downloaded,
  parsed or does not contain the installer entry, automatic install is unavailable and the
  update is offered as a manual release-page download only. A network error or missing checksum
  metadata never starts an unverified installer.
- If a downloaded installer does not match the expected SHA-256, the file is deleted and the
  installation attempt fails; the release page remains available as a fallback.
- Cancelling the download keeps the application open and deletes the partial file.
  Cancelling UAC keeps the application open and reports that installation was cancelled; the
  already verified file can be retried.

The first transition from **v3.0.0** to a version with the built-in updater must be done
manually: v3.0.0 does not contain the update feature yet. Automatic checks and in-app
installation work for releases published after the updater was added.

For a manual update, download `TimeGuard-Setup-<version>-win-x64.exe` and `SHA256SUMS` from
GitHub Releases, compare the installer hash if needed, and run the installer as administrator.
The existing installation is detected, files are replaced and the service is restarted. Data
in `C:\ProgramData\TimeGuard` is preserved. For a silent update, run:

```powershell
.\TimeGuard-Setup-<version>-win-x64.exe --quiet
```

Release binaries are not code-signed. The SHA-256 checksum protects against a corrupted or
substituted download in transit; it does not protect against compromise of the GitHub
repository or release account. Installation still requires an administrator and UAC
confirmation.

## First Run and PIN

After installation the service starts automatically with the default daily limit of 180 minutes,
a logical-day reset at 04:00 and Windows components treated as unlimited. The agent starts in
interactive sessions of standard users and does not run in administrator sessions.

Until a PIN is set, protected settings and commands from the child session are rejected. Set a
4–8 digit PIN in **Settings → PIN** or with the CLI from an administrator PowerShell session:

```powershell
& 'C:\Program Files\TimeGuard\TimeGuardCli.exe' set-pin 4826
```

Replace `4826` with your own PIN. The PIN is stored only as a PBKDF2-HMAC-SHA256 hash with a
random salt. Repeated failed attempts
temporarily lock PIN entry. **The PIN cannot be recovered**: if it is lost, TimeGuard must be
uninstalled with data removal and installed again.

The CLI is available as `C:\Program Files\TimeGuard\TimeGuardCli.exe`. The `status` command is
available to any local user; modifying commands for standard users require `--pin <PIN>`.
Administrators can run them without a PIN. Run `TimeGuardCli.exe help` for the command list.

## Features

- Daily time limits, reset hour, per-day limits and warning thresholds configured in settings.
- Application rules: tracked, unlimited or forbidden; optional inheritance of unlimited status
  for helper processes.
- Temporary "unlimited today" and control-pause modes with automatic expiry.
- Parent and child views, PIN-protected settings, usage statistics and history.
- Optional Telegram bot for extra-time requests, approvals, status reports and notifications.
- Optional daily GitHub Releases update check and administrator-only update section with
  progress, SHA-256 verification and UAC-confirmed installer launch.
- Local administrator access is not restricted by design.

## Telegram Bot and Remote Approval

Telegram integration is optional. Without a token, TimeGuard works locally with PIN approval.

To configure it, open **Settings → Telegram** in an administrator session and save a token
created through `@BotFather`. The service validates the token through the Telegram Bot API and
does not return the stored token to the UI. Up to four chats can be linked for parent and
observer roles. See the Russian user guide for the full setup, commands and security notes.

## Building from Source

### Requirements

- Windows 10/11 x64.
- .NET 10 SDK.
- Windows PowerShell 5.1 or PowerShell 7 for `build.ps1`.

### Build and test

```powershell
dotnet build TimeGuard.sln
dotnet test TimeGuard.sln
```

Create release artifacts:

```powershell
.\build.ps1 -Version 3.0.0
```

The build produces `artifacts/TimeGuard-Setup-<version>-win-x64.exe` and
`artifacts/TimeGuard-<version>-win-x64.zip`, and `build.ps1` also writes
`artifacts/SHA256SUMS` with the SHA-256 hashes of both artifacts. Both artifacts include the
license and user documentation. The POSIX shell script `build.sh` provides the same build flow
where a .NET SDK and the required Windows targeting packs are available.

For manual service registration scripts, see [scripts/README.md](scripts/README.md).

## Documentation

- [README.ru.md](README.ru.md) — complete Russian user guide.
- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) — module boundaries and architecture rules.
- [ROADMAP.md](ROADMAP.md) — current state, limitations and testing gaps.
- [CONTRIBUTING.md](CONTRIBUTING.md) — development setup, language policy and contribution rules.
- [SECURITY.md](SECURITY.md) — vulnerability reporting and security model.
- [scripts/README.md](scripts/README.md) — manual service installation and removal (Russian).

## Security and Limitations

- There is no full screen lock: only tracked applications are closed and blocked when the limit
  is exhausted; unlimited applications keep running.
- Administrator accounts are not restricted and the agent does not run in their sessions. A
  local administrator can stop or remove the service and modify files and data. TimeGuard is
  not a security boundary against local administrators.
- Unknown applications are treated as tracked unless a rule says otherwise.
- The "All descendants" inheritance mode lets an unlimited application launch other processes
  without time accounting; use it carefully with terminals, IDEs and automation tools.
- There is no cloud sync. The remote interactions are the optional Telegram bot and the
  optional daily GitHub Releases update check; the latter can be disabled in settings.
- Release binaries are not code-signed, so Windows SmartScreen and antivirus tools may show
  warnings. The updater verifies SHA-256 from the release manifest and requires administrator
  confirmation through UAC, but this does not protect against compromise of the GitHub
  repository or release account. Verify that a build comes from a trusted source.
- Only Windows x64 is supported. The UI is currently mostly in Russian; the Updates section
  uses English labels.

## License

TimeGuard is licensed under the [MIT License](LICENSE).
