# Дистрибуция

Релиз `0.7.1` опубликован на GitHub, в пакетных каналах пока `0.7.0`. Сборки не подписаны, поэтому Windows SmartScreen может предупреждать о неизвестном издателе. Контрольные суммы везде берутся из `update.json` и страницы релиза.

## Scoop

Бакет: [Huivsky/scoop-ducktape](https://github.com/Huivsky/scoop-ducktape).

```powershell
scoop bucket add ducktape https://github.com/Huivsky/scoop-ducktape
scoop install ducktape
```

Исходный манифест лежит в `packaging/scoop/ducktape.json`, копия для Scoop находится в `bucket/ducktape.json` репозитория бакета. Установщик запускается тихо с параметрами `/S /NoDesktop /NoAutoStart /NoLaunch /DIR=$dir /managed scoop`. Удаление выполняет `DuckTapeUninstall.exe /quiet`. `checkver` и `autoupdate` настроены на GitHub Releases и `update.json`. Обновление установленной копии: `scoop update ducktape`.

## WinGet

Манифест: `packaging/winget/0.7.0`, идентификатор пакета `Hoovsky.DuckTape`.

Отправлен PR: [microsoft/winget-pkgs#518725](https://github.com/microsoft/winget-pkgs/pull/518725). Автоматическая проверка пройдена, PR ждёт одобрения модератора. До его вливания команда `winget install Hoovsky.DuckTape` не работает. После вливания установка будет такой:

```powershell
winget install Hoovsky.DuckTape
```

Тихая установка использует `/S /NoDesktop /NoAutoStart /NoLaunch /managed winget`, без автозапуска и ярлыка на рабочем столе. Обновление установленной копии: `winget upgrade Hoovsky.DuckTape`.

## Chocolatey

Исходники пакета: `packaging/chocolatey/ducktape`.

```powershell
choco pack packaging\chocolatey\ducktape\ducktape.nuspec --outputdirectory dist
choco apikey add --source https://push.chocolatey.org/ --key <API-ключ>
choco push dist\ducktape.0.7.0.nupkg --source https://push.chocolatey.org/
```

Пакет скачивает установщик из GitHub Release и проверяет SHA-256. Тихая установка использует `/S /NoDesktop /NoAutoStart /NoLaunch /managed chocolatey`. Обновление установленной копии: `choco upgrade ducktape`. Пакет `ducktape 0.7.0` опубликован в [community.chocolatey.org](https://community.chocolatey.org/packages/ducktape/0.7.0), установка: `choco install ducktape`. Для следующих публикаций нужен аккаунт на [community.chocolatey.org](https://community.chocolatey.org/) и API-ключ из личного кабинета.

## Пакетные менеджеры и самообновление

Ключ установщика `/managed <id>` пишет в папку установки маркер `DuckTape.managed` с идентификатором `scoop`, `winget` или `chocolatey`. Приложение считает такую копию управляемой: не запускает встроенный установщик обновлений и автоматическую установку после загрузки, а показывает команду обновления своего менеджера. Обычный установщик без `/managed` удаляет маркер, поэтому ручная установка поверх управляемой копии снова включает самообновление.

Установщик `0.7.1` этот ключ поддерживает. Пакеты `0.7.0` в каналах пока ссылаются на старый установщик и его игнорируют, поэтому уже установленные из них копии `0.7.0` по-прежнему могут самообновляться в обход менеджера. Флаги `/managed` добавлены в манифесты `packaging/*`, а `tools/update-distribution.ps1` сохраняет их при обновлении версии. После обновления пакетов до `0.7.1` защита заработает и в каналах.

## Новый релиз

1. Поднять `<Version>` в `src/DuckTape/DuckTape.csproj`, добавить заметки в `tools/update-notes.json`, собрать установщик и `update.json`, опубликовать GitHub Release с тегом `v<версия>`.
2. Обновить манифесты одной командой:

   ```powershell
   pwsh -NoProfile -File tools\update-distribution.ps1
   ```

   Скрипт читает версию из проекта, берёт SHA-256 из `update.json` опубликованного релиза (можно передать локальный файл через `-UpdateManifestPath` или хеш через `-Sha256`) и обновляет Scoop, Chocolatey и `packaging/winget/<версия>`, копируя WinGet-манифесты из предыдущей версии. Для существующей папки WinGet нужен `-Force`. В конце скрипт запускает `winget validate`, если WinGet установлен; флаг `-SkipValidation` отключает проверку.
3. Проверить `git diff`, что в манифестах остались флаги `/managed scoop`, `/managed winget` и `/managed chocolatey`, и при необходимости вручную поправить описания или заметки. При ошибке валидации WinGet исправить манифест до отправки PR.
4. Скопировать обновлённый `packaging/scoop/ducktape.json` в `bucket/ducktape.json` репозитория `Huivsky/scoop-ducktape` и отправить коммит.
5. Собрать и отправить Chocolatey-пакет:

   ```powershell
   choco pack packaging\chocolatey\ducktape\ducktape.nuspec --outputdirectory dist
   choco push dist\ducktape.<версия>.nupkg --source https://push.chocolatey.org/
   ```

6. Отправить `packaging/winget/<версия>` отдельным PR в `microsoft/winget-pkgs`.
7. После публикации в каналах обновить README, статусы в этом файле и команды установки.
