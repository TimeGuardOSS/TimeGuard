#!/bin/sh
# Собирает установщик TimeGuard-Setup-<версия>-win-x64.exe (основной артефакт)
# и архив TimeGuard-<версия>-win-x64.zip (прежний способ установки скриптами).
# Использует только dotnet SDK; скрипт совместим с POSIX sh (Linux, WSL, macOS).
set -eu

VERSION="${1:-1.0.0}"
ROOT="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"

fail() {
    echo "Ошибка сборки: $*" >&2
    exit 1
}

case "$VERSION" in
    ''|.|..|-*|*[!A-Za-z0-9._-]*)
        fail "недопустимая версия '$VERSION'. Разрешены латинские буквы, цифры, точка, дефис и подчёркивание."
        ;;
esac

command -v dotnet >/dev/null 2>&1 || fail "dotnet не найден в PATH. Установите .NET SDK."

README="$ROOT/README.md"
README_RU="$ROOT/README.ru.md"
LICENSE="$ROOT/LICENSE"
for doc in "$README" "$README_RU" "$LICENSE"; do
    test -f "$doc" || fail "required release document not found: $doc"
done

for name in install.ps1 uninstall.ps1 InstallerCommon.ps1; do
    test -f "$ROOT/installer/$name" || fail "не найден файл установщика: $ROOT/installer/$name"
done

ARTIFACTS="$ROOT/artifacts"
STAGE="$ARTIFACTS/stage"
TOOLS_STAGE="$ARTIFACTS/stage-tools"
APP_DIR="$STAGE/app"
CLI_DIR="$TOOLS_STAGE/cli"
UNINSTALLER_DIR="$TOOLS_STAGE/uninstaller"
SETUP_DIR="$TOOLS_STAGE/setup"
PACKAGING_DIR="$TOOLS_STAGE/packaging"
PAYLOAD_ZIP="$TOOLS_STAGE/payload.zip"
SETUP_EXE="$ARTIFACTS/TimeGuard-Setup-$VERSION-win-x64.exe"
LEGACY_ZIP="$ARTIFACTS/TimeGuard-$VERSION-win-x64.zip"

rm -rf "$STAGE" "$TOOLS_STAGE"
mkdir -p "$APP_DIR" "$CLI_DIR" "$UNINSTALLER_DIR" "$SETUP_DIR" "$PACKAGING_DIR"

publish() {
    dotnet publish "$@" --nologo -v minimal || fail "dotnet publish завершился с ошибкой."
}

echo "== Сборка приложений TimeGuard (версия $VERSION, win-x64) =="
publish "$ROOT/src/TimeGuard.Service/TimeGuard.Service.csproj" \
    -c Release -r win-x64 --self-contained true "-p:Version=$VERSION" -o "$APP_DIR"
publish "$ROOT/src/TimeGuard.App/TimeGuard.App.csproj" \
    -c Release -r win-x64 --self-contained true "-p:Version=$VERSION" -o "$APP_DIR"
publish "$ROOT/src/TimeGuard.Cli/TimeGuard.Cli.csproj" \
    -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true \
    "-p:Version=$VERSION" -o "$CLI_DIR"
test -f "$CLI_DIR/TimeGuardCli.exe" || fail "не найден опубликованный CLI."
cp "$CLI_DIR/TimeGuardCli.exe" "$APP_DIR/TimeGuardCli.exe"

echo "== Сборка деинсталлятора =="
publish "$ROOT/src/TimeGuard.Uninstaller/TimeGuard.Uninstaller.csproj" \
    -c Release -r win-x64 --self-contained true "-p:Version=$VERSION" -o "$UNINSTALLER_DIR"
test -f "$UNINSTALLER_DIR/TimeGuardUninstall.exe" || fail "не найден опубликованный деинсталлятор."
cp "$UNINSTALLER_DIR/TimeGuardUninstall.exe" "$APP_DIR/TimeGuardUninstall.exe"

for fileName in TimeGuardSvc.exe TimeGuard.App.exe TimeGuardCli.exe TimeGuardUninstall.exe coreclr.dll hostfxr.dll; do
    test -f "$APP_DIR/$fileName" || fail "в каталоге публикации отсутствует обязательный файл: $fileName"
done

cp "$README" "$APP_DIR/README.md"
cp "$README_RU" "$APP_DIR/README.ru.md"
cp "$LICENSE" "$APP_DIR/LICENSE"

echo "== Упаковка payload и прежнего архива =="
dotnet build "$ROOT/tools/TimeGuard.Packaging/TimeGuard.Packaging.csproj" \
    -c Release -o "$PACKAGING_DIR" --nologo -v minimal || fail "сборка средства упаковки не удалась."
PACKAGER="$PACKAGING_DIR/TimeGuard.Packaging.dll"
dotnet "$PACKAGER" payload --app "$APP_DIR" --version "$VERSION" --output "$PAYLOAD_ZIP"
test -f "$PAYLOAD_ZIP" || fail "payload.zip не создан."

for name in install.ps1 uninstall.ps1 InstallerCommon.ps1; do
    cp "$ROOT/installer/$name" "$STAGE/$name"
done
cp "$README" "$STAGE/README.md"
cp "$README_RU" "$STAGE/README.ru.md"
cp "$LICENSE" "$STAGE/LICENSE"
dotnet "$PACKAGER" archive --source "$STAGE" --output "$LEGACY_ZIP"

echo "== Сборка самодостаточного установщика =="
publish "$ROOT/src/TimeGuard.Setup/TimeGuard.Setup.csproj" \
    -c Release -r win-x64 --self-contained true \
    "-p:Version=$VERSION" "-p:PayloadZipPath=$PAYLOAD_ZIP" -o "$SETUP_DIR"
test -f "$SETUP_DIR/TimeGuardSetup.exe" || fail "не найден опубликованный установщик TimeGuardSetup.exe."
cp "$SETUP_DIR/TimeGuardSetup.exe" "$SETUP_EXE"
test -s "$SETUP_EXE" || fail "установщик пуст: $SETUP_EXE"

rm -rf "$STAGE" "$TOOLS_STAGE"

echo "Установщик создан: $SETUP_EXE"
echo "Архив создан:      $LEGACY_ZIP"
