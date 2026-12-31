// DuckTape: приглушает музыку, когда в голосовом чате говорят.
// Copyright (C) 2026 Hoovsky
// SPDX-License-Identifier: GPL-3.0-or-later
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program. If not, see <https://www.gnu.org/licenses/>.

namespace DuckTape.Ui;

/// <summary>
/// Правила фоновой установки обновлений. Тихая установка с перезапуском допустима
/// только при включённой автоустановке и скрытом (или свёрнутом) главном окне.
/// Если окно открыто, установщик можно скачать, но запуск ждёт подтверждения.
/// </summary>
public static class UpdatePolicy
{
    public static bool ShouldAutoInstallSilently(bool autoInstallUpdate, bool mainWindowVisible) =>
        autoInstallUpdate && !mainWindowVisible;

    public static bool ShouldDeferDownloadedInstall(bool autoInstallUpdate, bool mainWindowVisible) =>
        !autoInstallUpdate || mainWindowVisible;

    public static bool ShouldShowDuckOffer(bool updateAvailable, bool autoInstallRunning) =>
        updateAvailable && !autoInstallRunning;
}
