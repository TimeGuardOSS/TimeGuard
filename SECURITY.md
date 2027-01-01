# Security Policy

## Supported Versions

Security fixes target the latest public release and the current `main` branch.

| Version | Supported |
| --- | --- |
| 3.x | Yes |
| < 3.0.0 | No (private legacy line) |

## Reporting a Vulnerability

Prefer GitHub private vulnerability reporting: open the repository's **Security** tab and use
**Report a vulnerability**. Do not open a public issue, discussion or pull request containing
exploit details.

Include the affected version, steps to reproduce, observed impact and any suggested mitigation.
Use test data only. Never send real PINs, Telegram tokens, chat IDs, passwords, private keys,
personal data or production logs. For update-related reports, include the release version and
the relevant manifest or asset name, not a full local directory listing.

## Security Model and Scope

TimeGuard is designed to restrict standard (non-administrator) users on a Windows PC. It is not
a security boundary against local administrators:

- Administrator accounts are not restricted and the agent does not run in administrator
  sessions.
- A local administrator can stop or remove the service, modify application files and edit data
  in `C:\ProgramData\TimeGuard`.
- There is no full screen lock; enforcement closes tracked applications and blocks them from
  launching while unlimited applications keep working.
- The application has no cloud synchronization. Remote interactions are the optional Telegram
  bot, which requires a user-supplied token and linked chat, and the daily GitHub Releases
  update check, which can be disabled in settings. Update checks use the fixed public
  repository `TimeGuardOSS/TimeGuard` and an allow-listed HTTPS host set; update downloads are
  accepted only from that release namespace and trusted GitHub redirect hosts.
- Graceful agent shutdown during installation, update and uninstallation uses a system-wide
  named event scoped to the installation directory. Only administrators and SYSTEM can signal
  it; standard users can only open it with wait access. The event is created only while setup
  is stopping agents, is reset before setup closes it so a surviving waiter cannot keep it
  signaled, and contains no secrets or commands.
- Update installation requires an administrator and UAC confirmation. The installer must match
  the SHA-256 checksum from the release `SHA256SUMS` manifest, and the file is verified again
  immediately before the elevated launch. Missing or invalid checksum metadata degrades to a
  manual release-page link, never to an unverified installer launch.
- Released binaries are not code-signed. SmartScreen or antivirus warnings are a known
  limitation, not a vulnerability by themselves. SHA-256 verification protects against a
  corrupted or substituted download in transit, but not against compromise of the GitHub
  repository or release account.

In scope are issues such as privilege escalation from a standard user, bypassing time limits or
application rules as a standard user, bypassing PIN protection, unauthorized changes to
settings or data, disclosure of PINs, Telegram tokens or chat IDs through IPC, the UI or logs,
bypassing update verification or launching an unverified installer, and arbitrary code
execution in the service.

Out of scope are actions that require local administrator rights, physical access, compromise
of the user's Telegram account or compromise of the GitHub repository or release account, as
well as expected limitations documented in [README.md](README.md) and [ROADMAP.md](ROADMAP.md).

## Handling

Reports are reviewed on a best-effort basis. Please allow time for investigation and a fix
before public disclosure. Credit can be included in the release notes if desired.
