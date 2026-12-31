# TimeGuard Roadmap

TimeGuard is a parental control application for Windows 10 IoT Enterprise LTSC 2021 x64 and
Windows 11 x64: daily limits, per-application rules, PIN protection, optional remote approval of
extra time through Telegram and optional automatic update checks. The stack is C# / .NET 10 and
WPF.

- User guide — [README.md](README.md) (English) and [README.ru.md](README.ru.md) (Russian).
- Module boundaries and architecture rules — [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).
- Contribution rules — [CONTRIBUTING.md](CONTRIBUTING.md).

## Current State

The codebase contains the public 3.x line. The initial public release was **v3.0.0**; the
follow-up line adds built-in update checks and administrator-only in-app updates.

Implemented and working:

- `TimeGuardSvc` service under `LocalSystem`: settings and state storage, foreground and
  screen-lock-aware time accounting, daily limits by weekday and reset hour, application rules
  (tracked / unlimited / forbidden), closing tracked applications and blocking their launch
  when the limit is exhausted;
- agent with tray icon, warnings, "time is up" window and extra-time requests, plus a
  supervisor that starts and recovers the agent in child sessions;
- main settings and statistics window: limits, applications, PIN, daily and per-application
  statistics, Telegram section and administrator-only Updates section;
- daily GitHub Releases update check in the service (enabled by default, with manual check and
  automatic-check setting), persisted `update-state.json`, and verified in-app update download
  with progress, cancellation, SHA-256 check against `SHA256SUMS` and UAC-confirmed installer
  launch; releases include `SHA256SUMS`;
- local extra time by PIN, temporary control relaxations ("unlimited today" and a control pause
  for 1–72 hours with automatic expiry and history) and remote requests through a Telegram bot:
  linking up to four chats with parent and observer roles, approval and rejection, and commands
  `/help`, `/status`, `/today`, `/bonus`, `/pause` and `/resume`;
- `TimeGuardCli.exe` for status, settings, rules, PIN and extra time;
- installer, in-place upgrade, uninstaller and self-contained `win-x64` build; release
  publication is triggered by a `vMAJOR.MINOR.PATCH` tag;
- protection of data in `%ProgramData%\TimeGuard` and `C:\Program Files\TimeGuard` from standard
  users; the PIN is stored only as a PBKDF2 hash.

Core scenarios are verified on a Windows test machine; build and tests are
`dotnet build TimeGuard.sln` and `dotnet test TimeGuard.sln`.

## Open Tasks

No agreed open tasks are listed here yet. Public follow-up work will be tracked in GitHub Issues.

Completed tasks are not moved into this file: history remains in git and GitHub Releases.

## Known Limitations

- There is no full screen lock or desktop lock: when the limit is exhausted, only tracked
  applications are closed and blocked from launching; unlimited applications keep working.
- Administrator accounts are not restricted and the agent does not run in their sessions.
- Protection targets standard users: a local administrator can stop or remove the service and
  modify files and data.
- Applications on the unlimited list do not consume time; unknown applications are treated as
  tracked. Descendants of an explicit unlimited rule can inherit unlimited status according to
  the selected mode while the parent is running; the "All descendants" mode lets such an
  application launch other programs without time accounting.
- "Unlimited today" removes only the daily limit until the reset hour (application bans remain
  active). A control pause for 1–72 hours pauses accounting and all restrictions, including
  application bans. Both relaxations expire automatically and only one can be active.
- The PIN cannot be recovered; losing it requires reinstalling with data removal.
- There is no cloud sync. Remote interactions are optional requests through a Telegram bot
  (requires internet access and a configured chat) and the daily GitHub Releases update check
  (enabled by default, can be disabled in settings).
- Only Windows x64 is supported. The UI is currently mostly in Russian; the Updates section
  uses English labels.
- Builds are not code-signed, so SmartScreen warnings and antivirus false positives are
  possible. Update verification relies on SHA-256 from the release `SHA256SUMS` manifest and
  UAC confirmation; it does not protect against compromise of the GitHub repository or release
  account.
- The first transition from **v3.0.0** to a version with built-in update checks must be done
  manually because v3.0.0 does not include the updater yet. Automatic checks and in-app
  installation work for later releases.

## Technical Debt and Testing Gaps

- The live Telegram bot scenario with a real token and a real chat has not been verified on a
  Windows test machine; the logic is covered by tests with a fake Telegram Bot API.
- The UAC prompt and installer launch are verified visually on a Windows test machine, but
  clicking "No" in the native UAC prompt is not automated from a medium-integrity process;
  the cancellation path is covered by unit tests.
- There are no other technical-debt items currently agreed as tasks.
