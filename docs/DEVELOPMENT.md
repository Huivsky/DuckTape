# Разработка DuckTape

Сборка из исходников, публикация, проверки и структура репозитория. Пользовательское руководство: [GUIDE.md](GUIDE.md), краткая страница проекта: [README.md](../README.md).

## Сборка из исходников

Нужен .NET 10 SDK для Windows.

Перед коммитом включите локальный хук (те же правила действуют в GitHub Actions):

```powershell
git config core.hooksPath .githooks
pwsh -NoProfile -File tools\check-public-hygiene.ps1
```

Хук и workflow `Public hygiene` не пропускают внутренние документы, старые дизайн-материалы, личные пути и строки, похожие на секреты.

```powershell
cd <папка с исходниками DuckTape>
dotnet restore
dotnet build DuckTape.slnx -c Release
```

Запуск из исходников:

```powershell
dotnet run --project src\DuckTape\DuckTape.csproj -c Release
```

Запуск сразу в трей:

```powershell
dotnet run --project src\DuckTape\DuckTape.csproj -c Release -- --tray
```

### Публикация

Компактная framework-dependent сборка:

```powershell
dotnet publish src\DuckTape\DuckTape.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist\DuckTape-win-x64
```

Автономная portable-сборка:

```powershell
dotnet publish src\DuckTape\DuckTape.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist\DuckTape-win-x64-portable
```

Перед заменой работающей сборки завершите DuckTape через меню трея. После публикации проверьте, что автозапуск указывает на существующий итоговый exe.

Сборка установщика (нужен .NET 10 SDK; `csc.exe` из .NET Framework 4.x используется для удалятора):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\build-installer.ps1
```

Скрипт публикует portable-сборку (`tools\publish-portable.ps1`), компилирует `DuckTapeUninstall.exe` с версией из проекта (`tools\build-uninstaller.ps1`), упаковывает файлы в zip, собирает self-contained single-file `dist\DuckTape-Setup.exe` и формирует подписанный `dist\update.json` с версией, заметками `tools\update-notes.json`, размером и SHA-256 установщика (`tools\write-update-manifest.ps1`). Для подписи манифеста нужен закрытый ключ ECDSA P-256 в переменной `DUCKTAPE_UPDATE_SIGNING_KEY` или в параметре `-PrivateKeyPath`. Обе single-file сборки сжимаются через `EnableCompressionInSingleFile`, чтобы уменьшить размер установщика. Если portable-сборка уже опубликована, добавьте `-SkipPublish`, чтобы не публиковать её заново. Для сборки установщика из уже подписанных файлов используйте `-PortableExePath`, `-UninstallerPath` и `-SkipManifest`.

Релиз публикуется автоматически workflow `.github/workflows/release.yml` при отправке тега `v<версия>` (например, `v0.7.6`). Workflow проверяет, что тег совпадает с `<Version>` в `src\DuckTape\DuckTape.csproj`, собирает решение в Release, запускает офлайн-smoke `--no-audio`, собирает установщик и создаёт GitHub Release с файлами `DuckTape-Setup.exe` и `update.json` и заметками RU/EN из манифеста. Для подписи `update.json` в секретах репозитория должен быть задан `UPDATE_SIGNING_KEY` с PEM закрытого ключа ECDSA P-256; без него релизный workflow останавливается до сборки.

Если в переменных репозитория задано `SIGNPATH_ENABLED=true`, workflow может включить подпись SignPath Foundation: приложение и удалятор подписываются первыми, затем из них собирается установщик и подписывается вторым запросом. Сейчас заявка в SignPath Foundation не одобрена, подпись не подключена и `SIGNPATH_ENABLED` не задан, поэтому релизы выходят неподписанными и явно помечаются в примечаниях. Подготовленная настройка переменных, секрета и конфигураций SignPath описана в [SIGNPATH.md](SIGNPATH.md). Workflow поддерживает стабильные теги, совпадающие с версией проекта; для предварительных версий его нужно доработать отдельно.

```powershell
git tag v0.7.6
git push origin v0.7.6
```

## Проверки

### Smoke-тест аудиодвижка

`DuckTape.SmokeTest` входит в `DuckTape.slnx`, поэтому обычная сборка решения пересобирает и приложение, и тест. Полный прогон:

```powershell
dotnet build DuckTape.slnx -c Release
dotnet run --project tests\DuckTape.SmokeTest\DuckTape.SmokeTest.csproj -c Release --no-build
```

Успешный результат полного набора: 140 `PASS` и `RESULT: OK`. Проверки 1–10 используют реальные беззвучные Core Audio-сессии, включая ручное изменение громкости. Остальные проверки покрывают `VoiceGate`, `TalkHold`, сопоставление процессов и правил, горячие клавиши, локализацию, иконки приложений, профили, предел громкости, обучение, заметки «Что нового», миграции схем настроек, восстановление повреждённого `settings.json`, отсрочку приглашения оставить отзыв, очередь реплик утки и её приоритеты, политику автоустановки обновлений при открытом и скрытом окне, подпись и разбор `update.json`, проверку размера и SHA-256, сервис обновлений, таймауты загрузки и очистку старых установщиков, неизменяемый снимок настроек, определение portable и managed-копий, манифест установки и безопасную очистку, ключи аудиосессий и точку восстановления громкости, выбор аргументов автоматического и ручного обновления и фильтр эха, включая скрытие эха из звукограммы источника. Без Core Audio (проверки 1–10 пропускаются) проходят 130 проверок и выводится `OFFLINE: OK`.

Перед полным тестом завершите обычный DuckTape через трей. Тест создаёт две беззвучные реальные аудиосессии Windows, проверяет приглушение, паузу, повторное срабатывание, завершение и аварийное восстановление. Код `2` означает `SKIP`: Windows не создала нужную аудиосессию. Это не успешный тест.

После сборки Release можно проверить код без остановки приложения:

```powershell
dotnet run --project tests/DuckTape.SmokeTest -c Release --no-build -- --no-audio
powershell -NoProfile -File tools\check-layout.ps1 -TextOnly -Lang ru
powershell -NoProfile -File tools\check-layout.ps1 -TextOnly -Lang en
```

`OFFLINE: OK` означает только прогон без Core Audio (проверки 1–10 не выполняются). `-TextOnly` измеряет текст в WPF на тестовых настройках, не открывая окно, а также проверяет фиксированный размер (неизменный при смене языка; с панелью профилей окно добавляет её высоту, а без неё возвращается к исходной), отсутствие прокрутки на «Ленте», что заголовки карточек «Ленты» не обрезаются многоточием, пузырь реплик утки над карточкой маскота с кнопками и хвостиком, реплику по клику, режим Reduce Motion, скрытие пузыря при открытой справке, приглашение оставить отзыв с отсрочкой на неделю, шаблон кнопки без масштабирования при наведении, поле поиска, панель профилей и раздел «Профили», короткий футер со ссылкой «Что нового», кнопки «?» в заголовках панелей, справку для трёх страниц без прокрутки и лишних кнопок, повторный запуск обучения из справки, «Что нового» с иконкой-искрами и кнопкой Change Log, карточку «Обновления» в настройках, окно обновления в установленном, portable и managed-режимах, а также шаги обучения по разделам, реальные действия и пропуск одного шага в RU/EN. Код 4 означает обрезку текста или провал одной из этих проверок. Это не проверка перекрытий, анимаций или другого масштаба экрана.

Для полной проверки окна через UI Automation закройте работающий DuckTape и запустите:

```powershell
powershell -NoProfile -File tools\check-layout.ps1 -Lang ru
powershell -NoProfile -File tools\check-layout.ps1 -Lang en
```

Скрипт временно меняет `StartMinimized` и язык в `settings.json`, а затем восстанавливает исходный файл. Он проверяет фактический фиксированный размер (`WINDOW ... fixed=true`), запрет разворачивания и изменения размера, отсутствие прокрутки на «Ленте» и снимает вкладки в `OutDir` (по умолчанию `%TEMP%\ducktape-layout`).

### Снимки интерфейса

```powershell
powershell -ExecutionPolicy Bypass -File tools\shot-ui.ps1 `
  -Exe "<путь к DuckTape.exe>" `
  -OutDir "<папка для снимков>"
```

Скрипту требуется видимое стартовое окно. На время проверки `StartMinimized` должен быть `false`; после проверки нужно восстановить пользовательское значение. Снимки не заменяют ручную проверку анимаций, трея, DPI и реального разговора.

Для съёмки на демонстрационных данных задайте переменную окружения `DUCKTAPE_DATA_DIR` с отдельной папкой настроек, чтобы не трогать рабочие `settings.json`, журналы и `pending-restore.json`:

```powershell
$env:DUCKTAPE_DATA_DIR = "$env:TEMP\ducktape-demo"
powershell -ExecutionPolicy Bypass -File tools\shot-ui.ps1 `
  -Exe "<путь к DuckTape.exe>" `
  -OutDir "<папка для снимков>"
```

После запуска дочернего процесса переменную окружения можно удалить: `Remove-Item Env:DUCKTAPE_DATA_DIR`.

## Структура репозитория

```text
DuckTape/
├─ src/DuckTape/                 WPF-приложение и аудиодвижок
├─ tests/DuckTape.SmokeTest/     офлайн smoke-тест и проверки движка
├─ tests/DuckTape.LayoutTest/    проверки вёрстки и переводов
├─ installer/                    установщик и удалятор
├─ tools/                        сборка установщика и вспомогательные скрипты
├─ design/icons/                 исходники и сборка ICO
├─ docs/                         руководство, тестирование, история, безопасность, лицензии, приватность и политика подписи
│  └─ assets/                    скриншоты и GIF для README
├─ .github/                      шаблоны issue и workflow релиза
├─ README.md                     краткая страница проекта и ссылка на скачивание
├─ LICENSE                       текст GNU GPL версии 3
└─ DuckTape.slnx                 решение основного приложения
```

## Ближайший план

1. Провести ручной UI-проход по утке-маскоту, Duck-wave, всем вкладкам, Quick setup, Source Picker и трею.
2. Проверить реальные сценарии Discord, Telegram, Spotify, Яндекс Музыки и браузеров, включая TalkHold и ручное изменение громкости.
3. Добавить preview совпадений process rules и предупреждение о слишком широких wildcard.
4. Профилировать остаточную CPU-нагрузку.
5. Если появится подходящий бесплатный сервис подписи кода, подключить его к релизному workflow.

## Полезные документы

- [GUIDE.md](GUIDE.md): руководство пользователя.
- [BETA.md](BETA.md): как помочь с тестированием и что проверять.
- [CODE_SIGNING_POLICY.md](CODE_SIGNING_POLICY.md): политика подписи кода.
- [SIGNPATH.md](SIGNPATH.md): подготовленная инструкция по SignPath Foundation (заявка не одобрена).
- [PRIVACY.md](PRIVACY.md): политика приватности.
- [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md): лицензии сторонних компонентов.
