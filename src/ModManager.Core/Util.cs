using System;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace PkModManager.Core
{
    public static class Hash
    {
        public static string Of(byte[] data)
        {
            using (var sha = SHA256.Create()) return Hex(sha.ComputeHash(data));
        }

        public static string OfFile(string path)
        {
            using (var sha = SHA256.Create())
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                return Hex(sha.ComputeHash(file));
        }

        private static string Hex(byte[] hash)
        {
            var text = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash) text.Append(b.ToString("x2"));
            return text.ToString();
        }
    }

    public static class Json
    {
        public static T Read<T>(byte[] data)
        {
            int skip = data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF ? 3 : 0;
            using (var stream = new MemoryStream(data, skip, data.Length - skip))
                return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(stream);
        }

        public static byte[] Write<T>(T value)
        {
            using (var stream = new MemoryStream())
            {
                using (var writer = JsonReaderWriterFactory.CreateJsonWriter(stream, new UTF8Encoding(false), false, true, "  "))
                    new DataContractJsonSerializer(typeof(T)).WriteObject(writer, value);
                return stream.ToArray();
            }
        }
    }

    /// <summary>A small text log. A log problem never stops the app.</summary>
    public sealed class Log
    {
        private const long MaxSize = 512 * 1024;
        private readonly object gate = new object();

        public string FilePath { get; }

        public Log(string filePath)
        {
            FilePath = filePath;
        }

        public void Write(string text)
        {
            lock (gate)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxSize)
                    {
                        File.Copy(FilePath, FilePath + ".old", true);
                        File.Delete(FilePath);
                    }
                    File.AppendAllText(FilePath,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + HideUser(text) + Environment.NewLine);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            }
        }

        /// <summary>Replaces the path of the user's folder, which often contains a real name.</summary>
        public static string HideUser(string text)
        {
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrEmpty(profile)) return text;
            int at;
            while ((at = text.IndexOf(profile, StringComparison.OrdinalIgnoreCase)) >= 0)
                text = text.Substring(0, at) + "%USERPROFILE%" + text.Substring(at + profile.Length);
            return text;
        }
    }
}
