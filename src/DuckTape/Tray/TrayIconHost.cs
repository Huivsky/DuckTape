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

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using DuckTape.Audio;
using DuckTape.Diagnostics;
using DuckTape.Settings;
using DuckTape.Ui;
using Application = System.Windows.Application;

namespace DuckTape.Tray;

public sealed class TrayIconHost : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly MainWindow _window;
    private readonly AudioDuckingEngine _engine;
    private readonly SettingsStore _store;
    private readonly ToolStripMenuItem _pauseItem;
    private readonly ToolStripMenuItem _profileItem;
    private readonly ToolStripMenuItem _forceDuckItem;
    private readonly ToolStripMenuItem _updateItem;

    private Icon? _idleIcon;
    private Icon? _duckIcon;
    private Icon? _errorIcon;
    private Icon? _offIcon;
    private EngineStatus _lastStatus = (EngineStatus)(-1);
    private bool _disposed;

    public TrayIconHost(MainWindow window, AudioDuckingEngine engine, SettingsStore store)
    {
        _window = window;
        _engine = engine;
        _store = store;

        using (var baseBitmap = LoadDuckBitmap())
        {
            _idleIcon = BuildIcon(baseBitmap, TrayLook.Idle);
            _duckIcon = BuildIcon(baseBitmap, TrayLook.Ducking);
            _errorIcon = BuildIcon(baseBitmap, TrayLook.Error);
            _offIcon = BuildIcon(baseBitmap, TrayLook.Off);
        }

        var menu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            ShowCheckMargin = false,
            Renderer = new DuckMenuRenderer(),
            BackColor = DuckMenuColors.Back,
            ForeColor = DuckMenuColors.Text,
            Font = new Font("Segoe UI", 9.5f),
            Padding = new Padding(4, 6, 4, 6),
            DropShadowEnabled = true
        };

        var header = new ToolStripLabel("DuckTape")
        {
            Font = new Font("Segoe UI Semibold", 10f),
            ForeColor = DuckMenuColors.Amber,
            Padding = new Padding(8, 4, 8, 6)
        };
        menu.Items.Add(header);
        menu.Items.Add(new ToolStripSeparator());

        _pauseItem = new ToolStripMenuItem(Loc.T("Приостановить"), null, (_, _) =>
        {
            _engine.TogglePaused();
            UpdatePauseText();
        });

        _profileItem = Item("Профиль", null);
        if (_profileItem.DropDown is ToolStripDropDownMenu profileMenu)
        {
            profileMenu.ShowImageMargin = false;
            profileMenu.ShowCheckMargin = false;
            profileMenu.Renderer = new DuckMenuRenderer();
            profileMenu.BackColor = DuckMenuColors.Back;
            profileMenu.ForeColor = DuckMenuColors.Text;
            profileMenu.Font = new Font("Segoe UI", 9.5f);
            profileMenu.Padding = new Padding(4, 6, 4, 6);
        }
        RebuildProfileMenu();
        _profileItem.DropDownOpening += (_, _) => RebuildProfileMenu();

        menu.Items.Add(_pauseItem);
        menu.Items.Add(_profileItem);
        menu.Items.Add(new ToolStripSeparator());
        _forceDuckItem = new ToolStripMenuItem(Loc.T("Приглушить сейчас")) { Tag = "Приглушить сейчас" };
        _forceDuckItem.Click += (_, _) => ForceDuckFromSettings();
        UpdateForceDuckText();
        menu.Items.Add(_forceDuckItem);
        menu.Items.Add(Item("Восстановить громкость", (_, _) => _engine.RestoreNow()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("Открыть DuckTape", (_, _) => RunOnUi(ShowWindow)));
        menu.Items.Add(Item("Настройки", (_, _) => RunOnUi(() => { ShowWindow(); _window.OpenSettingsTab(); })));
        _updateItem = Item("Проверить обновления", null);
        _updateItem.Click += async (_, _) => await RunUpdateItemAsync();
        menu.Items.Add(_updateItem);
        menu.Items.Add(Item("Открыть лог", (_, _) => Diagnostics.Log.TryOpen(out _)));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("Выход", (_, _) => RunOnUi(App.RequestExit)));

        foreach (ToolStripItem item in menu.Items)
            if (item is ToolStripMenuItem mi) StyleItem(mi);

        // Подписи с текущей длительностью и состоянием паузы обновляются при каждом открытии меню.
        menu.Opening += (_, _) =>
        {
            UpdateForceDuckText();
            UpdatePauseText();
            UpdateUpdateItemText();
        };

        _icon = new NotifyIcon
        {
            Icon = _idleIcon,
            Visible = true,
            Text = "DuckTape",
            ContextMenuStrip = menu
        };

        // Что делает одиночный и двойной клик, решает пользователь в «Настройки → Интерфейс».
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) RunOnUi(() => RunTrayAction(_store.Current.TrayClick));
        };
        _icon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) RunOnUi(() => RunTrayAction(_store.Current.TrayDoubleClick));
        };

        _engine.SnapshotChanged += OnSnapshot;
        Loc.LanguageChanged += RetranslateMenu;
        if (App.Updates != null) App.Updates.AvailableChanged += OnUpdateAvailableChanged;
        UpdatePauseText();
        UpdateUpdateItemText();
    }

    /// <summary>Пункт меню трея: открывает окно обновления или запускает ручную проверку и сообщает результат.</summary>
    private async Task RunUpdateItemAsync()
    {
        try
        {
            if (App.Updates?.Available is { } ready)
            {
                App.ShowUpdateWindow(ready);
                return;
            }
            var result = await App.CheckForUpdatesAsync(manual: true);
            UpdateUpdateItemText();
            if (result.Status == UpdateCheckStatus.Available && result.Manifest != null)
            {
                App.ShowUpdateWindow(result.Manifest);
                return;
            }
            var message = result.Status switch
            {
                UpdateCheckStatus.UpToDate => Loc.F("Обновлений нет: версия {0} — последняя.", App.AppVersion),
                UpdateCheckStatus.Skipped when result.Manifest != null => Loc.F("Версия {0} пропущена.", result.Manifest.Version),
                _ => Loc.T("Не удалось проверить обновления. Подробности записаны в duck.log.")
            };
            ShowInfo(message);
        }
        catch (Exception ex) { Log.Warn("tray.update", ex); }
    }

    private void OnUpdateAvailableChanged() => RunOnUi(UpdateUpdateItemText);

    private void UpdateUpdateItemText()
    {
        if (_updateItem == null) return;
        _updateItem.Text = App.Updates?.Available is { } update
            ? Loc.F("Доступно обновление {0}", update.Version)
            : Loc.T("Проверить обновления");
    }

    /// <summary>
    /// Подменю профилей: встроенные и свои, активный отмечен точкой (и «изменён», если после выбора что-то подвинули).
    /// Пересобирается при каждом открытии, поэтому всегда совпадает с настройками.
    /// </summary>
    private void RebuildProfileMenu()
    {
        try
        {
            var s = _store.Current;
            var names = s.AvailableProfileNames().ToList();
            _profileItem.DropDownItems.Clear();
            foreach (var profile in names)
            {
                var name = profile; // идентификатор в settings.json остаётся как есть, переводится только подпись встроенных
                var item = Item(name, (_, _) =>
                {
                    _store.Current.ApplyProfile(name);
                    _store.NotifyChanged();
                    RunOnUi(() => _window.ReloadFromSettings());
                });
                StyleItem(item);
                if (string.Equals(s.Profile, name, StringComparison.OrdinalIgnoreCase))
                {
                    item.Text = Loc.T(name) + "  \u2022" + (s.IsProfileModified() ? " " + Loc.T("изменён") : "");
                    item.ForeColor = DuckMenuColors.Amber;
                }
                _profileItem.DropDownItems.Add(item);
            }
        }
        catch (Exception ex) { Log.Warn("tray.profiles", ex); }
    }

    /// <summary>Короткое уведомление Windows от трея (например, об автопереключении профиля).</summary>
    public void ShowInfo(string text)
    {
        if (_disposed) return;
        try { _icon.ShowBalloonTip(3000, "DuckTape", text, ToolTipIcon.Info); }
        catch (Exception ex) { Log.Warn("tray.notify", ex); }
    }

    /// <summary>Пункт меню, помнящий свою русскую подпись в Tag, чтобы его можно было перевести на лету.</summary>
    private static ToolStripMenuItem Item(string ru, EventHandler? onClick) =>
        new(Loc.T(ru), null, onClick) { Tag = ru };

    /// <summary>Переводит уже созданное меню трея после смены языка.</summary>
    private void RetranslateMenu()
    {
        void Walk(ToolStripItemCollection items)
        {
            foreach (ToolStripItem item in items)
            {
                if (item is ToolStripMenuItem mi)
                {
                    if (mi.Tag is string ru) mi.Text = Loc.T(ru);
                    if (mi.HasDropDownItems) Walk(mi.DropDownItems);
                }
            }
        }

        try
        {
            if (_icon.ContextMenuStrip != null) Walk(_icon.ContextMenuStrip.Items);
            UpdatePauseText();
            UpdateForceDuckText();
            UpdateUpdateItemText();
        }
        catch (Exception ex) { Log.Warn("tray.retranslate", ex); }
    }

    private void UpdateForceDuckText()
    {
        if (_forceDuckItem == null) return;
        var seconds = _store.Current.ManualDuckSeconds;
        _forceDuckItem.Text = seconds > 0
            ? Loc.F("Приглушить сейчас ({0} с)", seconds)
            : Loc.T("Приглушить сейчас");
    }

    private void ForceDuckFromSettings()
    {
        var seconds = Math.Clamp(_store.Current.ManualDuckSeconds, 0, 600);
        if (seconds > 0) _engine.ForceDuck(TimeSpan.FromSeconds(seconds));
        else _engine.ForceDuckIndefinitely();
    }

    private void OnSnapshot(EngineSnapshot snapshot)
    {
        if (_disposed) return;
        if (snapshot.Status == _lastStatus) return;
        var previous = _lastStatus;
        _lastStatus = snapshot.Status;
        NotifyIfNeeded(previous, snapshot.Status);

        try
        {
            _icon.Icon = snapshot.Status switch
            {
                EngineStatus.Ducking => _duckIcon,
                EngineStatus.SourceMissing or EngineStatus.DeviceMissing => _errorIcon,
                EngineStatus.Listening => _idleIcon,
                _ => _offIcon
            };

            _icon.Text = "DuckTape";
        }
        catch (Exception ex) { Log.Warn("tray.icon", ex); }
    }

    /// <summary>Системное уведомление при ошибке устройства и при выключении/паузе, если включено в настройках.</summary>
    private void NotifyIfNeeded(EngineStatus previous, EngineStatus status)
    {
        try
        {
            var settings = _store.Current;
            if (settings.NotifyOnError && status is EngineStatus.DeviceMissing or EngineStatus.SourceMissing &&
                previous is not (EngineStatus.DeviceMissing or EngineStatus.SourceMissing))
            {
                _icon.ShowBalloonTip(4000, "DuckTape",
                    status == EngineStatus.DeviceMissing
                        ? Loc.T("Пропало устройство вывода. Проверьте наушники или колонки.")
                        : Loc.T("Приложение-источник не найдено. Проверьте, запущено ли оно."),
                    ToolTipIcon.Warning);
            }
            else if (settings.NotifyOnDisable && status == EngineStatus.Off && previous != EngineStatus.Off)
            {
                _icon.ShowBalloonTip(3000, "DuckTape", _engine.Paused ? Loc.T("Приглушение на паузе.") : Loc.T("DuckTape выключен."),
                    ToolTipIcon.Info);
            }
        }
        catch (Exception ex) { Log.Warn("tray.notify", ex); }
    }

    private static void StyleItem(ToolStripMenuItem item)
    {
        item.ForeColor = DuckMenuColors.Text;
        item.Padding = new Padding(6, 5, 18, 5);
        item.AutoSize = true;
    }

    /// <summary>Действие клика по иконке: то же, что умеют горячие клавиши.</summary>
    private void RunTrayAction(TrayClickAction action)
    {
        switch (action)
        {
            case TrayClickAction.ToggleWindow: ToggleWindow(); break;
            case TrayClickAction.TogglePause: _engine.TogglePaused(); UpdatePauseText(); break;
            case TrayClickAction.ToggleEnabled:
                _store.Current.Enabled = !_store.Current.Enabled;
                _store.NotifyChanged();
                _window.ReloadFromSettings();
                break;
            case TrayClickAction.ForceDuck: ForceDuckFromSettings(); break;
            case TrayClickAction.RestoreVolume: _engine.RestoreNow(); break;
        }
    }

    private void UpdatePauseText()
    {
        _pauseItem.Text = _engine.Paused ? Loc.T("Продолжить") : Loc.T("Приостановить");
    }

    private static void RunOnUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null) return;
        if (dispatcher.CheckAccess()) action();
        else dispatcher.Invoke(action);
    }

    private void ShowWindow()
    {
        var wasHidden = !_window.IsVisible;
        var reduceMotion = _store.Current.ReduceMotion;
        if (wasHidden)
        {
            CenterWindowOnCursorMonitor();
            WindowReveal.Prepare(_window, reduceMotion);
        }

        _window.Show();
        _window.WindowState = WindowState.Normal;
        _window.Activate();
        if (wasHidden) WindowReveal.Play(_window, reduceMotion);
    }

    private void CenterWindowOnCursorMonitor()
    {
        try
        {
            // Окно ещё ни разу не показывалось: WindowStartupLocation=CenterScreen сам поставит его
            // по центру монитора с курсором, а DPI мы пока не знаем.
            var source = PresentationSource.FromVisual(_window);
            if (source?.CompositionTarget == null) return;

            var cursor = Cursor.Position;
            var screen = Screen.FromPoint(cursor);
            var wa = screen.WorkingArea;

            var width = _window.ActualWidth > 0 ? _window.ActualWidth : _window.Width;
            var height = _window.ActualHeight > 0 ? _window.ActualHeight : _window.Height;

            // WPF работает в device-independent pixels, WinForms даёт физические пиксели.
            var m = source.CompositionTarget.TransformFromDevice;
            var topLeft = m.Transform(new System.Windows.Point(wa.Left, wa.Top));
            var bottomRight = m.Transform(new System.Windows.Point(wa.Right, wa.Bottom));

            _window.Left = topLeft.X + Math.Max(0, (bottomRight.X - topLeft.X - width) / 2);
            _window.Top = topLeft.Y + Math.Max(0, (bottomRight.Y - topLeft.Y - height) / 2);
        }
        catch (Exception ex) { Log.Warn("tray.center-window", ex); }
    }

    private void ToggleWindow()
    {
        if (_window.IsVisible && _window.WindowState != WindowState.Minimized)
            _window.Hide();
        else
            ShowWindow();
    }

    private enum TrayLook { Idle, Ducking, Error, Off }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr handle);

    /// <summary>Утка из DuckTape.ico в размере, который лучше всего подходит трею.</summary>
    private static Bitmap LoadDuckBitmap()
    {
        try
        {
            var info = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/DuckTape.ico"));
            if (info != null)
            {
                using var stream = info.Stream;
                using var icon = new Icon(stream, new System.Drawing.Size(32, 32));
                return icon.ToBitmap();
            }
        }
        catch (Exception ex) { Log.Warn("tray.load-icon", ex); }

        // Запасной вариант, если ресурс не прочитался: янтарный круг.
        var fallback = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(fallback))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var brush = new SolidBrush(Color.FromArgb(240, 168, 37));
            g.FillEllipse(brush, 4, 4, 24, 24);
        }
        return fallback;
    }

    private static Icon BuildIcon(Bitmap duck, TrayLook look)
    {
        using var bmp = new Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.Clear(Color.Transparent);

            using (var attrs = new System.Drawing.Imaging.ImageAttributes())
            {
                if (look == TrayLook.Off || look == TrayLook.Error)
                {
                    // серая, полупрозрачная утка: «спит» или «ждёт»
                    var gray = new System.Drawing.Imaging.ColorMatrix(new[]
                    {
                        new[] { 0.30f, 0.30f, 0.30f, 0f, 0f },
                        new[] { 0.59f, 0.59f, 0.59f, 0f, 0f },
                        new[] { 0.11f, 0.11f, 0.11f, 0f, 0f },
                        new[] { 0f, 0f, 0f, look == TrayLook.Off ? 0.70f : 0.85f, 0f },
                        new[] { 0f, 0f, 0f, 0f, 1f }
                    });
                    attrs.SetColorMatrix(gray);
                }

                g.DrawImage(duck, new Rectangle(0, 0, 32, 32), 0, 0, duck.Width, duck.Height, GraphicsUnit.Pixel, attrs);
            }

            if (look == TrayLook.Ducking || look == TrayLook.Error)
            {
                var dot = look == TrayLook.Ducking ? Color.FromArgb(90, 211, 143) : Color.FromArgb(224, 90, 84);
                using var ring = new SolidBrush(Color.FromArgb(20, 28, 36));
                using var fill = new SolidBrush(dot);
                g.FillEllipse(ring, 17, 17, 15, 15);
                g.FillEllipse(fill, 19, 19, 11, 11);
            }
        }

        var handle = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(handle);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    private static class DuckMenuColors
    {
        public static readonly Color Back = Color.FromArgb(0x12, 0x1C, 0x25);
        public static readonly Color Hover = Color.FromArgb(0x33, 0x28, 0x17);
        public static readonly Color Border = Color.FromArgb(0x35, 0x47, 0x54);
        public static readonly Color Line = Color.FromArgb(0x27, 0x36, 0x42);
        public static readonly Color Text = Color.FromArgb(0xF7, 0xF2, 0xE8);
        public static readonly Color TextDim = Color.FromArgb(0x82, 0x91, 0x9E);
        public static readonly Color Amber = Color.FromArgb(0xF0, 0xAD, 0x42);
    }

    /// <summary>Тёмное меню трея в палитре приложения: скруглённая янтарная подсветка, тонкие разделители.</summary>
    private sealed class DuckMenuRenderer : ToolStripProfessionalRenderer
    {
        public DuckMenuRenderer() : base(new DuckColorTable()) { RoundedEdges = false; }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var brush = new SolidBrush(DuckMenuColors.Back);
            e.Graphics.FillRectangle(brush, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(DuckMenuColors.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            var g = e.Graphics;
            var rect = new Rectangle(3, 1, e.Item.Width - 6, e.Item.Height - 2);
            using (var back = new SolidBrush(DuckMenuColors.Back))
                g.FillRectangle(back, new Rectangle(System.Drawing.Point.Empty, e.Item.Size));
            if (!e.Item.Selected && !(e.Item is ToolStripMenuItem { DropDown.Visible: true })) return;
            if (!e.Item.Enabled) return;

            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = Rounded(rect, 6);
            using var fill = new SolidBrush(DuckMenuColors.Hover);
            using var pen = new Pen(Color.FromArgb(150, DuckMenuColors.Amber));
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if (e.Item is ToolStripMenuItem)
                e.TextColor = !e.Item.Enabled ? DuckMenuColors.TextDim : e.Item.Selected ? DuckMenuColors.Amber : DuckMenuColors.Text;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using var back = new SolidBrush(DuckMenuColors.Back);
            e.Graphics.FillRectangle(back, new Rectangle(System.Drawing.Point.Empty, e.Item.Size));
            using var pen = new Pen(DuckMenuColors.Line);
            var y = e.Item.Height / 2;
            e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = e.Item != null && e.Item.Selected ? DuckMenuColors.Amber : DuckMenuColors.TextDim;
            base.OnRenderArrow(e);
        }

        private static GraphicsPath Rounded(Rectangle r, int radius)
        {
            var d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    private sealed class DuckColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => DuckMenuColors.Back;
        public override Color MenuBorder => DuckMenuColors.Border;
        public override Color MenuItemBorder => DuckMenuColors.Amber;
        public override Color MenuItemSelected => DuckMenuColors.Hover;
        public override Color ImageMarginGradientBegin => DuckMenuColors.Back;
        public override Color ImageMarginGradientMiddle => DuckMenuColors.Back;
        public override Color ImageMarginGradientEnd => DuckMenuColors.Back;
        public override Color SeparatorDark => DuckMenuColors.Line;
        public override Color SeparatorLight => DuckMenuColors.Line;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            _engine.SnapshotChanged -= OnSnapshot;
            Loc.LanguageChanged -= RetranslateMenu;
            if (App.Updates != null) App.Updates.AvailableChanged -= OnUpdateAvailableChanged;
            _icon.Visible = false;
            _icon.Dispose();
            _idleIcon?.Dispose();
            _duckIcon?.Dispose();
            _errorIcon?.Dispose();
            _offIcon?.Dispose();
        }
        catch (Exception ex) { Log.Warn("tray.dispose", ex); }
    }
}
