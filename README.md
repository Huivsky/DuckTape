# DuckTape

<p align="center">
  <img src="design/icons/png/ducktape-128.png" width="112" height="112" alt="Иконка DuckTape">
</p>

<p align="center"><strong>Музыка тише, когда в голосовом чате говорят.</strong></p>

<p align="center"><strong>Бета 0.7.0</strong> · Windows 10/11 x64 · GPL-3.0-or-later</p>

<p align="center">
  <a href="https://github.com/Huivsky/DuckTape/releases/latest/download/DuckTape-Setup.exe"><img src="docs/assets/download-button.svg" width="440" height="72" alt="Скачать DuckTape для Windows"></a>
</p>

<p align="center"><sub>Установщик · около 195 МБ · <a href="https://github.com/Huivsky/DuckTape/releases/latest">все релизы и SHA-256</a> · <a href="docs/BETA.md">как помочь бете</a></sub></p>

DuckTape — небольшое приложение для Windows, которое автоматически приглушает выбранные программы, когда в голосовом приложении появляется звук. Discord или Telegram начинает говорить — Spotify, Яндекс Музыка, браузер, VLC или игра плавно становятся тише. Разговор закончился — громкость возвращается.

> **Публичная бета `0.7.0`.** Основной сценарий работает, установщик, portable-сборка и автообновление готовы. Сборка пока не подписана: Windows SmartScreen может предупредить о неизвестном издателе. Что проверять и как сообщить о проблеме — в [docs/BETA.md](docs/BETA.md).

<p align="center">
  <img src="docs/assets/ui-tour.gif" width="720" alt="Короткий обзор интерфейса DuckTape: Лента, Приложения и Quick Setup">
</p>

## Что внутри

<table>
<tr>
<td width="52%" valign="top">
  <img src="docs/assets/tape.png" width="100%" alt="Главное окно DuckTape: источники голоса Discord и Telegram слева, цель Spotify справа">
</td>
<td width="48%" valign="top">
  <h3>Голос слева — музыка справа</h3>
  <p>Выберите источники голоса и приложения, которые нужно приглушать. Несколько источников и целей одновременно, свой уровень для каждой цели, плавное снижение и возврат громкости.</p>
</td>
</tr>
</table>

<table>
<tr>
<td width="48%" valign="top">
  <h3>Быстрая настройка без цифр</h3>
  <p>Чувствительность к голосу, насколько тише делать музыку и скорость реакции — на ползунках Quick Setup. Для точной настройки есть отдельные параметры и профили.</p>
</td>
<td width="52%" valign="top">
  <img src="docs/assets/quick-setup.png" width="100%" alt="Панель Quick Setup с ползунками чувствительности, уровня приглушения и скорости">
</td>
</tr>
</table>

<table>
<tr>
<td width="52%" valign="top">
  <img src="docs/assets/apps.png" width="100%" alt="Вкладка Приложения: источники голоса, цели приглушения и их уровни">
</td>
<td width="48%" valign="top">
  <h3>Приложения и правила</h3>
  <p>Отдельные уровни и предел громкости для каждой цели, шаблоны процессов, микрофонный режим, фильтр эха и защита от случайного приглушения короткими звуками.</p>
</td>
</tr>
</table>

<table>
<tr>
<td width="48%" valign="top">
  <h3>Профили, клавиши и трей</h3>
  <p>Готовые профили «Игры», «Работа» и «Ночь» или свои сценарии, глобальные горячие клавиши, работа в системном трее и автозапуск вместе с Windows.</p>
</td>
<td width="52%" valign="top">
  <img src="docs/assets/settings.png" width="100%" alt="Вкладка Настройки с параметрами приглушения, скорости и возврата громкости">
</td>
</tr>
</table>

<table>
<tr>
<td width="26%" valign="top">
  <img src="docs/assets/duck-idle.gif" width="197" alt="Анимированная утка DuckTape">
</td>
<td width="74%" valign="top">
  <h3>Утка рядом</h3>
  <p>При первом запуске DuckTape проводит короткое обучение, подсказывает основные действия и объясняет их в справке «Как это работает». Закрытые подсказки можно вернуть в настройках.</p>
</td>
</tr>
</table>

## Скачать и установить

1. Скачайте [DuckTape-Setup.exe](https://github.com/Huivsky/DuckTape/releases/latest/download/DuckTape-Setup.exe) со страницы последнего релиза.
2. Запустите установщик и при желании измените папку установки, ярлыки и автозапуск. Права администратора не нужны.
3. Пройдите короткое обучение и включите DuckTape кнопкой питания.

**Если SmartScreen предупреждает о неизвестном издателе.** Пока сборка не подписана, это ожидаемо: нажмите «Подробнее» → «Выполнить в любом случае». Перед запуском можно сверить SHA-256 установщика с указанным на странице релиза:

```powershell
Get-FileHash .\DuckTape-Setup.exe -Algorithm SHA256
```

**Системные требования:** Windows 10 или Windows 11 x64, общий режим вывода звука Windows. Установщик самодостаточный: отдельно устанавливать .NET не нужно.

Подробнее об установке, portable-сборке, автообновлении и ручном запуске — в [руководстве](docs/GUIDE.md).

## Коротко о возможностях

- несколько источников голоса одновременно: Discord, Telegram, Zoom, TeamSpeak и другие;
- несколько целей: Spotify, Яндекс Музыка, браузеры, VLC, игры;
- плавное приглушение, удержание после реплики и мягкий возврат громкости;
- микрофонный режим, фильтр эха и отсечение коротких звуков;
- предел громкости для целей, в том числе свой для каждого приложения;
- профили, глобальные горячие клавиши, трей и автозапуск;
- автоматическая проверка обновлений и тихая установка из GitHub Releases;
- интерфейс на русском и английском языках.

Полное описание — в [docs/GUIDE.md](docs/GUIDE.md).

## Бета и обратная связь

Проект в публичной бете. Проверьте установку, основной сценарий «Discord/Telegram → Spotify/браузер/игра», гарнитуры, профили и обновление. Баги и пожелания присылайте в [Issues](https://github.com/Huivsky/DuckTape/issues/new/choose) по шаблону; уязвимости — приватно по [docs/SECURITY.md](docs/SECURITY.md).

Не прикладывайте токены, пароли и личные данные. Перед отправкой проверьте `duck.log` и `crash.log`: в них могут быть имена устройств, процессов и пути.

## Документы

- [docs/GUIDE.md](docs/GUIDE.md) — подробное руководство пользователя.
- [docs/BETA.md](docs/BETA.md) — как участвовать в бете и что проверять.
- [docs/CHANGELOG.md](docs/CHANGELOG.md) — заметные изменения по версиям.
- [docs/SECURITY.md](docs/SECURITY.md) — как сообщить об уязвимости.
- [docs/CODE_SIGNING_POLICY.md](docs/CODE_SIGNING_POLICY.md) — политика подписи кода.
- [docs/PRIVACY.md](docs/PRIVACY.md) — политика приватности.
- [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md) — сборка из исходников, проверки и структура репозитория.
- [docs/THIRD-PARTY-NOTICES.md](docs/THIRD-PARTY-NOTICES.md) — сторонние компоненты и их лицензии.

## Code signing policy

Политика подписи кода DuckTape описана в [docs/CODE_SIGNING_POLICY.md](docs/CODE_SIGNING_POLICY.md). Проект готовится к бесплатной подписи через SignPath Foundation: после одобрения бесплатная подпись кода предоставляется [SignPath.io](https://about.signpath.io), сертификат выдаётся [SignPath Foundation](https://signpath.org). До начала подписания сборки остаются неподписанными.

Приватность: [docs/PRIVACY.md](docs/PRIVACY.md). Приложение не содержит телеметрии и не отправляет аудио в сеть.

## Лицензия

Copyright © 2026 Hoovsky.

DuckTape распространяется на условиях **GNU General Public License версии 3 или любой более поздней версии** (`GPL-3.0-or-later`). Полный текст — в файле [LICENSE](LICENSE). Исходный код открыт, готовые сборки бесплатны.

Сторонние компоненты и их лицензии перечислены в [docs/THIRD-PARTY-NOTICES.md](docs/THIRD-PARTY-NOTICES.md).
