using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;

namespace PkModManager.Core
{
    public class CatalogResult
    {
        public Catalog Catalog;
        public bool Online;
        /// <summary>The online list exists, but only a newer version of this app can read it.</summary>
        public bool AppTooOld;
    }

    /// <summary>Finds the mod list and the zips: online, in the cache, or in the copy built into the app.</summary>
    public sealed class PackageStore
    {
        public const string CatalogUrl = Catalog.RepoUrl + "releases/latest/download/mods.json";
        private const long MaxCatalogSize = 2 * 1024 * 1024;

        private readonly RepoHttp http;
        private readonly string cacheFolder;
        private readonly Func<string, Stream> openBuiltIn;
        private readonly Log log;

        public PackageStore(RepoHttp http, string cacheFolder, Func<string, Stream> openBuiltIn, Log log)
        {
            this.http = http;
            this.cacheFolder = cacheFolder;
            this.openBuiltIn = openBuiltIn;
            this.log = log;
        }

        public async Task<CatalogResult> LoadCatalogAsync()
        {
            var result = new CatalogResult();
            try
            {
                byte[] data = await http.GetAsync(CatalogUrl, MaxCatalogSize).ConfigureAwait(false);
                result.Catalog = Catalog.Parse(data);
                result.Online = true;
                Save("mods.json", data);
                CleanCache(result.Catalog);
                log.Write("Mod list " + result.Catalog.Release + " downloaded.");
                return result;
            }
            catch (AppException e)
            {
                log.Write("Online mod list not used: " + e.Message + " " + e.InnerException?.Message);
                result.AppTooOld = e.Kind == ErrorKind.CatalogTooNew;
            }

            // The built-in list can be newer than the cache, after an update of the app.
            result.Catalog = new[] { ReadCache("mods.json"), ReadBuiltIn("mods.json") }
                .Select(TryParse).Where(c => c != null)
                .OrderByDescending(c => Catalog.ParseDate(c.Date)).FirstOrDefault();
            if (result.Catalog == null)
                throw new AppException(ErrorKind.Network, "The mod list could not be loaded. Check your internet connection, then try again.");
            log.Write("Offline mode, mod list " + result.Catalog.Release + ".");
            return result;
        }

        /// <summary>Returns the checked files of a package, by path.</summary>
        public async Task<Dictionary<string, byte[]>> GetFilesAsync(PackageInfo package, Action<long> onProgress = null)
        {
            string cacheName = package.Sha256 + ".zip";
            byte[] zip = new[] { ReadCache(cacheName), ReadBuiltIn(package.ZipName) }.FirstOrDefault(z => IsGood(z, package));
            if (zip == null)
            {
                zip = await http.GetAsync(package.DownloadUrl, package.Size, onProgress).ConfigureAwait(false);
                if (!IsGood(zip, package))
                    throw new AppException(ErrorKind.BadDownload,
                        "The download of " + package.Name + " is damaged, so it was not used. Please try again.");
                Save(cacheName, zip);
                log.Write(package.ZipName + " downloaded and checked.");
            }
            onProgress?.Invoke(package.Size);
            return Unzip(zip, package);
        }

        private static bool IsGood(byte[] zip, PackageInfo package)
        {
            return zip != null && zip.Length == package.Size && Hash.Of(zip) == package.Sha256;
        }

        /// <summary>Reads a zip in memory. It must hold exactly the files of the mod list, and nothing else.</summary>
        public static Dictionary<string, byte[]> Unzip(byte[] zip, PackageInfo package)
        {
            var bad = new AppException(ErrorKind.BadDownload, "The zip of " + package.Name + " is not valid, so it was not used.");
            var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
                {
                    foreach (var entry in archive.Entries)
                    {
                        if (entry.FullName.EndsWith("/") && entry.Length == 0 && SafePath.IsInside(entry.FullName + "x")) continue;
                        var expected = package.Files.FirstOrDefault(f => f.Path == entry.FullName);
                        if (expected == null || !SafePath.IsAllowed(entry.FullName) || files.ContainsKey(expected.Path)) throw bad;
                        if (entry.Length != expected.Size) throw bad;
                        var data = new byte[expected.Size];
                        using (var stream = entry.Open())
                        {
                            int done = 0, count;
                            while (done < data.Length && (count = stream.Read(data, done, data.Length - done)) > 0) done += count;
                            if (done != data.Length || stream.ReadByte() >= 0) throw bad;
                        }
                        if (Hash.Of(data) != expected.Sha256) throw bad;
                        files.Add(expected.Path, data);
                    }
                }
            }
            catch (InvalidDataException) { throw bad; }
            if (files.Count != package.Files.Count) throw bad;
            return files;
        }

        private static Catalog TryParse(byte[] data)
        {
            if (data == null) return null;
            try { return Catalog.Parse(data); }
            catch (AppException) { return null; }
        }

        private byte[] ReadCache(string name)
        {
            try
            {
                string path = Path.Combine(cacheFolder, name);
                return File.Exists(path) ? File.ReadAllBytes(path) : null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }
        }

        private byte[] ReadBuiltIn(string name)
        {
            using (var stream = openBuiltIn(name))
            {
                if (stream == null) return null;
                var copy = new MemoryStream();
                stream.CopyTo(copy);
                return copy.ToArray();
            }
        }

        private void Save(string name, byte[] data)
        {
            try
            {
                Directory.CreateDirectory(cacheFolder);
                string path = Path.Combine(cacheFolder, name), temp = path + ".tmp";
                File.WriteAllBytes(temp, data);
                File.Delete(path);
                File.Move(temp, path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                log.Write("Cache not saved: " + e.Message);
            }
        }

        private void CleanCache(Catalog catalog)
        {
            try
            {
                foreach (string file in Directory.GetFiles(cacheFolder, "*.zip"))
                    if (catalog.All.All(p => p.Sha256 + ".zip" != Path.GetFileName(file))) File.Delete(file);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }
    }
}
