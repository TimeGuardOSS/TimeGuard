# TimeGuard Roadmap

TimeGuard is a parental control application for Windows 10 IoT Enterprise LTSC 2021 x64 and
Windows 11 x64: daily limits, per-application rules, PIN protection and optional remote
approval of extra time through Telegram. The stack is C# / .NET 10 and WPF.

- User guide — [README.md](README.md) (English) and [README.ru.md](README.ru.md) (Russian).
- Module boundaries and architecture rules — [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).
- Contribution rules — [CONTRIBUTING.md](CONTRIBUTING.md).

## Current State

The codebase contains the feature set of the private v2.6.1 line. The first public release is
planned as **v3.0.0**.

Implemented and working:

- `TimeGuardSvc` service under `LocalSystem`: settings and state storage, foreground and
  screen-lock-aware time accounting, daily limits by weekday and reset hour, application rules
  (tracked / unlimited / forbidden), closing tracked applications and blocking their launch
  when the limit is exhausted;
- agent with tray icon, warnings, "time is up" window and extra-time requests, plus a
  supervisor that starts and recovers the agent in child sessions;
- main settings and statistics window: limits, applications, PIN, daily and per-application
  statistics, Telegram section;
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
- There is no cloud sync. The only remote interaction is optional requests through a Telegram
  bot, which requires internet access and a configured chat.
- Only Windows x64 is supported. The UI is currently Russian-only.
- Builds are not code-signed, so SmartScreen warnings and antivirus false positives are
  possible.
- There is no built-in automatic update check; a new version is installed manually with the
  installer.

## Technical Debt and Testing Gaps

- The live Telegram bot scenario with a real token and a real chat has not been verified on a
  Windows test machine; the logic is covered by tests with a fake Telegram Bot API.
- There are no other technical-debt items currently agreed as tasks.
