using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PkModManager.Core
{
    /// <summary>Finds and checks the folder of the game.</summary>
    public static class GameFolder
    {
        public const string ExeName = "portal_knights_x64.exe";
        public const string SteamAppId = "374040";

        public static bool IsValid(string folder)
        {
            try { return !string.IsNullOrWhiteSpace(folder) && Path.IsPathRooted(folder) && File.Exists(Path.Combine(folder, ExeName)); }
            catch (ArgumentException) { return false; }
        }

        /// <summary>Accepts the folder, the exe, or any file next to the exe. Returns null if the game is not there.</summary>
        public static string FromUserPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            path = path.Trim().Trim('"');
            try
            {
                if (File.Exists(path)) path = Path.GetDirectoryName(path);
                return IsValid(path) ? Path.GetFullPath(path) : null;
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is IOException) { return null; }
        }

        public static bool IsGameRunning()
        {
            var found = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExeName));
            foreach (var process in found) process.Dispose();
            return found.Length > 0;
        }

        /// <summary>Looks in all Steam libraries. Returns null if the game is not found.</summary>
        public static string FindInSteam()
        {
            var steamFolders = new[]
            {
                Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string,
                Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string,
            };
            return steamFolders.Where(f => !string.IsNullOrEmpty(f)).Select(FindInSteam).FirstOrDefault(f => f != null);
        }

        public static string FindInSteam(string steamFolder)
        {
            try
            {
                var libraries = new List<string> { steamFolder };
                string list = Path.Combine(steamFolder, "steamapps", "libraryfolders.vdf");
                if (File.Exists(list))
                    libraries.AddRange(Regex.Matches(File.ReadAllText(list), "\"path\"\\s+\"([^\"]+)\"").Cast<Match>()
                        .Select(m => m.Groups[1].Value.Replace(@"\\", @"\")));
                foreach (string library in libraries)
                {
                    string name = "Portal Knights";
                    string manifest = Path.Combine(library, "steamapps", "appmanifest_" + SteamAppId + ".acf");
                    if (File.Exists(manifest))
                    {
                        var match = Regex.Match(File.ReadAllText(manifest), "\"installdir\"\\s+\"([^\"]+)\"");
                        if (match.Success) name = match.Groups[1].Value;
                    }
                    string folder = Path.Combine(library, "steamapps", "common", name);
                    if (IsValid(folder)) return Path.GetFullPath(folder);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { }
            return null;
        }
    }
}
