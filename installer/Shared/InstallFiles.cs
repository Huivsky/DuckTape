// DuckTape: install file manifest and safe cleanup helpers shared by setup and uninstaller.
// Copyright (C) 2026 Hoovsky
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;

namespace DuckTape.Install
{
    /// <summary>
    /// Pure file-list rules used by setup and uninstaller. Kept compatible with the old
    /// .NET Framework csc.exe used to compile the small uninstaller.
    /// </summary>
    public static class InstallFiles
    {
        public const string AppExe = "DuckTape.exe";
        public const string UninstallExe = "DuckTapeUninstall.exe";
        public const string InstalledManifest = "DuckTape.installed";
        public const string ManagedMarker = "DuckTape.managed";

        public static readonly string[] LegacyOwnedFiles = new string[]
        {
            AppExe, UninstallExe, "LICENSE", "THIRD-PARTY-NOTICES.md",
            "DOTNET-LICENSE.txt", "DOTNET-THIRD-PARTY-NOTICES.txt",
            ManagedMarker, InstalledManifest
        };

        /// <summary>Returns a normalized relative path with '/' separators, or null if unsafe.</summary>
        public static string NormalizeRelative(string relative)
        {
            if (relative == null) return null;
            string rel = relative.Trim();
            if (rel.Length == 0 || rel[0] == '#') return null;
            rel = rel.Replace('\\', '/');
            if (rel[0] == '/' || rel.IndexOf(':') >= 0) return null;

            string[] parts = rel.Split('/');
            var clean = new List<string>();
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                if (part.Length == 0 || part == ".") continue;
                if (part == "..") return null;
                clean.Add(part);
            }
            if (clean.Count == 0) return null;
            return string.Join("/", clean.ToArray());
        }

        /// <summary>
        /// Resolves a manifest entry to a file strictly inside the install directory.
        /// The manifest itself is never returned as a deletable payload file.
        /// </summary>
        public static string ResolveInside(string root, string relative)
        {
            try
            {
                string rel = NormalizeRelative(relative);
                if (rel == null) return null;
                string rootFull = Path.GetFullPath(root);
                rootFull = rootFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string full = Path.GetFullPath(Path.Combine(rootFull, rel.Replace('/', Path.DirectorySeparatorChar)));
                string prefix = rootFull + Path.DirectorySeparatorChar;
                if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
                string manifest = Path.Combine(rootFull, InstalledManifest);
                if (string.Equals(full, manifest, StringComparison.OrdinalIgnoreCase)) return null;
                return full;
            }
            catch
            {
                return null;
            }
        }

        public static List<string> ResolveManifestFiles(string root, IEnumerable<string> lines)
        {
            var files = new List<string>();
            if (lines == null) return files;
            foreach (string line in lines)
            {
                string full = ResolveInside(root, line);
                if (full != null) files.Add(full);
            }
            return files;
        }

        /// <summary>True when the install manifest explicitly lists DuckTape.exe.</summary>
        public static bool ManifestListsApp(IEnumerable<string> lines)
        {
            if (lines == null) return false;
            foreach (string line in lines)
            {
                string rel = NormalizeRelative(line);
                if (rel != null && string.Equals(rel, AppExe, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Delayed cleanup after uninstall: removes only the running uninstaller and then
        /// tries to remove the directory with non-recursive rmdir. Other files are preserved.
        /// </summary>
        public static string BuildDelayedCleanupCommand(string installDir, string uninstallerExe)
        {
            if (string.IsNullOrEmpty(installDir) || installDir.IndexOf('"') >= 0)
                throw new ArgumentException("unsafe install directory");
            if (string.IsNullOrEmpty(uninstallerExe) || uninstallerExe.IndexOf('"') >= 0)
                throw new ArgumentException("unsafe uninstaller path");
            return "/d /c ping 127.0.0.1 -n 2 >nul & " +
                   "del /f /q \"" + uninstallerExe + "\" >nul 2>&1 & " +
                   "rmdir \"" + installDir + "\" >nul 2>&1";
        }
    }
}
