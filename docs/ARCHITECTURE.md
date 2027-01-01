# TimeGuard Architecture

This document records the current module boundaries, dependencies and code change rules.
Product requirements and limitations — in [README.ru.md](../README.ru.md) (complete Russian guide)
and [README.md](../README.md) (English); current state and open tasks — in
[ROADMAP.md](../ROADMAP.md).

## Principles

1. **One file — one responsibility.** Entry points (`Program.cs`, `App.xaml.cs`) only compose
   dependencies and start a module, without business logic. Large classes are split by
   responsibility rather than allowed to grow.
2. **Core knows nothing about Windows.** `TimeGuard.Core` contains models, rules and algorithms
   without Windows API, file system, network, registry, services or UI.
3. **Dependencies point in one direction.** IPC contracts live in `TimeGuard.Ipc`, shared
   service/agent Windows interop lives in `TimeGuard.Windows`, and installation logic lives in
   `TimeGuard.Setup.Core`. There are no cycles between projects.
4. **Infrastructure behind interfaces.** Access to Windows API, files, channels, time and
   external services is exposed through interfaces and adapters so logic can be tested without
   Windows and replaced in tests.
5. **One state writer.** Only the service writes settings and state in
   `%ProgramData%\TimeGuard`. The agent, application and CLI work through named-pipe IPC.
6. **Settings are data, not code.** Daily limits, reset hour, application rules, `SystemRoot`,
   warning thresholds and Telegram parameters are stored in JSON. Defaults (3 hours, reset at
   04:00) are applied only when creating a new profile.
7. **Configuration is separate from state.** Settings (`settings.json`) and accumulated usage
   (`state.json`) are separate files and models; changing settings does not reset usage.
8. **Secrets do not leave the service.** PIN is stored only as a PBKDF2 hash; the Telegram token
   and chat IDs are never returned through IPC/UI or written to logs.

## Projects and Dependencies

Project references of all projects under `src/`:

| Project | Purpose | Depends on |
| --- | --- | --- |
| `TimeGuard.Core` | Pure logic for accounting, rules, plans and requests | — |
| `TimeGuard.Ipc` | Contracts, framing and named-pipe clients | Core |
| `TimeGuard.Windows` | Shared Windows interop for service and agent | — |
| `TimeGuard.Service` | `TimeGuardSvc` service: storage, accounting, enforcement, IPC, Telegram, update checks | Core, Ipc, Windows |
| `TimeGuard.Agent` | Agent logic: telemetry, status polling, warnings, commands | Core, Ipc |
| `TimeGuard.Agent.Interop` | Agent Windows adapters | Core, Agent, Windows |
| `TimeGuard.App.Core` | Testable UI logic and ViewModels | Core, Ipc, Agent |
| `TimeGuard.App` | WPF agent shell: tray, windows, themes, platform services | Core, Ipc, Agent, Agent.Interop, App.Core |
| `TimeGuard.Cli` | Console service client | Core, Ipc |
| `TimeGuard.Setup.Core` | Installation, update and uninstallation logic | — |
| `TimeGuard.Setup.Interop` | Windows adapters for installer and uninstaller | Setup.Core, Ipc |
| `TimeGuard.Setup` | WPF installation and update wizard | Setup.Core, Setup.Interop |
| `TimeGuard.Uninstaller` | WPF uninstallation wizard and quiet mode | Setup.Core, Setup.Interop |
| `tools/TimeGuard.Packaging` | Installer payload and zip archive builder | Setup.Core |

Auxiliary projects outside the `src/` graph:

- `tools/TimeGuard.Packaging` — console packaging tool used by build scripts.
- `tests/TimeGuard.Core.Tests` — Core;
  `tests/TimeGuard.Service.Tests` — Service;
  `tests/TimeGuard.Cli.Tests` — CLI and Service;
  `tests/TimeGuard.Agent.Tests` — Agent and Agent.Interop;
  `tests/TimeGuard.App.Tests` — App.Core;
  `tests/TimeGuard.Setup.Tests` — Setup.Core and Setup.Interop;
  `tests/TimeGuard.Architecture.Tests` — project boundaries and restrictions for Core.

## Modules

### TimeGuard.Core

| Components | Responsibility |
| --- | --- |
| `LogicalDay`, `DayCycleGuard` | Logical day `yyyy-MM-dd`, reset hour, time before reset belongs to the previous day; protection against clock rollback |
| `ControlOverrideKind`, `ControlOverrideRules` | Temporary relaxations: "unlimited today" until the reset hour and a "control pause" for 1–72 hours; expiry, replacement and cancellation rules |
| `TimeGuardSettings`, `AppRule`, `AppStatus`, `ChildInheritanceMode`, `AppRuleMatcher`, `DefaultAppRules`, `SystemProcessPolicy` | Settings and rules "tracked / unlimited / forbidden", unlimited inheritance mode (`None` / `SameFolder` / `AllDescendants`, allowed only for `Unlimited`), ban priority, protected and system applications, matching by normalized path and SHA-256 |
| `PathNormalizer`, `Sha256Hash` | Windows path normalization and SHA-256 hashing of byte data without file I/O |
| `UsageLedger`, `TimeGuardEngine`, `TimeGuardState`, `TimeGuardJson` | Usage in milliseconds capped by remainder, per-app breakdown, temporary relaxations and pause counter, state and its JSON serialization |
| `UsageHistory`, `UsageHistoryEntry` | Completed-day history with limit, usage, unlimited-day flag and control pause time |
| `ProcessStatusResolver`, `ResolvedProcessStatus`, `AppOwnRuleDetails` | Effective process status from a snapshot: unlimited inheritance from an explicit user rule, PID/session/start-time and cycle checks, ban on inheritance from system and protected paths, recomputation by current rules and own-rule flags |
| `UserSessionInfo`, `MonitoredSessionPolicy`, `RunningProcess`, `AgentReport`, `MonitoringSnapshot`, `UsageTickPlanner`, `EnforcementPlanner`, `ProcessTreePlanner` | Pure models and planners: foreground app and action selection by effective status, fresh agent report (with optional PID) or fallback accounting, enforcement reasons, process-tree close plan |
| `ExtraTimeRequest`, `ExtraTimeRequestStatus`, `ExtraTimeRequestRules` | Remote approval rules: 1–1440 minutes, 10-minute expiry, one active request, at most three per hour, state transitions |
| `SemanticVersion`, `UpdateRelease`, `UpdateReleaseAsset`, `UpdateReleaseSelector`, `SelectedUpdateRelease` | SemVer 2.0.0 comparison and stable-release selection from GitHub Releases; exact installer name `TimeGuard-Setup-<version>-win-x64.exe` and optional `SHA256SUMS` asset |
| `Sha256ChecksumManifest` | Parser and lookup for the `SHA256SUMS` manifest (`<hex>  <file name>` lines, duplicate and format validation) |

New algorithms go into separate Core classes; `TimeGuardEngine` only orchestrates them.

### TimeGuard.Windows

Shared Windows interop without business logic and without a Core reference: Windows token
groups (including deny-only UAC), Administrators/LocalSystem membership checks, models and
WTS API P/Invoke (`WTSSessionInfoEx`, `WTSQueryUserToken`, `ProcessIdToSessionId`). Types are
internal and exposed through `InternalsVisibleTo` to the service, `TimeGuard.Agent.Interop`
and tests.

### TimeGuard.Ipc

- `Protocol/` — `TimeGuard.Service` channel name, protocol version, limits and error codes,
  plus the cross-process agent lifecycle shutdown event naming helper. The event name is
  scoped to an installation directory, exists only while setup is stopping agents and is not
  an IPC command.
- `Framing/` — frame: 4-byte little-endian length + UTF-8 JSON.
- `Contracts/` — requests, responses and snapshots: status and lightweight `status-summary`,
  settings, rules (including `ChildInheritance` and explicit `Normal` exclusion), PIN, extra
  time, statistics, applications (own and effective status, own-rule presence, inheritance
  mode and `InheritedFromPath`), warning thresholds, temporary relaxations (`grant-bonus-day`,
  `grant-control-pause`, `cancel-control-override` and active relaxations in accounting
  snapshots), Telegram settings (including roles and linked chats without chat ID, polling
  state, last error and command list), test message, remote approval requests and agent
  telemetry with optional foreground PID; administrator-only update commands
  `update-status`, `check-for-updates` and `set-update-auto-check` with
  `IpcUpdateStatusSnapshot`.
- `Client/` — one-shot `IpcPipeClient` for CLI and installer and persistent
  `IpcPersistentClient` with reconnect for agent and application.

### TimeGuard.Service

The `TimeGuardSvc` service runs as `LocalSystem` and is the sole data owner.

| Module | Responsibility |
| --- | --- |
| `Hosting/` | Composition root, Win32 SCM dispatcher, service lifecycle, stop handling, platform implementation factories |
| `Paths/`, `Storage/` | Paths under `%ProgramData%\TimeGuard` and atomic storage of `settings.json`, `state.json`, `pin.json`, `telegram.json`, `telegram-notifications.json`, `extra-time-requests.json`, `update-state.json`; ACL only for `SYSTEM` and `Administrators`; backup of a corrupted file and recovery with defaults without blocking startup |
| `Configuration/` | Validation and application of settings, subscriber notification, settings revision for caches |
| `Runtime/` | Thread-safe holder for `TimeGuardEngine`, status, bonus day, deferred state save, extra-time grants and temporary control relaxations |
| `Security/` | PBKDF2-HMAC-SHA256, PIN verification and change, attempt limit and lockout persisted across restarts |
| `Ipc/` | Named-pipe server, client identification by Windows token and PID, authorization, command routing and handlers |
| `Monitoring/` | Child sessions and processes, foreground, screen lock, agent report freshness (15 s) and fallback accounting; `ObservedApplicationStore` remembers the inheritance source for a path only when all running instances inherit from the same parent |
| `Enforcement/` | Soft window close (`WM_CLOSE`), helper in the user session, process-tree termination, protection of system, service and effectively unlimited processes (including inherited helpers); pending closes are cancelled during a control pause |
| `Scheduling/` | Periodic tick (5 s), accounting cap (6 s), building `ProcessStatusResolver` from current rules and snapshot, skipping accounting and enforcement while accumulating pause time during an active control pause, event processing and periodic state save (10 s) |
| `Agents/` | Agent supervisor: launch and recovery in interactive child sessions, telemetry freshness and foreign agent process control |
| `Telegram/` | Bot settings, long polling, linking up to four chats with parent and observer roles, extra-time requests (cards in parent chats with buttons and in observer chats without buttons), commands, temporary relaxations (`/bonus`, `/pause`, `/resume`), image cards and proactive notifications to all chats with logical-day deduplication; app lists hide running inherited helpers |
| `Updates/` | `ServiceVersion` from assembly metadata; `GitHubUpdateClient` for the fixed `TimeGuardOSS/TimeGuard` repository with allow-listed HTTPS hosts, manual redirects, request timeout and response size limits; `UpdateCheckService` for daily, manual and retry checks with single-flight execution and persisted `update-state.json`; `UpdateCheckWorker` background loop |
| `IpcApplicationsProvider` | Collects observed and recent applications, recomputes own and effective status and "parent → helper" links from current rules (including rule change/removal and `Normal` exclusion) |
| `Logging/` | Daily files `logs\timeguard-yyyyMMdd.log`; log write failure does not stop the service |

### TimeGuard.Agent and TimeGuard.Agent.Interop

- `TimeGuard.Agent` — pure logic without Windows API or file system: telemetry assembly
  (path, SHA-256 and optional foreground PID), scheduling, sending every 5 s, polling
  `status-summary` every 10 s, warnings at 10/5/1 minutes once per logical day, service command
  wrapper and agent loop.
- `TimeGuard.Agent.Interop` — Windows adapters: foreground application and its process PID,
  file SHA-256 with cache, screen-lock state and user role. P/Invoke is isolated in
  `*NativeMethods`; provider logic is tested through seam interfaces.

### TimeGuard.App.Core and TimeGuard.App

- `TimeGuard.App.Core` — ViewModels and services without WPF: main window shell, sections
  "Overview", "Limits", "Applications", "Statistics", "Telegram", "PIN" and administrator-only
  "Updates", add-time forms and the "Time is up" window, inline PIN unlock, temporary relaxations
  and active relaxation display in "Overview", service requests, filters, sorting and building
  the "parent → helpers" tree while preserving expansion state, inheritance-mode selection and
  risk warning, linked Telegram chats with roles and individual unlinking, formatting, rules
  and Telegram presentation. `SettingsUpdatesViewModel` implements the update state machine:
  status refresh, manual check, automatic-check toggle, download progress and cancellation,
  SHA-256 verification, pre-launch re-verification and manual release-page fallback; platform
  access is isolated behind `IUpdateDownloader`, `IUpdateFileVerifier`, `IUpdateFileStore` and
  `IUpdateInstallerLauncher`. `AgentShutdownWatcher` waits for the setup shutdown event and
  hands a shutdown request to the application shell; it only observes the event and never
  signals it.
- `TimeGuard.App` — WPF shell: dependency composition, single instance per session, tray, main
  window and sections, "Time is up" and "Add time" windows, modal PIN, themes and icons,
  platform services for clipboard, links, file picking and QR codes. The update adapters are
  `HttpUpdateDownloader` (streaming download through a `.part` file, progress, allow-listed
  hosts, redirect and size limits), `WindowsUpdateFileStore`
  (`%LOCALAPPDATA%\TimeGuard\Updates`, validated file names, root containment and cleanup of old
  downloads), `WindowsUpdateFileVerifier` (streaming SHA-256) and
  `WindowsUpdateInstallerLauncher` (`runas` launch with no extra arguments, UAC cancellation
  mapped to a cancelled result). Code-behind controls only focus, window closing and view
  bindings. Normal, update and setup-requested shutdowns go through one idempotent shutdown
  path: the tray icon is removed synchronously before windows close and background work stops.
  External shutdowns bypass the unsaved-limits prompt; manual tray exit keeps the confirmation.
  Tray registration is idempotent and is repeated when the taskbar window is recreated or an
  explicit activation requests recovery of a missing icon.

### TimeGuard.Cli

A thin named-pipe client without business logic or direct data access. Commands: `status`,
`set-limit`, `set-reset-hour`, `add-unlimited`, `add-forbidden`, `remove-rule`,
`grant-extra-time`, `set-pin` and diagnostic `agent-probe`. `CliApplication` parses the command
and common parameters (`--pin`, `--help`), sends the request and formats the result; PIN is
never printed.

### Installation and Uninstallation

| Project/directory | Responsibility |
| --- | --- |
| `TimeGuard.Setup.Core` | `InstallationOrchestrator` and installation/update steps, `InstallationRollback`, `UninstallationOrchestrator`, argument parsing, `InstallerViewModel` and `UninstallerViewModel`, installation log, payload and manifest handling, PIN installation and cleanup rules |
| `TimeGuard.Setup.Interop` | `ScServiceManager`, Apps & Features registry, shortcuts, ACLs, process launch, agent stop with a graceful shutdown request before the forced fallback, PIN installation through IPC, deferred directory deletion scheduler |
| `TimeGuard.Setup` | WPF installation and update wizard; supports `--quiet` and `--desktop-shortcut` |
| `TimeGuard.Uninstaller` | WPF uninstallation wizard and quiet mode `--quiet --keep-data` / `--quiet --remove-data` |
| `installer/` | PowerShell installation and removal scripts for the zip archive and their shared functions |
| `scripts/` | Manual service-only installation and removal (`install-service.ps1`, `uninstall-service.ps1`) |
| `build.ps1`, `build.sh` | Self-contained `win-x64` publish and installer/zip build; `build.ps1` also writes `SHA256SUMS` for the installer and zip |
| `tools/TimeGuard.Packaging` | Builds `payload.zip` with `manifest.json` and file SHA-256 hashes and plain zip archives without external utilities |

## Key Flows

### Time Accounting and Enforcement

1. The agent in the child session sends telemetry: foreground application path, its SHA-256,
   optional process PID and screen-lock flag. The report is bound to the sender's session and
   does not require PIN. Old agents without PID are classified only by explicit rules, without
   inheritance.
2. The service builds a snapshot every 5 seconds: child sessions, processes, fresh agent
   reports. If no fresh report exists for more than 15 seconds, fallback accounting based on
   running tracked applications is enabled; a locked screen suspends accounting.
3. `UsageTickProcessor` builds `ProcessStatusResolver` from current settings and the snapshot.
   The resolver checks the parent (PID, session, start time) and inherits unlimited status only
   from an explicit `Unlimited` rule with `SameFolder` or `AllDescendants`; the process's own
   rule takes precedence over inheritance, and explicit `Normal` blocks it. Default system rules
   and protected paths are not a source; parent termination breaks the chain. During an active
   control pause the tick does not charge time or enforce rules and accumulates pause duration;
   "unlimited today" raises the effective limit to 24 hours and removes exhaustion while keeping
   application bans and time accounting.
4. `UsageTickPlanner`, `EnforcementPlanner`, `ProcessTreePlanner` and enforcement protection use
   the effective status from the resolver. An inherited unlimited helper does not consume time,
   is not closed on limit exhaustion and is skipped when closing the tree; an explicitly
   forbidden helper of an unlimited parent is still closed. `RuntimeState` changes state in
   memory; `state.json` is written every 10 seconds and on service stop, not on every tick.
5. When the limit is exhausted or a forbidden application starts, `EnforcementCoordinator` sends
   `WM_CLOSE`. Session 0 cannot see windows of another session, so closing is performed by the
   `TimeGuardSvc.exe --close-windows <pid>` helper in the user session.
6. If a window does not close within 3 seconds, the process tree is terminated based on the
   current snapshot. `ProtectedProcessPolicy` excludes system processes, the service, foreign
   sessions, unlimited applications (including inherited helpers) and the agent itself.

### IPC and Data Storage

- The service opens the `TimeGuard.Service` named pipe with a restricted ACL. After the first
  frame the client is identified: name, SID, session and administrator flag.
- Access levels: `Authenticated` (status, telemetry, extra-time request),
  `AdministratorOrPin` (change settings, rules, PIN, Telegram) and `Administrator` (PIN change,
  all update status/check/auto-check commands). Failed PIN attempts are counted by the service
  and locked with state persisted across restarts.
- The agent and application keep a persistent connection with reconnect; CLI and installer send
  one request per connection.
- `AddRuleRequest` and `IpcRuleSnapshot` carry `ChildInheritance` (old clients without the field
  get `None`); `AddRuleCommandHandler` accepts explicit `Normal` as a "do not inherit"
  exception. `IpcApplicationsProvider` returns `IpcApplicationSnapshot` with the original
  `Status` plus additive `EffectiveStatus`, `HasOwnRule`, `ChildInheritance` and
  `InheritedFromPath`, and recomputes effective status and links on every request from current
  rules, so changing or removing a rule is immediately reflected in the UI. Telegram excludes
  running inherited helpers from application lists.
- Update commands return only public release metadata and verified download instructions in
  `IpcUpdateStatusSnapshot`; no secrets are included. The application snapshots
  `update-status` while the section is open; manual checks and auto-check changes are sent only
  by an administrator.
- All changes to `settings.json`, `state.json`, `pin.json`, `telegram.json`,
  `telegram-notifications.json`, `extra-time-requests.json` and `update-state.json` go through
  service stores. Writes are atomic: temporary file, flush to disk and replace. A corrupted file
  is saved as a backup, the service restores the default and logs a warning without blocking
  startup.

### Agent and Supervisor

- The agent starts in an interactive child session and does not start in an administrator
  session or session 0. A single instance per session is protected by a named mutex.
- Every 5 seconds `AgentSupervisor` finds child sessions, checks the installed
  `TimeGuard.App.exe` and processes with the same name from another path. A hung agent without
  fresh telemetry for more than 30 seconds is terminated and restarted; a foreign instance is
  terminated and the installed one is not started while the foreign one lives. Retry launches
  are limited by backoff.
- The agent path is passed into rules as protected: the agent is always unlimited, does not
  consume child time and is not closed by enforcement.

### Telegram

- Bot settings and requests are stored only in the service. `TelegramBotWorker` validates the
  token through `getMe`, registers the command menu (`setMyCommands`: `/status`, `/today`,
  `/week`, `/limits`, `/apps`, `/help`), bot description and short description
  (`setMyDescription`, `setMyShortDescription`), then performs long polling `getUpdates` with
  offset acknowledgement and exponential backoff 1→60 seconds. Profile setup errors are logged
  without the token and do not block polling.
- Chat linking uses a one-time code for 10 minutes with the selected role (parent or observer);
  up to four chats can be linked. Commands and status reads are accepted from any linked chat
  for the current token, while request approval, `/bonus`, `/pause`, `/resume` and action buttons
  are accepted only from a parent chat. Notifications and test messages go to all linked chats;
  a request card goes to parents with buttons and to observers without buttons, and is updated
  in all chats after a decision.
- `TelegramBotService` stores long-polling state for the UI (`Stopped`/`Starting`/`Active`/
  `Error`), last successful `getUpdates` time, last polling error with time and the command list;
  `TelegramTestMessageService` sends a test message through the `PinProtected` IPC command
  `send-telegram-test-message` and does not expose the token.
- While open, the Telegram section periodically refreshes its snapshot through
  `TelegramSettingsPoller` (independently of token and pairing-code checks), so a late long
  polling error becomes visible in the UI; unfinished notification edits are not overwritten.
- An extra-time request lives for 10 minutes, only one request is active at a time and at most
  three are accepted per hour. The request card shows the requester, minutes, remainder/limit,
  forecast after approval and waiting deadline; buttons approve the requested amount, quickly
  grant +15/+30/+60 minutes, allow a custom amount through "Other" or reject. Approval
  idempotently adds time exactly once; after a decision or child cancellation through IPC, the
  message is edited preserving context and without buttons. The child window shows a countdown,
  cancel button and clear rejection/expiry result. Local extra-time grants cancel pending
  requests.
- `TelegramNotificationWorker` periodically checks proactive notification conditions: remaining
  time thresholds, limit exhaustion, evening summary at the configured local time and attempts
  to launch forbidden applications from `EnforcementCoordinator`. Notification settings are
  stored in `telegram.json` and changed through `PinProtected` IPC; send markers for the logical
  day are stored in `telegram-notifications.json`, so a service restart does not resend
  messages. A send failure does not mark the event as sent and is retried on the next step.
- Linked chats support `/help`, `/status`, `/today`, `/week`, `/limits`, `/apps`, `/bonus`,
  `/pause`, `/resume` and `/start`; `/status`, `/today`, `/week` and `/apps` are sent as a
  single 720 px-wide image card with large mobile typography, progress bars, shares and a
  forecast block, an HTML caption and inline buttons; `/limits` is text. The remaining-time
  exhaustion forecast and today's usage comparison with the average are calculated by the pure
  `UsageForecastCalculator` in `TimeGuard.Core` (without Telegram or Windows API dependencies).
  Buttons under the card are "Refresh", "Today", "Week" and "Applications"; navigation
  callbacks edit the same message (`editMessageMedia` for an image card or `editMessageText`
  for text), create no new messages and always answer through `answerCallbackQuery`. Before
  generating a card a `sendChatAction("typing")` request is sent; link previews are disabled;
  `message is not modified` is treated as a successful update; text and captions are trimmed to
  the 4096/1024 limits while preserving HTML tags and entities. Texts use `parse_mode=HTML`:
  `TelegramMessageFormatter` escapes dynamic values, adds emoji, progress bars, percentages and
  time to reset. The network is used only by background service components; the token is
  redacted in errors and logs.

### Update Checks and In-App Installation

- The service checks for updates at startup when no successful check exists for the current
  local calendar day, and then in the first day after the local calendar date changes. A failed
  check is retried after one hour while automatic checks are enabled. Automatic checks are
  enabled by default and controlled by `AutoCheckForUpdates` (`autoCheckForUpdates` in
  `settings.json`); a manual check can be requested at any time. `UpdateCheckService`
  serializes checks (single-flight), ignores
  future timestamps left by clock changes where appropriate and persists results in
  `update-state.json`.
- `GitHubUpdateClient` requests releases of the fixed repository `TimeGuardOSS/TimeGuard` over
  HTTPS with `User-Agent: TimeGuardSvc/<version>`. Redirects are followed manually only to
  allow-listed GitHub hosts, requests have a timeout and responses are size-limited.
  `UpdateReleaseSelector` selects the highest stable release newer than the installed version,
  ignoring drafts, prereleases, non-SemVer tags and build metadata, matches the exact installer
  asset `TimeGuard-Setup-<version>-win-x64.exe` when present and treats `SHA256SUMS` as
  optional; a missing installer or checksum produces a manual-fallback selection. The checksum
  manifest is parsed with `Sha256ChecksumManifest`; download or parse failures degrade to
  manual fallback rather than accepting an unverified installer.
- The service stores only release metadata and an installer URL/size/SHA-256 when both the
  installer and its verified manifest entry are available; otherwise it stores only the release
  page URL so the application offers manual download. When the status is up to date, the
  snapshot exposes no download URL or release page. The update section refreshes the status
  through `update-status` while active, requests manual checks through `check-for-updates` and
  toggles automatic checks through `set-update-auto-check`; the section is absent for child
  sessions and those IPC commands are administrator-only.
- For an auto-installable update, `SettingsUpdatesViewModel` downloads the installer with
  `HttpUpdateDownloader`, reports progress and supports cancellation. The downloader accepts only
  HTTPS release URLs under `https://github.com/TimeGuardOSS/TimeGuard/releases/download/`,
  follows only allow-listed GitHub redirect hosts, enforces redirect, size and path rules,
  streams to a `.part` file next to the destination and deletes the partial file on error or
  cancellation. `WindowsUpdateFileStore` keeps files under `%LOCALAPPDATA%\TimeGuard\Updates`,
  validates filenames and root containment and removes old downloads on startup or before a new
  download.
- After download, `WindowsUpdateFileVerifier` computes the file SHA-256 and compares it with
  the manifest hash; a mismatch deletes the file and fails without launching anything. The same
  verification is repeated immediately before the elevated launch, including when a previously
  downloaded file is reused after UAC cancellation. `WindowsUpdateInstallerLauncher` starts the
  installer with `UseShellExecute` and `Verb = "runas"` without extra arguments; UAC cancellation
  (`Win32Exception` 1223) is reported as a cancelled operation and keeps the verified file for
  retry. After a successful launch the application shuts down so the installer wizard can stop
  the service and agent, replace files, restart the service and preserve
  `%ProgramData%\TimeGuard`.
- The same setup wizard is used for manual updates. `build.ps1` writes `SHA256SUMS` for the
  installer and zip, and the release workflow attaches the installer, zip and checksum file to
  the GitHub Release.

### Installation, Update and Uninstallation

- The installer contains a built-in payload with a version manifest and file SHA-256 hashes.
  Steps: extract payload, prepare the existing installation, copy files, apply ACLs, register
  the service, start it, create shortcuts, write Apps & Features, optionally set PIN through
  IPC. On error or cancellation `InstallationRollback` reverts created changes.
- An update over an installed version stops the service and agent, replaces files, updates
  existing service parameters and preserves `%ProgramData%\TimeGuard`. Setup asks agent
  processes from the installation directory to exit normally through a system-wide named
  event scoped to that directory, waits up to five seconds and forces termination only for
  processes that do not exit. The event is created only for the stop operation; only
  administrators and SYSTEM can signal it, while authenticated users can open it for waiting.
  Older agents that do not observe the event still use the forced fallback.
- The service is registered under `LocalSystem` with automatic start and recovery policy:
  restart after 5, 10, 30, 60, 120 and 300 seconds, reset counter daily; SCM repeats the last
  action indefinitely. The service DACL does not allow a standard user to control it.
- The uninstaller stops and removes the service, requests graceful exit of agent processes
  from the installation directory (with forced termination as fallback), removes shortcuts and
  the registry entry, optionally deletes data and schedules removal of the installation
  directory after its own exit.
- `build.ps1` and `build.sh` publish the service, application, CLI and uninstaller as
  self-contained `win-x64`, build the payload, the installer with a UAC manifest and the zip
  archive for script installation; `build.ps1` also writes `SHA256SUMS`. Pushing a
  `vMAJOR.MINOR.PATCH` tag runs tests, builds artifacts and publishes a GitHub Release with the
  installer, zip and `SHA256SUMS`.

## Architecture Change Rules

- Do not put multiple responsibilities in one file; split a growing file by responsibility and
  move pure algorithms into Core.
- Do not call Windows API, file I/O, network or UI from Core; do not put business logic into
  code-behind or IPC handlers.
- Read any limits, reset hour, paths, thresholds and rules from settings; constants are allowed
  only as defaults.
- Add new IPC requests and responses to `TimeGuard.Ipc` and handlers to the service; contracts
  must remain backward compatible within the protocol version.
- Isolate Windows API in `*NativeMethods` and adapters behind interfaces; verify behavior that
  cannot be tested on Linux on a Windows VM using an explicit scenario.
- When the project graph changes, update `tests/TimeGuard.Architecture.Tests` and this document.
  The test checks the exact `src/` reference graph, absence of cycles and Core restrictions
  (`System.IO`, Windows API, P/Invoke, network, UI and forbidden namespaces).
- Cover every module with tests where Windows API is not required; for Windows-dependent parts
  verify adapters through seam interfaces and VM scenarios.
