using System;
using System.IO;

namespace PkModManager.Core
{
    public enum ErrorKind { General, GameRunning, NeedsAdmin, ForeignLoader, Network, BadDownload, FileInUse, CatalogTooNew }

    /// <summary>An error whose message is written for players.</summary>
    public class AppException : Exception
    {
        public ErrorKind Kind { get; }

        public AppException(ErrorKind kind, string message, Exception inner = null) : base(message, inner)
        {
            Kind = kind;
        }

        /// <summary>Turns a file error into a message that players can understand.</summary>
        public static AppException FromFileError(Exception e, string path)
        {
            if (e is AppException known) return known;
            string name = string.IsNullOrEmpty(path) ? "A file" : Path.GetFileName(path);
            if (e is UnauthorizedAccessException)
                return new AppException(ErrorKind.NeedsAdmin,
                    "Windows does not allow changes in the game folder (" + name + ").", e);
            int code = e.HResult & 0xFFFF;
            if (e is IOException && (code == 32 || code == 33))
                return new AppException(ErrorKind.FileInUse,
                    name + " is being used by another program. Close it, then try again.", e);
            if (e is IOException && (code == 112 || code == 39))
                return new AppException(ErrorKind.General,
                    "There is not enough free space on the disk. Free some space, then try again.", e);
            return new AppException(ErrorKind.General, "Windows could not change " + name + ".", e);
        }
    }
}
