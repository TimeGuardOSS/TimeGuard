# AGENTS.md — Agent Guide

## Documents

- [README.md](README.md) — user guide and product limitations (English).
- [README.ru.md](README.ru.md) — complete Russian user guide.
- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) — module boundaries and code rules.
- [ROADMAP.md](ROADMAP.md) — current state and agreed open tasks only.
- [CONTRIBUTING.md](CONTRIBUTING.md) — development setup and contribution rules.
- [SECURITY.md](SECURITY.md) — vulnerability reporting and security model.
- [scripts/README.md](scripts/README.md) — manual service installation and removal.

Do not append completed tasks to ROADMAP: history stays in git and GitHub Releases.

## Local-only files

- `.local/` is ignored by git and must never be committed.
- If `.local/AGENTS.md` exists, read and follow it before making changes. Local instructions
  may add environment details, but they must not override the security, secret-handling or
  product-invariant rules in this file. Do not copy local-only contents into tracked files.

## Language Policy

English is the working language of the repository. All of the following must be written in English:

- commit messages and tag messages;
- code comments and XML documentation;
- documentation, test names, test messages and log messages;
- issue and pull request descriptions, code review comments and release notes.

Do not add new Russian text to code, comments, commits or documentation. Existing Russian
comments and legacy Russian text should be translated when the relevant file is substantially
edited, but translation must not be mixed with unrelated code changes. Existing Russian UI and
CLI strings are part of the current product and may remain until a dedicated localization
change. Localized user documentation, such as `README.ru.md`, is allowed as a translation of
the English source. Communication with the user may use the user's language.

## Environment and Checks

- Supported platforms are Windows 10 IoT Enterprise LTSC 2021 x64 and Windows 11 x64.
  The stack is C# / .NET 10 + WPF.
- Build and test on Windows: `dotnet build TimeGuard.sln` and `dotnet test TimeGuard.sln`.
- If the current environment has no .NET SDK, use a Windows machine or Windows CI. Do not invent
  Windows API behavior; mark anything not verified on Windows as requiring verification.
- Before committing code changes: run `git status`, build the solution and run the tests.
  Never commit if the build or tests fail.
- For documentation-only changes, `git diff --check`, link/anchor checks and fact checks are
  sufficient; Windows build and tests are not required.
- When changing the UI, verify it on Windows and attach screenshots of the affected UI to the
  report. Store screenshots outside the repository and never commit them. Explicitly mark
  anything not verified visually.

## Working Rules

1. Work only with TimeGuard files. Merge changes only after required checks pass. Do not
   force-push or rewrite published history.
2. Write commits, comments and documentation in English as described in the Language Policy.
3. After each logical step, create a separate commit using Conventional Commits (`feat(core):`,
   `fix(...)`, `docs:`), with an English description. Include only source files, tests and
   documentation. Keep `bin/`, `obj/`, build artifacts, secrets and local files out of git.
   Never use `git add -A` blindly.
4. Never commit secrets or private data: credentials, passwords, PINs, Telegram tokens, chat
   IDs, private keys, remote connection details, local environment files or screenshots
   containing personal data. Do not write PINs, Telegram tokens or chat IDs to logs or return
   them through IPC or the UI.
5. Keep business logic separate from Windows API, storage, IPC and UI code; one file should
   have one responsibility. See `docs/ARCHITECTURE.md` for details.
6. Do not expand the task or change the plan without explicit user approval; propose and
   justify plan changes first.

## Product Invariants

- Only Windows 10 IoT Enterprise LTSC 2021 x64 and Windows 11 x64 are supported.
- There is no full screen lock: when the limit is exhausted, only tracked applications are
  closed and blocked from launching; unlimited applications keep working.
- Administrators are not restricted and the agent does not run in their sessions. A local
  administrator can modify the service, files and data.
- Limits, reset hour, rules and warning thresholds come from settings; 3 hours and 04:00 are
  only defaults.
- PIN is stored only as a PBKDF2 hash with an attempt limit; there is no PIN recovery. Never
  write PINs, the Telegram token or chat IDs to logs or return them through IPC or the UI.
- There is no cloud sync. The only remote interactions are optional requests through a
  Telegram bot and the daily GitHub Releases update check from the fixed `TimeGuardOSS/TimeGuard`
  repository, which can be disabled in settings. Update downloads must come from allow-listed
  HTTPS GitHub hosts, match the `SHA256SUMS` checksum, be re-verified immediately before the
  elevated launch, and never start an unverified installer. Update UI and IPC commands are
  administrator-only; installation requires administrator rights and UAC confirmation.

## Releases and Versioning

A release is a signed annotated tag `vMAJOR.MINOR.PATCH` (SemVer 2.0.0) in `origin`. Pushing
the tag runs `.github/workflows/release.yml`: it validates the tag format and that the tag is
on `main`, runs tests, builds `TimeGuard-Setup-<version>-win-x64.exe`,
`TimeGuard-<version>-win-x64.zip` and `SHA256SUMS` on `windows-latest`, and publishes a GitHub
Release.

- One release per completed task with `feat`/`fix`/`perf` commits and green checks;
  `docs`/`test`/`refactor`/`chore`/`ci`/`build`/`style` commits do not trigger a release.
- `feat` → `MINOR`; `fix`/`perf` → `PATCH`; incompatible changes (`!`/`BREAKING CHANGE`,
  changes to settings/state/IPC/CLI formats or behavior) → `MAJOR`; the highest type wins.
- The first release without tags is `v1.0.0`, unless the maintainer explicitly specifies
  another starting version for a migrated release history; artifact names omit the `v` prefix.

1. Run checks and ensure the release branch is up to date.
2. Run `git fetch --tags origin`; find the latest tag with
   `git tag --list 'v*' --sort=-v:refname | head -n 1`; calculate the next version.
3. Create `git tag -s vX.Y.Z -m "TimeGuard X.Y.Z"` (never use `-f`) and push
   `git push origin vX.Y.Z`.
4. Verify the workflow and GitHub Release. If Actions is unavailable or fails, build artifacts
   manually on Windows (`build.ps1 -Version X.Y.Z`) and, when GitHub API access is available,
   create the Release with `gh release create`; otherwise report that publication must be done
   manually. Never delete or rename a pushed tag; fix errors with a new `PATCH` release.
