<p align="center">
  <img src="docs/assets/duck-hero.gif" width="240" alt="Утка DuckTape покачивается на воде">
</p>

<h1 align="center">Эта утка держит твою музыку потише</h1>

<p align="center"><strong>Версия 0.7.4</strong> · Windows 10/11 x64 · GPL-3.0-or-later</p>

<p align="center">
  <a href="https://github.com/Huivsky/DuckTape/releases/latest"><img src="https://img.shields.io/github/v/release/Huivsky/DuckTape?label=release&color=blue" alt="Последний релиз"></a>
  <a href="https://github.com/Huivsky/DuckTape/releases"><img src="https://img.shields.io/github/downloads/Huivsky/DuckTape/total?label=downloads" alt="Скачивания"></a>
  <a href="https://github.com/Huivsky/DuckTape/blob/main/LICENSE"><img src="https://img.shields.io/github/license/Huivsky/DuckTape?label=license" alt="Лицензия"></a>
  <img src="https://img.shields.io/badge/Windows%2010%2F11-x64-0078D6?logo=windows" alt="Windows 10/11 x64">
  <a href="https://github.com/Huivsky/scoop-ducktape"><img src="https://img.shields.io/badge/Scoop-ducktape-2D7BB8" alt="Scoop"></a>
  <a href="https://community.chocolatey.org/packages/ducktape"><img src="https://img.shields.io/badge/Chocolatey-ducktape-8B2332" alt="Chocolatey"></a>
</p>

<p align="center">
  <a href="https://github.com/Huivsky/DuckTape/releases/latest/download/DuckTape-Setup.exe"><img src="docs/assets/download-button.svg" width="440" height="72" alt="Скачать DuckTape для Windows"></a>
</p>

<p align="center"><sub>Установщик, около 126 МБ · <a href="https://github.com/Huivsky/DuckTape/releases/latest">все релизы и SHA-256</a> · <a href="docs/BETA.md">как помочь с тестированием</a></sub></p>

<p align="center"><strong>Русский</strong> · <a href="README.en.md">English</a></p>

DuckTape автоматически приглушает Spotify, Яндекс Музыку, браузер или игру, когда в Discord, Telegram или другом голосовом чате говорят. Громкость плавно возвращается сама, а ещё есть профили, горячие клавиши, микрофонный режим, трей и автообновление.

## Зачем это нужно

Ты слушаешь музыку в Spotify, Яндекс Музыке или браузере, а друг начинает говорить в Discord, Telegram или другом голосовом чате. DuckTape сам плавно убавляет музыку, пока звучит голос, и так же плавно возвращает громкость, когда разговор заканчивается. Не нужно каждый раз лезть в микшер Windows или ставить музыку на паузу.

## Установка

1. Скачайте [DuckTape-Setup.exe](https://github.com/Huivsky/DuckTape/releases/latest/download/DuckTape-Setup.exe).
2. Запустите установщик и пройдите короткое обучение. Права администратора не нужны.
3. Включите DuckTape кнопкой питания.

Или через Scoop:

```powershell
scoop bucket add ducktape https://github.com/Huivsky/scoop-ducktape
scoop install ducktape
```

Или через Chocolatey:

```powershell
choco install ducktape
```

WinGet: пакет `Hoovsky.DuckTape` отправлен на модерацию, команда `winget install Hoovsky.DuckTape` заработает после его одобрения.

Копия, установленная через Scoop, WinGet или Chocolatey, обновляется командами менеджера (`scoop update ducktape`, `winget upgrade Hoovsky.DuckTape`, `choco upgrade ducktape`), а не встроенным самообновлением.

Сборка пока не подписана, поэтому Windows SmartScreen может предупредить о неизвестном издателе. Нажмите «Подробнее» и «Выполнить в любом случае». SHA-256 установщика указан на [странице релиза](https://github.com/Huivsky/DuckTape/releases/latest). Если антивирус сообщает об угрозе, не отключайте защиту: действуйте по [инструкции](docs/ANTIVIRUS.md).

## Голос слева, музыка справа

<p align="center">
  <img src="docs/assets/tape.gif" width="827" alt="Звуковая лента DuckTape: голос приглушает Яндекс Музыку до 20%, музыка возвращается к 100%, затем цель пропадает и след на её осциллограмме исчезает">
</p>

<p align="center"><sub>Пока в голосовом чате звучит речь, музыка остаётся слышной, но тише. Когда разговор заканчивается, громкость плавно возвращается.</sub></p>

## Быстрая настройка без цифр

<p align="center">
  <img src="docs/assets/quick-setup.gif" width="880" alt="Три карточки Quick Setup: чувствительность к голосу, уровень приглушения и переключатель скорости реакции с пояснением">
</p>

<p align="center"><sub>Чувствительность к голосу, уровень приглушения и скорость реакции настраиваются ползунками и готовыми режимами. Точные параметры остаются в настройках.</sub></p>

## Свои приложения и уровни

<p align="center">
  <img src="docs/assets/apps.png" width="797" alt="Список приложений, которые становятся тише: Яндекс Музыка, Chrome, Spotify, VLC">
</p>

<p align="center"><sub>У каждой цели свой уровень и предел громкости: Яндекс Музыку можно приглушать сильнее, чем браузер или игру.</sub></p>

## Обратная связь

Версия `0.7.4`: основной сценарий работает, установщик и автообновление готовы. Ошибки и пожелания присылайте в [Issues](https://github.com/Huivsky/DuckTape/issues/new/choose), уязвимости приватно по [docs/SECURITY.md](docs/SECURITY.md).

Если вы тестировали DuckTape, заполните короткую [Google Форму](https://docs.google.com/forms/d/e/1FAIpQLScDw4sP0ufDLYdqi-VLXOiS8ds2zU-w1ld52MbgaGNtlb-vpw/viewform): 9 вопросов, около минуты. Ссылка «Оставить отзыв» также есть в настройках и в окне «Что нового». Подробности и список вопросов в [docs/FEEDBACK.md](docs/FEEDBACK.md).

## Документы

[Руководство](docs/GUIDE.md) · [сборка из исходников](docs/DEVELOPMENT.md) · [изменения](docs/CHANGELOG.md) · [приватность](docs/PRIVACY.md) · [подпись кода](docs/CODE_SIGNING_POLICY.md) · [антивирусы](docs/ANTIVIRUS.md) · [дистрибуция](docs/DISTRIBUTION.md) · [сторонние компоненты](docs/THIRD-PARTY-NOTICES.md)

## Code signing policy / Подпись кода

Сборки DuckTape сейчас не подписаны: заявка в SignPath Foundation не одобрена, подпись кода не подключена. Windows SmartScreen может предупреждать о неизвестном издателе. Полная политика: [docs/CODE_SIGNING_POLICY.md](docs/CODE_SIGNING_POLICY.md).

## Лицензия

Copyright © 2026 Hoovsky.

DuckTape распространяется на условиях **GNU General Public License версии 3 или любой более поздней версии** (`GPL-3.0-or-later`). Полный текст: [LICENSE](LICENSE). Исходный код открыт, готовые сборки бесплатны.
