using System;
using System.IO;

namespace PkModManager
{
    /// <summary>
    /// Command line options. "--game" opens a game folder and "--data" stores the settings, cache and log somewhere else:
    /// both are useful to try the app on a fake game folder.
    /// </summary>
    public sealed class AppOptions
    {
        public string GameFolder;
        public string DataFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PortalKnightsModManager");
        public bool Restarted;

        public static AppOptions Parse(string[] args)
        {
            var options = new AppOptions();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--restarted") options.Restarted = true;
                else if (args[i] == "--game" && i + 1 < args.Length) options.GameFolder = args[++i];
                else if (args[i] == "--data" && i + 1 < args.Length) options.DataFolder = Path.GetFullPath(args[++i]);
            }
            return options;
        }

        /// <summary>The same options for a restart. A path cannot contain quotes, but it could end with "\".</summary>
        public static string ForRestart(string gameFolder, string dataFolder)
        {
            return "--restarted --game \"" + gameFolder.TrimEnd('\\') + "\" --data \"" + dataFolder.TrimEnd('\\') + "\"";
        }
    }
}
