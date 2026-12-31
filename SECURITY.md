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
personal data or production logs.

## Security Model and Scope

TimeGuard is designed to restrict standard (non-administrator) users on a Windows PC. It is not
a security boundary against local administrators:

- Administrator accounts are not restricted and the agent does not run in administrator
  sessions.
- A local administrator can stop or remove the service, modify application files and edit data
  in `C:\ProgramData\TimeGuard`.
- There is no full screen lock; enforcement closes tracked applications and blocks them from
  launching while unlimited applications keep working.
- The application has no cloud synchronization. The optional Telegram bot is the only remote
  interaction and requires a user-supplied token and linked chat.
- Released binaries are not code-signed. SmartScreen or antivirus warnings are a known
  limitation, not a vulnerability by themselves.

In scope are issues such as privilege escalation from a standard user, bypassing time limits or
application rules as a standard user, bypassing PIN protection, unauthorized changes to
settings or data, disclosure of PINs, Telegram tokens or chat IDs through IPC, the UI or logs,
and arbitrary code execution in the service.

Out of scope are actions that require local administrator rights, physical access or compromise
of the user's Telegram account, as well as expected limitations documented in
[README.md](README.md) and [ROADMAP.md](ROADMAP.md).

## Handling

Reports are reviewed on a best-effort basis. Please allow time for investigation and a fix
before public disclosure. Credit can be included in the release notes if desired.
