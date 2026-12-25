# Code signing policy / Политика подписи кода

DuckTape — открытый проект под лицензией GPL-3.0-or-later. Проект готовится к бесплатной подписи кода через SignPath Foundation: после одобрения заявки сборки будут подписываться в CI через SignPath.io, сертификат выдаёт SignPath Foundation.

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org).

До завершения подключения подписи опубликованные сборки могут оставаться неподписанными; в этом случае Windows SmartScreen может предупреждать о неизвестном издателе.

## Что подписывается

После подключения подписи через SignPath Foundation подписываются только артефакты, собранные из исходного кода репозитория `Huivsky/DuckTape` в GitHub Actions:

- `DuckTape-Setup.exe` — установщик DuckTape;
- `DuckTape.exe` — основное приложение (в составе установщика и portable-сборки);
- `DuckTapeUninstall.exe` — удалятор (в составе установщика).

Файл `update.json` не является исполняемым и содержит версию, заметки, размер и SHA-256 установщика. Он публикуется вместе с подписанным установщиком; целостность загрузки проверяется по SHA-256 из манифеста. Подпись исполняемых файлов проверяется Windows перед запуском.

## Сборка и выпуск

1. Изменения попадают в публичный репозиторий `https://github.com/Huivsky/DuckTape` через коммиты или pull request после проверки.
2. Релиз собирается автоматически в GitHub Actions из коммита с тегом `v<версия>`, совпадающим с версией проекта.
3. Сборка проходит сборочный smoke-тест; установщик и `update.json` формируются скриптом `tools/build-installer.ps1`.
4. Каждый релиз вручную подтверждается в SignPath перед подписанием.
5. Подписанные файлы публикуются в GitHub Releases вместе с контрольными суммами SHA-256.

Локальные сборки, не прошедшие CI и одобрение подписи, не должны выдаваться за подписанные релизы.

## Роли команды

- **Авторы и коммиттеры:** [Huivsky](https://github.com/Huivsky) — владелец репозитория, поддерживает исходный код и релизный процесс.
- **Ревьюеры:** [Huivsky](https://github.com/Huivsky) — проверяет изменения из pull request перед слиянием.
- **Утверждающие подпись:** [Huivsky](https://github.com/Huivsky) — единственный человек, который одобряет запросы на подпись релиза в SignPath.

Для доступа к репозиторию и SignPath используется двухфакторная аутентификация. Учётные данные, токены и ключи подписи не публикуются в репозитории и не передаются третьим лицам.

## Приватность

DuckTape не содержит телеметрии и не отправляет аудио или пользовательские данные. Сеть используется только для проверки и загрузки обновлений с GitHub Releases по действию пользователя или при включённой им фоновой проверке. Подробнее — в [PRIVACY.md](PRIVACY.md).

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

## Как проверить подпись

Для подписанного файла в Windows:

```powershell
Get-AuthenticodeSignature .\DuckTape-Setup.exe | Format-List Status, StatusMessage, SignerCertificate
```

Или через Windows SDK:

```powershell
signtool verify /pa /v .\DuckTape-Setup.exe
```

SHA-256 файла должен совпадать с указанным на странице соответствующего релиза GitHub Releases:

```powershell
Get-FileHash .\DuckTape-Setup.exe -Algorithm SHA256
```

## Сообщения о проблемах

Если подпись отсутствует, не совпадает или файл выглядит повреждённым, не запускайте его и сообщите о проблеме через приватное сообщение об уязвимости по [SECURITY.md](SECURITY.md) или обычный issue, если уязвимости нет.
