using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Xml;

namespace PkModManager.Core
{
    [DataContract]
    public class TrackedPackage
    {
        [DataMember(Name = "id", Order = 0)] public string Id;
        [DataMember(Name = "name", Order = 1)] public string Name;
        [DataMember(Name = "version", Order = 2)] public string Version;
        [DataMember(Name = "catalogDate", Order = 3)] public string CatalogDate;
        [DataMember(Name = "files", Order = 4)] public List<FileEntry> Files;
        [DataMember(Name = "configFiles", Order = 5)] public List<string> ConfigFiles;

        public string ShaOf(string path) => Files.FirstOrDefault(f => SafePath.Same(f.Path, path))?.Sha256;
    }

    /// <summary>The list of files that this app installed. It is stored with the mods, in mods\manager.</summary>
    [DataContract]
    public class TrackingFile
    {
        public const string RelativePath = SafePath.ManagerFolder + "/installed.json";
        private const int KnownSchema = 1;

        [DataMember(Name = "schemaVersion", Order = 0)] public int SchemaVersion = KnownSchema;
        [DataMember(Name = "packages", Order = 1)] public List<TrackedPackage> Packages = new List<TrackedPackage>();

        /// <summary>Backup of a dinput8.dll from another mod, to put back when the loader is removed.</summary>
        [DataMember(Name = "replacedLoader", Order = 2)] public string ReplacedLoader;

        public TrackedPackage Find(string id) => Packages.FirstOrDefault(p => p.Id == id);

        public static TrackingFile Load(string gameFolder)
        {
            string path = SafePath.Full(gameFolder, RelativePath);
            if (!File.Exists(path)) return new TrackingFile();
            try
            {
                var file = Json.Read<TrackingFile>(File.ReadAllBytes(path));
                if (file.SchemaVersion > KnownSchema)
                    throw new AppException(ErrorKind.General,
                        "Your mods were installed with a newer version of this app. Please update the app.");
                file.Packages = (file.Packages ?? new List<TrackedPackage>()).Where(p => p?.Id != null).ToList();
                foreach (var p in file.Packages)
                {
                    p.Name = p.Name ?? p.Id;
                    // A path that is not allowed is dropped: this file could have been edited.
                    p.Files = (p.Files ?? new List<FileEntry>()).Where(f => f != null && SafePath.IsAllowed(f.Path)).ToList();
                    p.ConfigFiles = (p.ConfigFiles ?? new List<string>()).Where(c => SafePath.IsAllowed(c) && SafePath.IsConfig(c)).ToList();
                }
                if (file.ReplacedLoader != null && !(SafePath.IsInside(file.ReplacedLoader)
                    && file.ReplacedLoader.StartsWith(Transaction.BackupFolder + "/", StringComparison.OrdinalIgnoreCase)))
                    file.ReplacedLoader = null;
                return file;
            }
            catch (Exception e) when (e is SerializationException || e is XmlException || e is FormatException || e is InvalidCastException)
            {
                // Damaged file: the mods are found again by their names and SHA-256 values.
                return new TrackingFile();
            }
        }
    }
}
