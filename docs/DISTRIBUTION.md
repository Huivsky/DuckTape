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

1. Собрать установщик и `update.json`, опубликовать GitHub Release.
2. Обновить версию, URL и SHA-256 в манифестах Scoop и Chocolatey.
3. Добавить новую версию в `packaging/winget/<версия>` и отправить PR в `microsoft/winget-pkgs`.
4. Отправить обновлённый манифест в репозиторий Scoop и новый `.nupkg` в Chocolatey.
5. После одобрения WinGet добавить команду установки в README.
