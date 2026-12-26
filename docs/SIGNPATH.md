# Подключение SignPath Foundation

Рабочая инструкция по включению бесплатной подписи кода DuckTape через SignPath Foundation. Публичная политика подписи: [CODE_SIGNING_POLICY.md](CODE_SIGNING_POLICY.md).

## Текущий статус

Репозиторий `Huivsky/DuckTape` опубликован. Заявка на бесплатную подпись отправлена через <https://signpath.org/apply> 26 декабря 2026 года, ответ ожидается. CI и скрипты сборки готовы к подписи, но сама подпись ещё не подключена. До одобрения заявки релизы публикуются без подписи, а workflow выводит предупреждение и добавляет в примечания к релизу явную пометку об этом.

## Что уже сделано для заявки

1. Репозиторий `Huivsky/DuckTape` опубликован, README, политика подписи, политика приватности и релиз доступны без входа в GitHub.
2. Тег и версия проекта совпадают, релиз `v0.7.0` опубликован в том виде, который будет подписываться.
3. В примечаниях к релизу добавлена ссылка на политику подписи и фраза о SignPath Foundation.

До одобрения владельцу нужно проверить, что в GitHub и в будущем аккаунте SignPath включена двухфакторная аутентификация.

## Что настроить в GitHub Actions

В настройках репозитория `Settings > Secrets and variables > Actions` добавить:

| Тип | Имя | Значение |
|---|---|---|
| Secret | `SIGNPATH_API_TOKEN` | API-токен SignPath с правом отправки запросов на подпись |
| Variable | `SIGNPATH_ORGANIZATION_ID` | ID организации SignPath |
| Variable | `SIGNPATH_PROJECT_SLUG` | slug проекта, например `ducktape` |
| Variable | `SIGNPATH_SIGNING_POLICY_SLUG` | slug политики подписания релизов |
| Variable | `SIGNPATH_ARTIFACT_CONFIG_INNER_SLUG` | slug конфигурации для приложения и удалятора |
| Variable | `SIGNPATH_ARTIFACT_CONFIG_SETUP_SLUG` | slug конфигурации для установщика |
| Variable | `SIGNPATH_ENABLED` | `true` только после полной настройки SignPath |

Пока `SIGNPATH_ENABLED` не равен `true`, релизный workflow работает в прежнем неподписанном режиме. Если переменная равна `true`, но какой-либо параметр или токен отсутствует, релиз останавливается до сборки, а не публикует неподписанные файлы.

`SIGNPATH_API_TOKEN` нельзя коммитить, выводить в логи или использовать в pull request из форков. Workflow не передаёт секрет в неподписанные шаги.

## Что настроить в SignPath

После одобрения заявки:

1. Установить SignPath GitHub App и дать ему доступ к репозиторию `Huivsky/DuckTape`.
2. Подключить GitHub.com как доверенную сборочную систему для организации.
3. Создать проект `DuckTape` и связать его с репозиторием и workflow `.github/workflows/release.yml`.
4. Создать signing policy для релизов с ручным подтверждением каждого запроса.
5. Создать две artifact configuration.

### Конфигурация inner

Готовый шаблон: [signing/signpath-inner.xml](../signing/signpath-inner.xml). Загрузите его в SignPath как artifact configuration.

Входной артефакт: zip-архив с двумя файлами в корне:

- `DuckTape.exe`
- `DuckTapeUninstall.exe`

Конфигурация требует параметр `version` (workflow передаёт версию релиза), рассчитана на zip-архив, который создаёт `actions/upload-artifact`, подписывает оба PE-файла и проверяет метаданные: `ProductName` равен `DuckTape`, `ProductVersion` совпадает с версией релиза. Имена файлов в подписанном архиве сохраняются.

Workflow ожидает, что после распаковки подписанного архива в `dist/signpath/signed-inner` будут лежать оба файла с этими именами.

### Конфигурация setup

Готовый шаблон: [signing/signpath-setup.xml](../signing/signpath-setup.xml). Загрузите его в SignPath как вторую artifact configuration.

Входной артефакт: zip-архив с одним файлом в корне:

- `DuckTape-Setup.exe`

Конфигурация также требует параметр `version`, рассчитана на zip-архив от `actions/upload-artifact` и подписывает `DuckTape-Setup.exe` с теми же ограничениями метаданных.

Workflow ожидает файл `DuckTape-Setup.exe` в `dist/signpath/signed-setup` после распаковки подписанного архива.

## Как проходит подписанный релиз

1. Отправить тег `v<версия>`, совпадающий с `<Version>` в `src/DuckTape/DuckTape.csproj` и с заметками в `tools/update-notes.json`.
2. Workflow соберёт приложение, удалятор и setup, проверит тег и версию, запустит offline smoke.
3. Для inner-артефакта появится запрос в SignPath. Его нужно одобрить вручную в кабинете SignPath.
4. Workflow получит подписанные приложение и удалятор, проверит подпись и метаданные, соберёт из них `DuckTape-Setup.exe`.
5. Для setup-артефакта появится второй запрос. Его тоже нужно одобрить вручную.
6. Workflow проверит подпись установщика, сформирует `update.json` по итоговому подписанному файлу и опубликует GitHub Release.

Каждый запрос ожидает одобрения до 60 минут. Если не успеть одобрить запрос, job завершится ошибкой, и релиз не опубликуется. Повторный запуск нужно делать с учётом правил SignPath для повторных сборок.

Версия удалятора теперь берётся из `src/DuckTape/DuckTape.csproj` при сборке, поэтому вручную менять версию в `installer/DuckTape.Uninstall/Program.cs` не нужно.

## После первого подписанного релиза

1. Запустить workflow `Verify Release` с тегом релиза и `expect_signed=true`.
2. Убедиться, что подписи `DuckTape-Setup.exe`, установленных `DuckTape.exe` и `DuckTapeUninstall.exe` имеют статус `Valid`, издателя SignPath Foundation и метку времени.
3. Обновить README, `docs/CODE_SIGNING_POLICY.md` и `docs/BETA.md`: убрать формулировки о подготовке и будущей подписи, честно описать, что сборки подписаны через SignPath Foundation.
4. Помнить, что SmartScreen может предупреждать о новой сборке, пока копится репутация, даже при валидной подписи.
