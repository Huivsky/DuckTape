# Дистрибуция

Релиз `0.7.6` опубликован на GitHub. Scoop обновлён до `0.7.6`. PR WinGet для `0.7.6` открыт и ждёт одобрения модератора, в каталоге WinGet доступна версия `0.7.5`. В Chocolatey опубликован `0.7.5`, пакет `0.7.6` отправлен и ждёт модерации. Сборки не подписаны, поэтому Windows SmartScreen может предупреждать о неизвестном издателе. Контрольные суммы везде берутся из `update.json` и страницы релиза. Kaspersky подтвердил, что срабатывание на `0.7.2` было ложным и будет исправлено в обновлении баз; подробности в [ANTIVIRUS.md](ANTIVIRUS.md).

## Scoop

Бакет: [Huivsky/scoop-ducktape](https://github.com/Huivsky/scoop-ducktape).

```powershell
scoop bucket add ducktape https://github.com/Huivsky/scoop-ducktape
scoop install ducktape
```

Исходный манифест лежит в `packaging/scoop/ducktape.json`, копия для Scoop находится в `bucket/ducktape.json` репозитория бакета. Сейчас в бакете опубликован `0.7.6`. Установщик запускается тихо с параметрами `/S /NoDesktop /NoAutoStart /NoLaunch /DIR=$dir /managed scoop`. Удаление выполняет `DuckTapeUninstall.exe /quiet`. `checkver` и `autoupdate` настроены на GitHub Releases и `update.json`. Обновление установленной копии: `scoop update ducktape`.

## WinGet

Манифест: `packaging/winget/0.7.6`, идентификатор пакета `Hoovsky.DuckTape`.

PR [microsoft/winget-pkgs#518725](https://github.com/microsoft/winget-pkgs/pull/518725) с версией `0.7.5` влит, поэтому команда `winget install Hoovsky.DuckTape` уже устанавливает `0.7.5`. Для `0.7.6` открыт PR [microsoft/winget-pkgs#524291](https://github.com/microsoft/winget-pkgs/pull/524291), он ждёт одобрения модератора. После вливания установка будет такой:

```powershell
winget install Hoovsky.DuckTape
```

Тихая установка использует `/S /NoDesktop /NoAutoStart /NoLaunch /managed winget`, без автозапуска и ярлыка на рабочем столе. Обновление установленной копии: `winget upgrade Hoovsky.DuckTape`.

## Chocolatey

Исходники пакета: `packaging/chocolatey/ducktape`.

```powershell
choco pack packaging\chocolatey\ducktape\ducktape.nuspec --outputdirectory dist
choco apikey add --source https://push.chocolatey.org/ --key <API-ключ>
choco push dist\ducktape.0.7.6.nupkg --source https://push.chocolatey.org/
```

Пакет скачивает установщик из GitHub Release и проверяет SHA-256. Тихая установка использует `/S /NoDesktop /NoAutoStart /NoLaunch /managed chocolatey`. Обновление установленной копии: `choco upgrade ducktape`. В [community.chocolatey.org](https://community.chocolatey.org/packages/ducktape/0.7.2) опубликованы `ducktape 0.7.2` (28 декабря 2026 года), `0.7.4` и `0.7.5` (30 декабря 2026 года). Пакет `0.7.6` отправлен 1 января 2027 года и ждёт модерации в [community.chocolatey.org](https://community.chocolatey.org/packages/ducktape/0.7.6). Установка: `choco install ducktape`.

## Пакетные менеджеры и самообновление

Ключ установщика `/managed <id>` пишет в папку установки маркер `DuckTape.managed` с идентификатором `scoop`, `winget` или `chocolatey`. Приложение считает такую копию управляемой: не запускает встроенный установщик обновлений и автоматическую установку после загрузки, а показывает команду обновления своего менеджера. Обычный установщик без `/managed` удаляет маркер, поэтому ручная установка поверх управляемой копии снова включает самообновление.

Установщик `0.7.6` этот ключ поддерживает. В Scoop обновлён манифест до `0.7.6`, в Chocolatey опубликован `0.7.5`, пакет `0.7.6` отправлен и ждёт модерации, PR WinGet для `0.7.6` ждёт одобрения, а в каталоге WinGet доступна `0.7.5`. Уже установленные копии `0.7.0`, поставленные из старых пакетов, всё ещё могут самообновляться в обход менеджера, пока сам пакет не обновлён до версии с поддержкой `/managed`. Флаги `/managed` добавлены в манифесты `packaging/*`, а `tools/update-distribution.ps1` сохраняет их и шаблоны `autoupdate` при обновлении версии.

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
