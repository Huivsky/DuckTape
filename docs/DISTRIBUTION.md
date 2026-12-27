# Дистрибуция

Статус каналов для версии `0.7.0`. Сборки пока не подписаны, поэтому Windows SmartScreen может предупреждать о неизвестном издателе. Контрольные суммы везде берутся из `update.json` и страницы релиза.

## Scoop

Бакет: [Huivsky/scoop-ducktape](https://github.com/Huivsky/scoop-ducktape).

```powershell
scoop bucket add ducktape https://github.com/Huivsky/scoop-ducktape
scoop install ducktape
```

Исходный манифест лежит в `packaging/scoop/ducktape.json`, копия для Scoop находится в `bucket/ducktape.json` репозитория бакета. Установщик запускается тихо с параметрами `/S /NoDesktop /NoAutoStart /NoLaunch /DIR=$dir`. Удаление выполняет `DuckTapeUninstall.exe /quiet`. `checkver` и `autoupdate` настроены на GitHub Releases и `update.json`.

## WinGet

Манифест: `packaging/winget/0.7.0`, идентификатор пакета `Hoovsky.DuckTape`.

Отправлен PR: [microsoft/winget-pkgs#518725](https://github.com/microsoft/winget-pkgs/pull/518725). До его вливания команда `winget install Hoovsky.DuckTape` не работает. После вливания установка будет такой:

```powershell
winget install Hoovsky.DuckTape
```

Тихая установка использует `/S /NoDesktop /NoAutoStart /NoLaunch`, без автозапуска и ярлыка на рабочем столе.

## Chocolatey

Исходники пакета: `packaging/chocolatey/ducktape`.

```powershell
choco pack packaging\chocolatey\ducktape\ducktape.nuspec --outputdirectory dist
choco apikey add --source https://push.chocolatey.org/ --key <API-ключ>
choco push dist\ducktape.0.7.0.nupkg --source https://push.chocolatey.org/
```

Пакет скачивает установщик из GitHub Release и проверяет SHA-256. Пакет `ducktape 0.7.0` отправлен в [community.chocolatey.org](https://community.chocolatey.org/packages/ducktape/0.7.0) и проходит автоматические проверки и модерацию. До публикации `choco install ducktape` может быть недоступен. Для обновлений нужен аккаунт на [community.chocolatey.org](https://community.chocolatey.org/) и API-ключ из личного кабинета.

## Новый релиз

1. Поднять `<Version>` в `src/DuckTape/DuckTape.csproj`, добавить заметки в `tools/update-notes.json`, собрать установщик и `update.json`, опубликовать GitHub Release с тегом `v<версия>`.
2. Обновить манифесты одной командой:

   ```powershell
   pwsh -NoProfile -File tools\update-distribution.ps1
   ```

   Скрипт читает версию из проекта, берёт SHA-256 из `update.json` опубликованного релиза (можно передать локальный файл через `-UpdateManifestPath` или хеш через `-Sha256`) и обновляет Scoop, Chocolatey и `packaging/winget/<версия>`, копируя WinGet-манифесты из предыдущей версии. Для существующей папки WinGet нужен `-Force`. В конце скрипт запускает `winget validate`, если WinGet установлен; флаг `-SkipValidation` отключает проверку.
3. Проверить `git diff` и при необходимости вручную поправить описания или заметки. При ошибке валидации WinGet исправить манифест до отправки PR.
4. Скопировать обновлённый `packaging/scoop/ducktape.json` в `bucket/ducktape.json` репозитория `Huivsky/scoop-ducktape` и отправить коммит.
5. Собрать и отправить Chocolatey-пакет:

   ```powershell
   choco pack packaging\chocolatey\ducktape\ducktape.nuspec --outputdirectory dist
   choco push dist\ducktape.<версия>.nupkg --source https://push.chocolatey.org/
   ```

6. Отправить `packaging/winget/<версия>` отдельным PR в `microsoft/winget-pkgs`.
7. После публикации в каналах обновить README, статусы в этом файле и команды установки.
