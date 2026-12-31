# Скрипты TimeGuard

`install-service.ps1` и `uninstall-service.ps1` предназначены для ручной регистрации и
удаления службы `TimeGuardSvc` по уже опубликованному бинарнику. Они не устанавливают
приложение, ярлыки и ACL каталогов. Для обычной установки, обновления и удаления используйте
`TimeGuard-Setup-<версия>-win-x64.exe` и деинсталлятор — см. [README.ru.md](../README.ru.md)
и [README.md](../README.md).

## Требования

- Windows 10 IoT Enterprise LTSC 2021 x64 или Windows 11 x64.
- PowerShell 5.1 или PowerShell 7, запуск от имени администратора.
- Для публикации службы — .NET SDK:

  ```powershell
  dotnet publish src\TimeGuard.Service -c Release -r win-x64
  ```

  По умолчанию `install-service.ps1` ищет `TimeGuardSvc.exe` здесь:

  ```text
  src\TimeGuard.Service\bin\Release\net10.0-windows\win-x64\publish\TimeGuardSvc.exe
  ```

  Другой путь передаётся параметром `-BinaryPath`.

## `install-service.ps1`

Регистрирует службу в SCM:

- учётная запись `LocalSystem`, автозапуск (`start= auto`);
- восстановление после сбоя: перезапуск через 5, 10, 30, 60, 120 и 300 секунд, сброс
  счётчика раз в сутки (`reset=86400`) и `failureflag=1`; если сбоев больше, чем действий
  в списке, SCM бессрочно повторяет последнее действие — перезапуск каждые 300 секунд;
- запускает службу, если не указан `-NoStart`.

Повторная установка поверх существующей службы запрещена: сначала выполните
`uninstall-service.ps1`.

Параметры:

| Параметр | Назначение |
| --- | --- |
| `-ServiceName` | Имя службы, по умолчанию `TimeGuardSvc` |
| `-DisplayName` | Отображаемое имя, по умолчанию `TimeGuard Service` |
| `-Description` | Описание службы |
| `-BinaryPath` | Полный путь к `TimeGuardSvc.exe` |
| `-NoStart` | Зарегистрировать службу без запуска |

## `uninstall-service.ps1`

Останавливает службу (ожидание до 30 секунд) и удаляет её через `sc.exe delete`. Каталог
`%ProgramData%\TimeGuard` с настройками, статистикой, PIN и логами не удаляется.

Параметр: `-ServiceName` — имя службы, по умолчанию `TimeGuardSvc`.
