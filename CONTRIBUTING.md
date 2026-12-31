# Contributing to TimeGuard

Thank you for considering a contribution. TimeGuard is a Windows parental control application
written in C# / .NET 10 + WPF.

## Before You Start

- Open an issue before starting a large change so the approach can be discussed first.
- Report security vulnerabilities privately as described in [SECURITY.md](SECURITY.md); do not
  open a public issue with exploit details.
- Do not include real PINs, Telegram tokens, chat IDs, credentials, personal data or local
  machine paths in issues, pull requests, tests, logs or screenshots.

## Language Policy

English is the working language of the repository:

- all commits and tag messages;
- code comments and XML documentation;
- documentation, test names, test messages and log messages;
- issue and pull request descriptions, review comments and release notes.

Do not add new Russian text. Existing Russian comments and legacy text should be translated when
the relevant file is substantially edited, without mixing translation with unrelated changes.
The existing Russian UI and CLI strings may remain until a dedicated localization change; do not
translate them as part of an unrelated fix. Localized user documentation such as
[README.ru.md](README.ru.md) is allowed as a translation of the English source.

## Development Environment

- Windows 10/11 x64.
- .NET 10 SDK.
- Windows PowerShell 5.1 or PowerShell 7 for build and packaging scripts.

The WPF application and Windows service must be built and verified on Windows. The core library
targets .NET and is covered by cross-platform unit tests, but a full solution build requires
Windows.

## Build and Test

From the repository root:

```powershell
dotnet build TimeGuard.sln
dotnet test TimeGuard.sln
```

Run the architecture tests as part of the normal test command. If you change packaging or the
installer, also build release artifacts and verify their contents:

```powershell
.\build.ps1 -Version 3.0.0
```

See [scripts/README.md](scripts/README.md) for manual service registration scripts.

## Architecture and Coding Guidelines

- Keep business logic separate from Windows API, storage, IPC and UI code.
- Keep one file focused on one responsibility; see [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)
  for module boundaries and dependency rules.
- Do not guess Windows API behavior. Verify Windows-specific changes on Windows and state
  clearly in the pull request what was verified.
- Verify UI changes on Windows and attach screenshots outside the repository; do not commit
  screenshots containing personal data.
- Add or update tests for behavior changes. An architecture test failure is a code issue, not a
  reason to weaken the test.
- Do not commit generated files, `bin/`, `obj/`, `artifacts/`, `.local/` or secrets.

## Local-Only Files

The repository ignores `/.local/` for local development notes and machine-specific tooling. If
`.local/AGENTS.md` exists, read it before making changes. Local instructions may add environment
details, but they must not override the security, secret-handling or product rules in this
repository. Never force-add `.local/` (`git add -f`).

## Commits and Pull Requests

- Use separate, focused commits for logical changes.
- Use Conventional Commits with an English description, for example `feat(core): add ...`,
  `fix(app): ...` or `docs: ...`.
- Include only source files, tests and documentation in commits. Do not use `git add -A`
  blindly; review the staged file list first.
- Keep the pull request focused. Describe behavior changes, verification performed and any
  known limitations.
- Do not force-push or rewrite shared history.
- Update documentation when behavior, settings, IPC, CLI or installation changes.

## License

By contributing, you agree that your contributions are provided under the
[MIT License](LICENSE), the same license as the rest of the project.
