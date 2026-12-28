using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using System.Xml;

namespace PkModManager.Core
{
    [DataContract]
    public class FileEntry
    {
        [DataMember(Name = "path")] public string Path;
        [DataMember(Name = "size")] public long Size;
        [DataMember(Name = "sha256")] public string Sha256;
    }

    [DataContract]
    public class PackageInfo
    {
        [DataMember(Name = "id")] public string Id;
        [DataMember(Name = "name")] public string Name;
        [DataMember(Name = "description")] public string Description;
        [DataMember(Name = "version")] public string Version;
        [DataMember(Name = "status")] public string Status;
        [DataMember(Name = "dependencies")] public List<string> Dependencies;
        [DataMember(Name = "files")] public List<FileEntry> Files;
        [DataMember(Name = "configFiles")] public List<string> ConfigFiles;
        [DataMember(Name = "obsoleteFiles")] public List<string> ObsoleteFiles;
        [DataMember(Name = "downloadUrl")] public string DownloadUrl;
        [DataMember(Name = "size")] public long Size;
        [DataMember(Name = "sha256")] public string Sha256;

        public bool IsBeta => Status == "beta";
        public string ZipName => DownloadUrl.Substring(DownloadUrl.LastIndexOf('/') + 1);
    }

    [DataContract]
    public class GameInfo
    {
        [DataMember(Name = "version")] public string Version;
        [DataMember(Name = "exeSha256")] public string ExeSha256;
    }

    /// <summary>The content of mods.json.</summary>
    [DataContract]
    public class Catalog
    {
        public const int KnownSchema = 1;
        public const string LoaderId = "loader";
        public const string RepoUrl = "https://github.com/Raevv/portal-knights-mods/";
        private const long MaxZipSize = 200L * 1024 * 1024;

        [DataMember(Name = "schemaVersion")] public int SchemaVersion;
        [DataMember(Name = "date")] public string Date;
        [DataMember(Name = "release")] public string Release;
        [DataMember(Name = "game")] public GameInfo Game;
        [DataMember(Name = "loader")] public PackageInfo Loader;
        [DataMember(Name = "mods")] public List<PackageInfo> Mods;

        public IEnumerable<PackageInfo> All => new[] { Loader }.Concat(Mods);

        public PackageInfo Find(string id) => All.FirstOrDefault(p => p.Id == id);

        [DataContract]
        private class Header
        {
            [DataMember(Name = "schemaVersion")] public int SchemaVersion = 0;
        }

        public static Catalog Parse(byte[] data)
        {
            try
            {
                int schema = Json.Read<Header>(data).SchemaVersion;
                if (schema > KnownSchema)
                    throw new AppException(ErrorKind.CatalogTooNew,
                        "The mod list needs a newer version of this app. Please update the app.");
                if (schema != KnownSchema) throw Bad("unknown schemaVersion " + schema);
                var catalog = Json.Read<Catalog>(data);
                catalog.Check();
                return catalog;
            }
            catch (Exception e) when (e is SerializationException || e is XmlException || e is FormatException
                || e is InvalidCastException || e is ArgumentException || e is OverflowException)
            {
                throw Bad(e.Message, e);
            }
        }

        public static DateTime ParseDate(string date)
        {
            return DateTime.TryParse(date, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var value) ? value : DateTime.MinValue;
        }

        private static AppException Bad(string why, Exception inner = null)
        {
            return new AppException(ErrorKind.BadDownload, "The mod list is damaged.", new FormatException(why, inner));
        }

        private void Check()
        {
            if (Loader == null || Loader.Id != LoaderId) throw Bad("loader is missing");
            Game = Game ?? new GameInfo();
            Mods = (Mods ?? new List<PackageInfo>()).Where(m => m != null && m.Status != "not ready").ToList();
            var ids = new HashSet<string>();
            var owners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in All)
            {
                if (p.Id == null || !Regex.IsMatch(p.Id, "^[a-z0-9-]{1,64}$") || !ids.Add(p.Id)) throw Bad("bad id " + p.Id);
                if (string.IsNullOrWhiteSpace(p.Name) || string.IsNullOrWhiteSpace(p.Version)) throw Bad("no name or version: " + p.Id);
                p.Description = p.Description ?? "";
                p.Dependencies = p.Dependencies ?? new List<string>();
                p.Files = p.Files ?? new List<FileEntry>();
                p.ConfigFiles = p.ConfigFiles ?? new List<string>();
                p.ObsoleteFiles = p.ObsoleteFiles ?? new List<string>();
                if (!RepoHttp.IsInRepo(p.DownloadUrl, RepoUrl + "releases/download/")) throw Bad("bad link: " + p.Id);
                if (!Regex.IsMatch(p.ZipName, @"^[A-Za-z0-9._-]+\.zip$")) throw Bad("bad zip name: " + p.Id);
                if (p.Size <= 0 || p.Size > MaxZipSize || !IsSha(p.Sha256)) throw Bad("bad size or sha256: " + p.Id);
                foreach (var f in p.Files)
                {
                    if (f == null || !SafePath.IsAllowed(f.Path)) throw Bad("bad path in " + p.Id);
                    if (f.Size < 0 || f.Size > MaxZipSize || !IsSha(f.Sha256)) throw Bad("bad file size or sha256: " + f.Path);
                    if (!owners.Add(f.Path)) throw Bad("two packages own " + f.Path);
                    if (p != Loader && SafePath.Same(f.Path, SafePath.Loader))
                        throw Bad("only the loader can own " + f.Path);
                }
                // Settings and old files are only ever expected in the mods folder.
                if (!p.ConfigFiles.All(c => SafePath.IsAllowed(c) && SafePath.IsConfig(c))) throw Bad("bad configFiles in " + p.Id);
                if (!p.ObsoleteFiles.All(o => SafePath.IsAllowed(o) && !SafePath.Same(o, SafePath.Loader)))
                    throw Bad("bad obsoleteFiles in " + p.Id);
            }
            if (!Loader.Files.Any(f => SafePath.Same(f.Path, SafePath.Loader))) throw Bad("the loader has no dinput8.dll");
            foreach (var mod in Mods)
            {
                if (!mod.Files.Any(f => SafePath.IsPlugin(f.Path))) throw Bad("no plugin in " + mod.Id);
                if (!mod.Dependencies.All(ids.Contains)) throw Bad("unknown dependency in " + mod.Id);
            }
            if (All.SelectMany(p => p.ObsoleteFiles).Any(owners.Contains)) throw Bad("an obsolete file is still in use");
        }

        private static bool IsSha(string text) => text != null && Regex.IsMatch(text, "^[0-9a-f]{64}$");
    }
}
