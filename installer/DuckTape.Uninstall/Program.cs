// DuckTape: небольшой удалятор в стиле приложения (компилируется системным csc .NET Framework 4.x).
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
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using DuckTape.Install;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("DuckTape Uninstall")]
[assembly: System.Reflection.AssemblyProduct("DuckTape")]
[assembly: System.Reflection.AssemblyCompany("Hoovsky")]
[assembly: System.Reflection.AssemblyCopyright("Copyright (c) 2026 Hoovsky")]

namespace DuckTape.Uninstall
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            bool quiet = false;
            string lang = null;
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i].Trim();
                string lower = arg.ToLowerInvariant();
                if (lower == "/quiet" || lower == "/q" || lower == "--quiet" || lower == "/s" || lower == "--silent" || lower == "/silent")
                {
                    quiet = true;
                }
                else if (lower == "/lang" && i + 1 < args.Length)
                {
                    lang = args[++i];
                }
                else if (lower.StartsWith("/lang=", StringComparison.Ordinal))
                {
                    lang = arg.Substring(6);
                }
                else if (lower.StartsWith("--lang=", StringComparison.Ordinal))
                {
                    lang = arg.Substring(7);
                }
            }

            bool english;
            if (!string.IsNullOrEmpty(lang))
            {
                english = lang.Trim().ToLowerInvariant().StartsWith("en", StringComparison.Ordinal);
            }
            else
            {
                english = !string.Equals(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "ru", StringComparison.OrdinalIgnoreCase);
            }

            string installDir = Path.GetDirectoryName(Application.ExecutablePath);
            if (string.IsNullOrEmpty(installDir))
            {
                installDir = AppDomain.CurrentDomain.BaseDirectory;
            }

            Uninstaller.Log("start quiet=" + quiet + " english=" + english + " dir=" + installDir);
            if (quiet)
            {
                string error = Uninstaller.RemoveAppFiles(installDir, english);
                if (error != null)
                {
                    Uninstaller.Log("quiet failed: " + error);
                    return 1;
                }
                Uninstaller.ScheduleDirectoryRemoval(installDir);
                Uninstaller.Log("quiet complete");
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (UninstallerForm form = new UninstallerForm(installDir, english))
            {
                Application.Run(form);
            }
            return 0;
        }
    }

    internal static class Uninstaller
    {
        public const string ProductName = "DuckTape";
        public const string AppExe = "DuckTape.exe";
        private const string UninstallExe = "DuckTapeUninstall.exe";
        private const string InstalledManifest = "DuckTape.installed";
        private const string ManagedMarker = "DuckTape.managed";
        private static readonly string[] LegacyOwnedFiles = new string[]
        {
            AppExe, UninstallExe, "LICENSE", "THIRD-PARTY-NOTICES.md",
            "DOTNET-LICENSE.txt", "DOTNET-THIRD-PARTY-NOTICES.txt",
            ManagedMarker, InstalledManifest
        };
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValue = "DuckTape";
        private const string SoftKey = @"Software\DuckTape";
        private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\DuckTape";
        private const string AppPathKey = @"Software\Microsoft\Windows\CurrentVersion\App Paths\DuckTape.exe";
        private static readonly string LogPath = Path.Combine(Path.GetTempPath(), "DuckTape-Uninstall.log");
        private static readonly object LogGate = new object();

        public static void Log(string message)
        {
            try
            {
                lock (LogGate)
                {
                    File.AppendAllText(LogPath,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + message + Environment.NewLine);
                }
            }
            catch
            {
                // Логирование не должно мешать удалению.
            }
        }

        /// <summary>Возвращает null при успехе или текст ошибки для показа пользователю.</summary>
        public static string RemoveAppFiles(string installDir, bool english)
        {
            try
            {
                installDir = NormalizeDir(installDir);
                if (!CloseRunningDuckTape(installDir, english))
                {
                    return english
                        ? "DuckTape is still running. Exit it from the tray menu and try again."
                        : "DuckTape всё ещё запущен. Выйдите через меню в трее и повторите удаление.";
                }

                if (IsOwnedInstallDir(installDir))
                    RemoveOwnedFiles(installDir);
                else
                    Log("skip file cleanup for unrecognized dir: " + installDir);
                RemoveShortcuts(installDir);
                RemoveRegistry(installDir);
                return null;
            }
            catch (Exception ex)
            {
                Log("remove failed: " + ex);
                return (english ? "Couldn't uninstall: " : "Не удалось удалить: ") + ex.Message;
            }
        }

        private static bool CloseRunningDuckTape(string installDir, bool english)
        {
            string expectedExe = Path.Combine(NormalizeDir(installDir), AppExe);
            Process[] processes = Process.GetProcessesByName(ProductName);
            if (processes.Length == 0)
            {
                return true;
            }

            bool requested = false;
            try
            {
                foreach (Process process in processes)
                {
                    try
                    {
                        if (process.HasExited) continue;
                        string file = process.MainModule == null ? null : process.MainModule.FileName;
                        if (string.IsNullOrEmpty(file) || !SameFile(file, expectedExe))
                        {
                            continue;
                        }
                        RequestExit(file);
                        requested = true;
                    }
                    catch (Exception ex)
                    {
                        Log("read process path pid=" + process.Id + ": " + ex.Message);
                    }
                    finally
                    {
                        try { process.Dispose(); } catch { }
                    }
                }

                if (!requested)
                {
                    return true;
                }

                DateTime deadline = DateTime.UtcNow.AddSeconds(10);
                while (IsRunningFromInstallDir(expectedExe))
                {
                    if (DateTime.UtcNow >= deadline)
                    {
                        Log("running DuckTape did not exit");
                        return false;
                    }
                    System.Threading.Thread.Sleep(120);
                }
                return true;
            }
            finally
            {
                foreach (Process process in processes)
                {
                    try { process.Dispose(); } catch { }
                }
            }
        }

        private static bool IsRunningFromInstallDir(string expectedExe)
        {
            Process[] processes = Process.GetProcessesByName(ProductName);
            bool found = false;
            foreach (Process process in processes)
            {
                try
                {
                    if (process.HasExited) continue;
                    string file = process.MainModule == null ? null : process.MainModule.FileName;
                    if (!string.IsNullOrEmpty(file) && SameFile(file, expectedExe))
                    {
                        found = true;
                    }
                }
                catch (Exception ex)
                {
                    Log("check process pid=" + process.Id + ": " + ex.Message);
                }
                finally
                {
                    try { process.Dispose(); } catch { }
                }
            }
            return found;
        }

        private static void RequestExit(string executablePath)
        {
            Process request = null;
            try
            {
                Log("request graceful exit: " + executablePath);
                ProcessStartInfo info = new ProcessStartInfo(executablePath, "--exit");
                info.WorkingDirectory = Path.GetDirectoryName(executablePath) ?? string.Empty;
                info.UseShellExecute = false;
                info.CreateNoWindow = true;
                request = Process.Start(info);
                if (request != null)
                {
                    if (!request.WaitForExit(1500))
                    {
                        Log("exit helper timed out: " + executablePath);
                        try { request.Kill(); } catch { }
                    }
                }
            }
            catch (Exception ex)
            {
                Log("exit request failed: " + ex.Message);
            }
            finally
            {
                if (request != null) request.Dispose();
            }
        }

        private static void RemoveShortcuts(string installDir)
        {
            string[] shortcuts = new string[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), ProductName + ".lnk"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), ProductName + ".lnk")
            };
            foreach (string shortcut in shortcuts)
            {
                try
                {
                    if (!File.Exists(shortcut)) continue;
                    string target = ShellLink.TryGetTargetPath(shortcut);
                    if (!string.IsNullOrEmpty(target) && SameDir(Path.GetDirectoryName(target), installDir))
                    {
                        File.Delete(shortcut);
                        Log("removed shortcut: " + shortcut);
                    }
                }
                catch (Exception ex)
                {
                    Log("shortcut " + shortcut + ": " + ex.Message);
                }
            }
        }

        private static void RemoveRegistry(string installDir)
        {
            try
            {
                using (RegistryKey run = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (run != null)
                    {
                        string command = run.GetValue(RunValue) as string;
                        if (command != null && CommandTargetsDir(command, installDir))
                        {
                            run.DeleteValue(RunValue, false);
                            Log("removed Run value");
                        }
                    }
                }
            }
            catch (Exception ex) { Log("Run cleanup: " + ex.Message); }

            try
            {
                using (RegistryKey soft = Registry.CurrentUser.OpenSubKey(SoftKey, false))
                {
                    string owner = soft == null ? null : soft.GetValue("InstallDir") as string;
                    if (soft != null && !string.IsNullOrEmpty(owner) && SameDir(owner, installDir))
                    {
                        Registry.CurrentUser.DeleteSubKeyTree(SoftKey, false);
                        Log("removed Software\\DuckTape");
                    }
                }
            }
            catch (Exception ex) { Log("Software cleanup: " + ex.Message); }

            try
            {
                using (RegistryKey uninstall = Registry.CurrentUser.OpenSubKey(UninstallKey, false))
                {
                    string location = uninstall == null ? null : uninstall.GetValue("InstallLocation") as string;
                    if (uninstall != null && !string.IsNullOrEmpty(location) && SameDir(location, installDir))
                    {
                        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
                        Log("removed Uninstall key");
                    }
                }
            }
            catch (Exception ex) { Log("Uninstall cleanup: " + ex.Message); }

            try
            {
                using (RegistryKey appPath = Registry.CurrentUser.OpenSubKey(AppPathKey, false))
                {
                    string exe = appPath == null ? null : appPath.GetValue(null) as string;
                    string expected = Path.Combine(installDir, AppExe);
                    if (appPath != null && !string.IsNullOrEmpty(exe) && SameFile(exe, expected))
                    {
                        Registry.CurrentUser.DeleteSubKeyTree(AppPathKey, false);
                        Log("removed App Paths key");
                    }
                }
            }
            catch (Exception ex) { Log("App Paths cleanup: " + ex.Message); }
        }

        private static bool IsOwnedInstallDir(string installDir)
        {
            try
            {
                installDir = NormalizeDir(installDir);
                string manifest = Path.Combine(installDir, InstalledManifest);
                if (File.Exists(manifest))
                {
                    try
                    {
                        if (InstallFiles.ManifestListsApp(File.ReadAllLines(manifest))) return true;
                    }
                    catch (Exception ex) { Log("read install manifest: " + ex.Message); }
                }

                // До появления манифеста 0.7.4: принимаем старую установку только
                // при наличии исполняемого файла и записи реестра, чтобы не удалить
                // чужие файлы в совпавшем по имени каталоге.
                if (!File.Exists(Path.Combine(installDir, AppExe))) return false;

                using (RegistryKey soft = Registry.CurrentUser.OpenSubKey(SoftKey, false))
                {
                    string owner = soft == null ? null : soft.GetValue("InstallDir") as string;
                    if (!string.IsNullOrEmpty(owner) && SameDir(owner, installDir)) return true;
                }
                using (RegistryKey uninstall = Registry.CurrentUser.OpenSubKey(UninstallKey, false))
                {
                    string location = uninstall == null ? null : uninstall.GetValue("InstallLocation") as string;
                    if (!string.IsNullOrEmpty(location) && SameDir(location, installDir)) return true;
                }
            }
            catch (Exception ex) { Log("ownership check: " + ex.Message); }
            return false;
        }

        private static void RemoveOwnedFiles(string installDir)
        {
            var files = new List<string>();
            string manifest = Path.Combine(installDir, InstalledManifest);
            if (File.Exists(manifest))
            {
                try
                {
                    files.AddRange(InstallFiles.ResolveManifestFiles(installDir, File.ReadAllLines(manifest)));
                }
                catch (Exception ex) { Log("read install manifest: " + ex.Message); }
            }
            bool hadManifest = files.Count > 0;
            if (!hadManifest)
            {
                // Файлы старой версии без манифеста: удаляем только известные имена установки.
                foreach (string name in LegacyOwnedFiles)
                    files.Add(Path.Combine(installDir, name));
            }
            files.Add(manifest);
            files.Add(Path.Combine(installDir, ManagedMarker));

            foreach (string file in files)
            {
                try
                {
                    if (!File.Exists(file)) continue;
                    File.Delete(file);
                    Log("removed file: " + file);
                }
                catch (Exception ex)
                {
                    // Запущенный DuckTapeUninstall.exe удалится отложенным cleanup.
                    Log("file " + file + ": " + ex.Message);
                }
            }

            try
            {
                string[] dirs = Directory.GetDirectories(installDir, "*", SearchOption.AllDirectories);
                Array.Sort(dirs, delegate(string a, string b) { return b.Length.CompareTo(a.Length); });
                foreach (string sub in dirs)
                {
                    try
                    {
                        if (Directory.GetFileSystemEntries(sub).Length == 0) Directory.Delete(sub);
                    }
                    catch (Exception ex) { Log("remove dir " + sub + ": " + ex.Message); }
                }
            }
            catch (Exception ex) { Log("cleanup subdirs: " + ex.Message); }
        }

        public static void ScheduleDirectoryRemoval(string installDir)
        {
            try
            {
                string dir = NormalizeDir(installDir);
                if (string.IsNullOrEmpty(dir) || dir.Length <= 3 ||
                    string.Equals(dir, Path.GetPathRoot(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                {
                    Log("refuse to remove suspicious dir: " + dir);
                    return;
                }
                // Без rd /s: удаляем только собственный удаляемый файл и пустой каталог.
                string exe = Path.Combine(dir, UninstallExe);
                string command = InstallFiles.BuildDelayedCleanupCommand(dir, exe);
                ProcessStartInfo info = new ProcessStartInfo("cmd.exe", command);
                info.UseShellExecute = false;
                info.CreateNoWindow = true;
                info.WindowStyle = ProcessWindowStyle.Hidden;
                info.WorkingDirectory = Path.GetTempPath();
                Process.Start(info);
                Log("scheduled removal: " + dir);
            }
            catch (Exception ex)
            {
                Log("schedule removal failed: " + ex.Message);
            }
        }
        private static string NormalizeDir(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            try
            {
                string full = Path.GetFullPath(path.Trim().Trim('"'));
                return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch
            {
                return path;
            }
        }

        private static bool SameDir(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            return string.Equals(NormalizeDir(a), NormalizeDir(b), StringComparison.OrdinalIgnoreCase);
        }

        private static bool SameFile(string a, string b)
        {
            try
            {
                return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static bool CommandTargetsDir(string command, string installDir)
        {
            if (string.IsNullOrEmpty(command)) return false;
            string dir = NormalizeDir(installDir) + Path.DirectorySeparatorChar;
            return command.Replace('/', '\\').IndexOf(dir, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    internal sealed class UninstallerForm : Form
    {
        private static readonly Color Bg = Color.FromArgb(13, 20, 28);
        private static readonly Color Panel = Color.FromArgb(18, 28, 37);
        private static readonly Color Line = Color.FromArgb(39, 54, 66);
        private static readonly Color LineStrong = Color.FromArgb(53, 71, 84);
        private static readonly Color TextColor = Color.FromArgb(247, 242, 232);
        private static readonly Color TextSoft = Color.FromArgb(200, 208, 214);
        private static readonly Color TextDim = Color.FromArgb(130, 145, 158);
        private static readonly Color Amber = Color.FromArgb(240, 173, 66);
        private static readonly Color AmberBright = Color.FromArgb(255, 208, 120);
        private static readonly Color AmberSoft = Color.FromArgb(51, 40, 23);
        private static readonly Color AmberBorder = Color.FromArgb(90, 68, 32);
        private static readonly Color Danger = Color.FromArgb(255, 116, 116);
        private static readonly Color DangerSoft = Color.FromArgb(58, 32, 35);
        private static readonly Color TextOnAmber = Color.FromArgb(21, 27, 32);

        private readonly float _scale;
        private readonly bool _english;
        private readonly string _installDir;
        private readonly Icon _duckIcon;
        private readonly PictureBox _iconBox;
        private readonly Label _titleLabel;
        private readonly Label _chipLabel;
        private readonly Label _headingLabel;
        private readonly Label _bodyLabel;
        private readonly Label _pathLabel;
        private readonly FlatButton _closeButton;
        private readonly FlatButton _primaryButton;
        private readonly FlatButton _secondaryButton;

        private int _state; // 0 = подтверждение, 1 = удаление, 2 = готово, 3 = ошибка
        private string _error;
        private bool _removed;
        private bool _busy;

        public UninstallerForm(string installDir, bool english)
        {
            _installDir = installDir;
            _english = english;

            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
            {
                _scale = Math.Max(1f, g.DpiX / 96f);
            }

            Text = "DuckTape";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(S(500), S(336));
            BackColor = Bg;
            DoubleBuffered = true;
            KeyPreview = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            ShowInTaskbar = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            _duckIcon = SafeExtractIcon();
            _iconBox = new PictureBox();
            _iconBox.SizeMode = PictureBoxSizeMode.CenterImage;
            _iconBox.BackColor = Bg;
            _iconBox.Image = _duckIcon == null ? null : _duckIcon.ToBitmap();
            _iconBox.Location = new Point(S(34), S(82));
            _iconBox.Size = new Size(S(62), S(62));
            Controls.Add(_iconBox);

            _titleLabel = MakeLabel("DuckTape", 11.5f, FontStyle.Bold, TextColor, Panel);
            _titleLabel.AutoSize = true;
            _titleLabel.Location = new Point(S(34), S(13));
            _titleLabel.MouseDown += DragWindow;
            Controls.Add(_titleLabel);

            _chipLabel = MakeLabel(_english ? "UNINSTALL" : "УДАЛЕНИЕ", 8f, FontStyle.Bold, Amber, AmberSoft);
            _chipLabel.AutoSize = true;
            _chipLabel.Padding = new Padding(S(6), S(2), S(6), S(2));
            Size titleSize = TextRenderer.MeasureText("DuckTape", _titleLabel.Font);
            _chipLabel.Location = new Point(S(34) + titleSize.Width + S(8), S(12));
            _chipLabel.MouseDown += DragWindow;
            Controls.Add(_chipLabel);

            _iconBox.MouseDown += DragWindow;
            MouseDown += DragWindow;

            _closeButton = new FlatButton();
            _closeButton.Text = "×";
            _closeButton.Font = new Font("Segoe UI", 13f, FontStyle.Regular);
            _closeButton.BackColor = Panel;
            _closeButton.HoverColor = DangerSoft;
            _closeButton.PressColor = Color.FromArgb(42, 24, 26);
            _closeButton.BorderColor = Color.Empty;
            _closeButton.TextColor = TextDim;
            _closeButton.HoverTextColor = Danger;
            _closeButton.Radius = S(7);
            _closeButton.Location = new Point(S(500) - S(11) - S(30), S(10));
            _closeButton.Size = new Size(S(30), S(28));
            _closeButton.Click += delegate { Close(); };
            Controls.Add(_closeButton);

            _headingLabel = MakeLabel(string.Empty, 19f, FontStyle.Bold, TextColor, Bg);
            _headingLabel.AutoSize = false;
            _headingLabel.Location = new Point(S(112), S(82));
            _headingLabel.Size = new Size(S(354), S(64));
            Controls.Add(_headingLabel);

            _bodyLabel = MakeLabel(string.Empty, 9.75f, FontStyle.Regular, TextSoft, Bg);
            _bodyLabel.AutoSize = false;
            _bodyLabel.Location = new Point(S(112), S(146));
            _bodyLabel.Size = new Size(S(352), S(92));
            Controls.Add(_bodyLabel);

            _pathLabel = MakeLabel(string.Empty, 8.75f, FontStyle.Regular, TextDim, Bg);
            _pathLabel.AutoSize = false;
            _pathLabel.AutoEllipsis = true;
            _pathLabel.Location = new Point(S(34), S(236));
            _pathLabel.Size = new Size(S(432), S(20));
            Controls.Add(_pathLabel);

            _secondaryButton = new FlatButton();
            _secondaryButton.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            _secondaryButton.BackColor = Color.FromArgb(34, 49, 61);
            _secondaryButton.HoverColor = Color.FromArgb(42, 60, 73);
            _secondaryButton.PressColor = Color.FromArgb(25, 38, 48);
            _secondaryButton.BorderColor = LineStrong;
            _secondaryButton.TextColor = TextSoft;
            _secondaryButton.Radius = S(9);
            _secondaryButton.Size = new Size(S(108), S(38));
            _secondaryButton.Click += SecondaryButton_Click;
            Controls.Add(_secondaryButton);

            _primaryButton = new FlatButton();
            _primaryButton.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            _primaryButton.BackColor = Amber;
            _primaryButton.HoverColor = AmberBright;
            _primaryButton.PressColor = Color.FromArgb(201, 130, 34);
            _primaryButton.BorderColor = Amber;
            _primaryButton.TextColor = TextOnAmber;
            _primaryButton.Radius = S(9);
            _primaryButton.Size = new Size(S(126), S(38));
            _primaryButton.Click += PrimaryButton_Click;
            Controls.Add(_primaryButton);

            ApplyState();
        }

        private Icon SafeExtractIcon()
        {
            try { return Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { return null; }
        }

        private int S(int value)
        {
            return (int)Math.Round(value * _scale);
        }

        private Label MakeLabel(string text, float size, FontStyle style, Color fore, Color back)
        {
            Label label = new Label();
            label.Text = text;
            label.Font = new Font("Segoe UI", size, style);
            label.ForeColor = fore;
            label.BackColor = back;
            label.UseMnemonic = false;
            label.AutoEllipsis = false;
            return label;
        }

        private string Tr(string ru, string en)
        {
            return _english ? en : ru;
        }

        private void ApplyState()
        {
            _bodyLabel.ForeColor = TextSoft;
            switch (_state)
            {
                case 0:
                    _headingLabel.Text = Tr("Удалить DuckTape?", "Uninstall DuckTape?");
                    _bodyLabel.Text = Tr(
                        "Будут удалены файлы приложения, ярлыки и автозапуск. Настройки и профили в %APPDATA%\\DuckTape сохранятся.",
                        "This removes the app files, shortcuts, and autostart entry. Settings and profiles in %APPDATA%\\DuckTape will be kept.");
                    _pathLabel.Text = _installDir;
                    _primaryButton.Text = Tr("Удалить", "Uninstall");
                    _secondaryButton.Text = Tr("Отмена", "Cancel");
                    _primaryButton.Visible = true;
                    _secondaryButton.Visible = true;
                    PositionButtons(false);
                    _closeButton.Enabled = true;
                    break;
                case 1:
                    _headingLabel.Text = Tr("Удаляем DuckTape…", "Uninstalling DuckTape…");
                    _bodyLabel.Text = Tr(
                        "Закрываем запущенный DuckTape и убираем ярлыки, автозапуск и файлы приложения.",
                        "Closing the running DuckTape and removing shortcuts, autostart, and app files.");
                    _pathLabel.Text = _installDir;
                    _primaryButton.Visible = false;
                    _secondaryButton.Visible = false;
                    _closeButton.Enabled = false;
                    break;
                case 2:
                    _headingLabel.Text = Tr("DuckTape удалён", "DuckTape has been uninstalled");
                    _bodyLabel.Text = Tr(
                        "Настройки и профили сохранены в %APPDATA%\\DuckTape. Папку можно удалить вручную, если она больше не нужна.",
                        "Settings and profiles were kept in %APPDATA%\\DuckTape. You can delete that folder manually if you no longer need it.");
                    _pathLabel.Text = Tr("Файлы приложения удаляются…", "App files are being removed…");
                    _primaryButton.Text = Tr("Закрыть", "Close");
                    _secondaryButton.Visible = false;
                    _primaryButton.Visible = true;
                    _primaryButton.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
                    _primaryButton.Location = new Point(ClientSize.Width - S(34) - S(116), ClientSize.Height - S(24) - S(38));
                    _primaryButton.Size = new Size(S(116), S(38));
                    _closeButton.Enabled = true;
                    break;
                case 3:
                    _headingLabel.Text = Tr("Не удалось удалить DuckTape", "Couldn't uninstall DuckTape");
                    _bodyLabel.Text = (_error ?? Tr("Неизвестная ошибка.", "Unknown error.")) + "\r\n" +
                        Tr("Закройте DuckTape через меню в трее и повторите.", "Exit DuckTape from the tray menu and try again.");
                    _bodyLabel.ForeColor = Danger;
                    _pathLabel.Text = _installDir;
                    _primaryButton.Text = Tr("Повторить", "Retry");
                    _secondaryButton.Text = Tr("Закрыть", "Close");
                    _primaryButton.Visible = true;
                    _secondaryButton.Visible = true;
                    PositionButtons(false);
                    _closeButton.Enabled = true;
                    break;
            }
            _primaryButton.Invalidate();
            _secondaryButton.Invalidate();
            Invalidate();
        }

        private void PositionButtons(bool onlyPrimary)
        {
            int top = ClientSize.Height - S(24) - S(38);
            int right = ClientSize.Width - S(34);
            _primaryButton.Size = new Size(S(126), S(38));
            _primaryButton.Location = new Point(right - _primaryButton.Width, top);
            _secondaryButton.Size = new Size(S(108), S(38));
            _secondaryButton.Location = new Point(_primaryButton.Left - S(10) - _secondaryButton.Width, top);
        }

        private async void PrimaryButton_Click(object sender, EventArgs e)
        {
            if (_state == 2)
            {
                Close();
                return;
            }
            if (_state == 0 || _state == 3)
            {
                await StartRemovalAsync();
            }
        }

        private void SecondaryButton_Click(object sender, EventArgs e)
        {
            if (_state == 0 || _state == 3)
            {
                Close();
            }
        }

        private async Task StartRemovalAsync()
        {
            if (_busy) return;
            _busy = true;
            _state = 1;
            ApplyState();
            Refresh();
            string error = await Task.Run(() => Uninstaller.RemoveAppFiles(_installDir, _english));
            _busy = false;
            if (error == null)
            {
                _removed = true;
                _state = 2;
            }
            else
            {
                _error = error;
                _state = 3;
            }
            ApplyState();
        }

        private void DragWindow(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            NativeMethods.ReleaseCapture();
            NativeMethods.SendMessage(Handle, 0xA1, (IntPtr)0x2, IntPtr.Zero);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            UpdateRegion();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateRegion();
            if (_state == 2)
            {
                _primaryButton.Location = new Point(ClientSize.Width - S(34) - S(116), ClientSize.Height - S(24) - S(38));
            }
        }

        private void UpdateRegion()
        {
            if (Width <= 0 || Height <= 0) return;
            using (GraphicsPath path = RoundedRect(new Rectangle(0, 0, Width, Height), S(16)))
            {
                Region old = Region;
                Region = new Region(path);
                if (old != null) old.Dispose();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Bg);

            int titleHeight = S(46);
            using (SolidBrush brush = new SolidBrush(Panel))
            {
                g.FillRectangle(brush, 0, 0, Width, titleHeight);
            }
            using (Pen linePen = new Pen(Line, 1f))
            {
                g.DrawLine(linePen, 0, titleHeight, Width, titleHeight);
            }
            using (GraphicsPath path = RoundedRect(new Rectangle(0, 0, Width - 1, Height - 1), S(16)))
            using (Pen borderPen = new Pen(LineStrong, 1f))
            {
                g.DrawPath(borderPen, path);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_busy)
            {
                e.Cancel = true;
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (_removed)
            {
                Uninstaller.ScheduleDirectoryRemoval(_installDir);
                Uninstaller.Log("ui complete");
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
            {
                if (!_busy) Close();
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Enter)
            {
                if (_state == 2) { Close(); e.Handled = true; }
                else if ((_state == 0 || _state == 3) && !_busy) { PrimaryButton_Click(_primaryButton, EventArgs.Empty); e.Handled = true; }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_iconBox.Image != null) _iconBox.Image.Dispose();
                if (_duckIcon != null) _duckIcon.Dispose();
            }
            base.Dispose(disposing);
        }

        private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            if (radius <= 0)
            {
                path.AddRectangle(bounds);
                return path;
            }
            int d = radius * 2;
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal sealed class FlatButton : Control
    {
        public Color HoverColor { get; set; }
        public Color PressColor { get; set; }
        public Color BorderColor { get; set; }
        public Color TextColor { get; set; }
        public Color HoverTextColor { get; set; }
        public int Radius { get; set; }

        private bool _hover;
        private bool _pressed;

        public FlatButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            TabStop = true;
            Cursor = Cursors.Hand;
            HoverTextColor = Color.Empty;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            _pressed = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                _pressed = true;
                Focus();
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _pressed = false;
            Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            if (!Enabled) { _hover = false; _pressed = false; }
            Invalidate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                OnClick(EventArgs.Empty);
                e.Handled = true;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            Color fill = BackColor;
            if (Enabled && _pressed) fill = PressColor;
            else if (Enabled && _hover) fill = HoverColor;

            Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = RoundedRect(rect, Radius))
            {
                using (SolidBrush brush = new SolidBrush(fill))
                {
                    g.FillPath(brush, path);
                }
                if (BorderColor != Color.Empty)
                {
                    using (Pen pen = new Pen(BorderColor, 1f))
                    {
                        g.DrawPath(pen, path);
                    }
                }
            }

            Color fore = (_hover && Enabled && HoverTextColor != Color.Empty) ? HoverTextColor : TextColor;
            if (!Enabled) fore = Color.FromArgb(110, fore);
            TextRenderer.DrawText(g, Text, Font, rect, fore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            if (radius <= 0)
            {
                path.AddRectangle(bounds);
                return path;
            }
            int d = radius * 2;
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal static class NativeMethods
    {
        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    }

    internal static class ShellLink
    {
        private const uint SlgpRawPath = 0x00000004;
        private const uint StgmRead = 0x00000000;

        [ComImport]
        [Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLinkCoClass
        {
        }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            void GetHotkey(out short pwHotkey);
            void SetHotkey(short wHotkey);
            void GetShowCmd(out int piShowCmd);
            void SetShowCmd(int iShowCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
            void Resolve(IntPtr hwnd, uint fFlags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("0000010b-0000-0000-C000-000000000046")]
        private interface IPersistFile
        {
            void GetClassID(out Guid pClassID);
            [PreserveSig]
            int IsDirty();
            void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
            void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
            void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
            void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
        }

        public static string TryGetTargetPath(string linkPath)
        {
            try
            {
                if (!File.Exists(linkPath)) return null;
                IShellLinkW link = (IShellLinkW)new ShellLinkCoClass();
                ((IPersistFile)link).Load(linkPath, StgmRead);
                StringBuilder buffer = new StringBuilder(1024);
                link.GetPath(buffer, buffer.Capacity, IntPtr.Zero, SlgpRawPath);
                string path = buffer.ToString();
                return string.IsNullOrEmpty(path) ? null : path;
            }
            catch
            {
                return null;
            }
        }
    }
}
