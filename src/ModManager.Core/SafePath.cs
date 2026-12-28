using System;
using System.IO;
using System.Linq;

namespace PkModManager.Core
{
    /// <summary>
    /// Checks every path before it is used. Only dinput8.dll and the mods folder can ever be changed, so a bad mod
    /// list, zip or tracking file cannot reach the game's own files.
    /// </summary>
    public static class SafePath
    {
        public const string Loader = "dinput8.dll";
        public const string ManagerFolder = "mods/manager";

        private static readonly string[] Reserved = { "CON", "PRN", "AUX", "NUL" };

        /// <summary>True for a path that a mod may install.</summary>
        public static bool IsAllowed(string path)
        {
            return IsInside(path)
                && !Same(path, ManagerFolder)
                && !path.StartsWith(ManagerFolder + "/", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Like IsAllowed, but also accepts the app's own folder in "mods".</summary>
        public static bool IsInside(string path)
        {
            if (string.IsNullOrEmpty(path) || path.Length > 200 || path.IndexOf('\\') >= 0) return false;
            if (!path.Split('/').All(IsGoodName)) return false;
            return Same(path, Loader) || path.StartsWith("mods/", StringComparison.OrdinalIgnoreCase);
        }

        public static string Full(string root, string path)
        {
            if (!IsInside(path))
                throw new AppException(ErrorKind.General, "A file path is not allowed, so nothing was changed: " + path);
            string folder = Path.GetFullPath(root).TrimEnd('\\') + "\\";
            string full = Path.GetFullPath(folder + path.Replace('/', '\\'));
            if (!full.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
                throw new AppException(ErrorKind.General, "A file path leaves the game folder, so nothing was changed.");
            return full;
        }

        public static bool IsConfig(string path) => path.StartsWith("mods/config/", StringComparison.OrdinalIgnoreCase);

        public static bool IsPlugin(string path) =>
            path.StartsWith("mods/plugins/", StringComparison.OrdinalIgnoreCase)
            && path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);

        public static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static bool IsGoodName(string name)
        {
            if (name.Length == 0 || name.EndsWith(".") || name.EndsWith(" ")) return false;
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
            string stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
            if (Reserved.Contains(stem)) return false;
            return !(stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3]));
        }
    }
}
