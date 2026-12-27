<p align="center">
  <img src="docs/assets/duck-hero.gif" width="240" alt="Утка DuckTape покачивается на воде">
</p>

<h1 align="center">Эта утка держит твою музыку потише</h1>

<p align="center"><strong>Версия 0.7.0</strong> · Windows 10/11 x64 · GPL-3.0-or-later</p>

<p align="center">
  <a href="https://github.com/Huivsky/DuckTape/releases/latest/download/DuckTape-Setup.exe"><img src="docs/assets/download-button.svg" width="440" height="72" alt="Скачать DuckTape для Windows"></a>
</p>

<p align="center"><sub>Установщик, около 195 МБ · <a href="https://github.com/Huivsky/DuckTape/releases/latest">все релизы и SHA-256</a> · <a href="docs/BETA.md">как помочь с тестированием</a></sub></p>

DuckTape автоматически приглушает Spotify, Яндекс Музыку, браузер или игру, когда в Discord, Telegram или другом голосовом чате говорят. Громкость плавно возвращается сама, а ещё есть профили, горячие клавиши, микрофонный режим, трей и автообновление.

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

Копия, установленная через Scoop, WinGet или Chocolatey, обновляется командами менеджера (`scoop update ducktape`, `winget upgrade Hoovsky.DuckTape`, `choco upgrade ducktape`), а не встроенным самообновлением.

Сборка пока не подписана, поэтому Windows SmartScreen может предупредить о неизвестном издателе. Нажмите «Подробнее» и «Выполнить в любом случае». SHA-256 установщика указан на [странице релиза](https://github.com/Huivsky/DuckTape/releases/latest).

## Обратная связь

Версия `0.7.0`: основной сценарий работает, установщик и автообновление готовы. Ошибки и пожелания присылайте в [Issues](https://github.com/Huivsky/DuckTape/issues/new/choose), уязвимости приватно по [docs/SECURITY.md](docs/SECURITY.md).

## Документы

[Руководство](docs/GUIDE.md) · [сборка из исходников](docs/DEVELOPMENT.md) · [изменения](docs/CHANGELOG.md) · [приватность](docs/PRIVACY.md) · [подпись кода](docs/CODE_SIGNING_POLICY.md) · [дистрибуция](docs/DISTRIBUTION.md) · [сторонние компоненты](docs/THIRD-PARTY-NOTICES.md)

## Code signing policy / Подпись кода

Сборки DuckTape сейчас не подписаны: заявка в SignPath Foundation не одобрена, подпись кода не подключена. Windows SmartScreen может предупреждать о неизвестном издателе. Полная политика: [docs/CODE_SIGNING_POLICY.md](docs/CODE_SIGNING_POLICY.md).

## Лицензия

Copyright © 2026 Hoovsky.

DuckTape распространяется на условиях **GNU General Public License версии 3 или любой более поздней версии** (`GPL-3.0-or-later`). Полный текст: [LICENSE](LICENSE). Исходный код открыт, готовые сборки бесплатны.
