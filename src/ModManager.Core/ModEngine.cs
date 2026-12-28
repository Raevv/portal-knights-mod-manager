using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace PkModManager.Core
{
    public enum ModState { NotInstalled, Installed, UpdateAvailable }

    public enum LoaderState { Missing, Installed, UpdateAvailable, Foreign }

    public class ModStatus
    {
        public PackageInfo Package;
        public ModState State;
        /// <summary>Null if the installed version is not known.</summary>
        public string InstalledVersion;
    }

    public class ScanResult
    {
        public List<ModStatus> Mods = new List<ModStatus>();
        public LoaderState Loader;
        /// <summary>Mods by other people. They are only shown, never changed.</summary>
        public List<string> Others = new List<string>();
        /// <summary>False if the game has another version than the one the mods were made for.</summary>
        public bool KnownGame;
    }

    public class ChangeRequest
    {
        public List<string> Install = new List<string>();
        public List<string> Remove = new List<string>();
        public bool RemoveAll;
        public bool KeepSettings = true;
        public bool ReplaceForeignLoader;
    }

    public class ChangeResult
    {
        public List<string> Backups = new List<string>();
        public bool LoaderRemoved;
        public bool ForeignLoaderRestored;
    }

    /// <summary>Finds, installs, updates and removes mods in one game folder. It knows nothing about the user interface.</summary>
    public sealed class ModEngine
    {
        private readonly string root;
        private readonly PackageStore store;
        private readonly Log log;
        private readonly Func<bool> isGameRunning;

        public ModEngine(string gameFolder, PackageStore store, Log log, Func<bool> isGameRunning = null)
        {
            root = gameFolder;
            this.store = store;
            this.log = log;
            this.isGameRunning = isGameRunning ?? GameFolder.IsGameRunning;
        }

        private string Full(string path) => SafePath.Full(root, path);

        private string ShaOnDisk(string path)
        {
            string full = Full(path);
            try { return File.Exists(full) ? Hash.OfFile(full) : null; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { throw AppException.FromFileError(e, path); }
        }

        /// <summary>Undoes a change that was interrupted, for example by a power cut.</summary>
        public void RecoverIfNeeded()
        {
            if (isGameRunning()) return;
            try
            {
                if (Transaction.Recover(root)) log.Write("An interrupted change was undone.");
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { throw AppException.FromFileError(e, "mods"); }
        }

        public ScanResult Scan(Catalog catalog)
        {
            var tracking = TrackingFile.Load(root);
            var result = new ScanResult { Loader = ScanLoader(catalog, tracking) };
            foreach (var package in catalog.Mods) result.Mods.Add(ScanMod(package, catalog, tracking));

            // Mods that we installed but that left the mod list can still be removed.
            foreach (var old in tracking.Packages.Where(p => catalog.Find(p.Id) == null && p.Files.Any(f => File.Exists(Full(f.Path)))))
                result.Mods.Add(new ModStatus
                {
                    Package = new PackageInfo { Id = old.Id, Name = old.Name, Version = old.Version, Description = "This mod is no longer in the mod list." },
                    State = ModState.Installed,
                    InstalledVersion = old.Version,
                });

            result.Others = FindOthers(catalog, tracking, result.Loader);
            string expected = catalog.Game.ExeSha256;
            result.KnownGame = string.IsNullOrEmpty(expected) || Hash.OfFile(Path.Combine(root, GameFolder.ExeName)) == expected;
            return result;
        }

        private LoaderState ScanLoader(Catalog catalog, TrackingFile tracking)
        {
            string sha = ShaOnDisk(SafePath.Loader);
            if (sha == null) return LoaderState.Missing;
            if (sha == catalog.Loader.Files.First(f => SafePath.Same(f.Path, SafePath.Loader)).Sha256) return LoaderState.Installed;
            var tracked = tracking.Find(Catalog.LoaderId);
            if (tracked == null || tracked.ShaOf(SafePath.Loader) != sha) return LoaderState.Foreign;
            return IsNewer(tracked, catalog) ? LoaderState.Installed : LoaderState.UpdateAvailable;
        }

        private ModStatus ScanMod(PackageInfo package, Catalog catalog, TrackingFile tracking)
        {
            var status = new ModStatus { Package = package };
            var tracked = tracking.Find(package.Id);
            var plugins = package.Files.Where(f => SafePath.IsPlugin(f.Path)).ToList();
            var onDisk = plugins.Select(f => ShaOnDisk(f.Path)).ToList();
            bool oldCopy = OldPlugins(package).Any();

            if (onDisk.Any(sha => sha == null))
            {
                // Only an old copy with another file name: the update replaces it.
                bool trackedElsewhere = tracked != null && tracked.Files.Any(f => SafePath.IsPlugin(f.Path) && File.Exists(Full(f.Path)));
                if (oldCopy || trackedElsewhere || onDisk.Any(sha => sha != null)) status.State = ModState.UpdateAvailable;
                if (trackedElsewhere) status.InstalledVersion = tracked.Version;
                return status;
            }

            bool same = plugins.Select(f => f.Sha256).SequenceEqual(onDisk);
            bool isTracked = tracked != null && plugins.Select(f => tracked.ShaOf(f.Path)).SequenceEqual(onDisk);
            status.InstalledVersion = same ? package.Version : isTracked ? tracked.Version : null;
            bool upToDate = same || (isTracked && IsNewer(tracked, catalog));
            status.State = upToDate && !oldCopy ? ModState.Installed : ModState.UpdateAvailable;
            return status;
        }

        /// <summary>True if the installed files come from a later mod list, for example when we are offline now.</summary>
        private static bool IsNewer(TrackedPackage tracked, Catalog catalog)
        {
            return Catalog.ParseDate(tracked.CatalogDate) > Catalog.ParseDate(catalog.Date);
        }

        private IEnumerable<string> OldPlugins(PackageInfo package)
        {
            return (package.ObsoleteFiles ?? new List<string>()).Where(o => SafePath.IsPlugin(o) && File.Exists(Full(o)));
        }

        private List<string> FindOthers(Catalog catalog, TrackingFile tracking, LoaderState loader)
        {
            var others = new List<string>();
            foreach (string name in new[] { "dxgi.dll", "d3d11.dll", "d3d9.dll", "opengl32.dll" })
            {
                string path = Path.Combine(root, name);
                if (!File.Exists(path)) continue;
                string product = FileVersionInfo.GetVersionInfo(path).ProductName ?? "";
                string text = product.IndexOf("ReShade", StringComparison.OrdinalIgnoreCase) >= 0 ? "ReShade" : name;
                if (!others.Contains(text)) others.Add(text);
            }
            if (loader == LoaderState.Foreign) others.Add("Another mod loader (dinput8.dll)");

            var ours = new HashSet<string>(catalog.All.SelectMany(p => p.Files.Select(f => f.Path).Concat(p.ObsoleteFiles))
                .Concat(tracking.Packages.SelectMany(p => p.Files.Select(f => f.Path))), StringComparer.OrdinalIgnoreCase);
            others.AddRange(PluginsOnDisk().Where(p => !ours.Contains("mods/plugins/" + p)));
            return others;
        }

        private IEnumerable<string> PluginsOnDisk()
        {
            string folder = Path.Combine(root, "mods", "plugins");
            return Directory.Exists(folder)
                ? Directory.GetFiles(folder, "*.dll").Select(Path.GetFileName).ToList()
                : Enumerable.Empty<string>();
        }

        private void CheckReady()
        {
            if (!GameFolder.IsValid(root))
                throw new AppException(ErrorKind.General, "The game folder was not found. Choose it again in Settings.");
            if (isGameRunning())
                throw new AppException(ErrorKind.GameRunning, "The game is running. Close it, then try again.");
            foreach (string folder in new[] { root, Path.Combine(root, "mods"), Path.Combine(root, "mods", "plugins") }.Where(Directory.Exists))
            {
                try
                {
                    string test = Path.Combine(folder, "pkmm-" + Guid.NewGuid().ToString("N") + ".tmp");
                    using (new FileStream(test, FileMode.CreateNew, FileAccess.Write, FileShare.None, 16, FileOptions.DeleteOnClose)) { }
                }
                catch (UnauthorizedAccessException e)
                {
                    throw new AppException(ErrorKind.NeedsAdmin, "Windows does not allow this app to change the game folder.", e);
                }
                catch (IOException e) { throw AppException.FromFileError(e, folder); }
            }
        }

        public async Task<ChangeResult> ApplyAsync(ChangeRequest request, Catalog catalog, Action<double> onProgress = null)
        {
            CheckReady();
            var scan = Scan(catalog);
            var packages = WithDependencies(request.Install, catalog, scan);
            if (packages.Contains(catalog.Loader) && scan.Loader == LoaderState.Foreign && !request.ReplaceForeignLoader)
                throw new AppException(ErrorKind.ForeignLoader, "Another mod uses dinput8.dll.");
            CheckNotNeeded(request, catalog, scan);

            // Download and check everything before the game folder is touched.
            var contents = new Dictionary<string, Dictionary<string, byte[]>>();
            double total = Math.Max(1, packages.Sum(p => p.Size)), done = 0;
            foreach (var package in packages)
            {
                double before = done;
                contents[package.Id] = await store.GetFilesAsync(package, n => onProgress?.Invoke(0.8 * (before + n) / total)).ConfigureAwait(false);
                done += package.Size;
            }
            CheckReady();
            var result = await Task.Run(() => Change(request, catalog, packages, contents)).ConfigureAwait(false);
            onProgress?.Invoke(1);
            return result;
        }

        private ChangeResult Change(ChangeRequest request, Catalog catalog, List<PackageInfo> packages, Dictionary<string, Dictionary<string, byte[]>> contents)
        {
            var result = new ChangeResult();
            using (var change = new Transaction(root))
            {
                try
                {
                    var tracking = TrackingFile.Load(root);
                    foreach (var package in packages) Install(change, tracking, catalog, package, contents[package.Id], result);

                    var remove = request.RemoveAll
                        ? catalog.Mods.Select(m => m.Id).Union(tracking.Packages.Select(p => p.Id).Where(id => id != Catalog.LoaderId)).ToList()
                        : request.Remove;
                    foreach (string id in remove) Remove(change, tracking, catalog.Find(id), id, request.KeepSettings, result);
                    if ((request.RemoveAll || remove.Count > 0) && !PluginsOnDisk().Any())
                        RemoveLoader(change, tracking, catalog, request, result);

                    SaveTracking(change, tracking);
                    change.Commit();
                }
                catch (Exception e)
                {
                    log.Write("Change failed, putting the files back. " + e);
                    throw;
                }
            }
            if (!File.Exists(Full(TrackingFile.RelativePath))) Transaction.RemoveEmptyFolders(root);
            return result;
        }

        private static List<PackageInfo> WithDependencies(IEnumerable<string> ids, Catalog catalog, ScanResult scan)
        {
            var order = new List<PackageInfo>();
            var seen = new HashSet<string>();
            void Add(string id, bool asked)
            {
                if (!seen.Add(id)) return;
                var package = catalog.Find(id) ?? throw new AppException(ErrorKind.General, "This mod is no longer in the mod list.");
                foreach (string dependency in package.Dependencies) Add(dependency, false);
                bool ready = id == Catalog.LoaderId
                    ? scan.Loader == LoaderState.Installed
                    : scan.Mods.First(m => m.Package == package).State == ModState.Installed;
                if (asked || !ready) order.Add(package);
            }
            var asks = ids.ToList();
            foreach (string id in asks) Add(id, true);
            // An asked mod can have been seen first as a dependency.
            foreach (string id in asks.Where(i => order.All(p => p.Id != i))) order.Add(catalog.Find(id));
            return order;
        }

        private static void CheckNotNeeded(ChangeRequest request, Catalog catalog, ScanResult scan)
        {
            if (request.RemoveAll) return;
            foreach (string id in request.Remove)
            {
                var user = scan.Mods.FirstOrDefault(m => m.State != ModState.NotInstalled && !request.Remove.Contains(m.Package.Id)
                    && m.Package.Dependencies != null && m.Package.Dependencies.Contains(id));
                if (user != null)
                    throw new AppException(ErrorKind.General, user.Package.Name + " needs " + catalog.Find(id)?.Name + ". Remove " + user.Package.Name + " first.");
            }
        }

        private void Install(Transaction change, TrackingFile tracking, Catalog catalog, PackageInfo package, Dictionary<string, byte[]> content, ChangeResult result)
        {
            var tracked = tracking.Find(package.Id);
            foreach (var file in package.Files)
            {
                string current = ShaOnDisk(file.Path);
                if (current == file.Sha256) continue;
                if (current != null)
                {
                    bool untouched = tracked != null && tracked.ShaOf(file.Path) == current;
                    if (SafePath.IsConfig(file.Path) && !untouched) continue; // The player changed it: keep it.
                    if (untouched) change.Discard(file.Path);
                    else
                    {
                        string backup = Backup(change, file.Path, result);
                        if (SafePath.Same(file.Path, SafePath.Loader)) tracking.ReplacedLoader = backup;
                    }
                }
                change.Put(file.Path, content[file.Path]);
            }

            // Files of the previous version that are no longer used.
            foreach (var old in (tracked?.Files ?? new List<FileEntry>()).Where(o => package.Files.All(f => !SafePath.Same(f.Path, o.Path))))
                RemoveFile(change, old.Path, old.Sha256, true, result);
            foreach (string old in package.ObsoleteFiles.Where(o => File.Exists(Full(o)))) Backup(change, old, result);

            tracking.Packages.RemoveAll(p => p.Id == package.Id);
            tracking.Packages.Add(new TrackedPackage
            {
                Id = package.Id,
                Name = package.Name,
                Version = package.Version,
                CatalogDate = catalog.Date,
                Files = package.Files,
                ConfigFiles = package.ConfigFiles,
            });
            log.Write(package.Name + " " + package.Version + " installed.");
        }

        private void Remove(Transaction change, TrackingFile tracking, PackageInfo package, string id, bool keepSettings, ChangeResult result)
        {
            var tracked = tracking.Find(id);
            foreach (var file in KnownFiles(tracked, package)) RemoveFile(change, file.Path, file.Sha256, keepSettings, result);
            if (package != null)
                foreach (string old in OldPlugins(package).ToList()) Backup(change, old, result);
            if (!keepSettings) DiscardConfig(change, tracked, package);
            tracking.Packages.RemoveAll(p => p.Id == id);
            log.Write((package?.Name ?? id) + " removed.");
        }

        private void RemoveLoader(Transaction change, TrackingFile tracking, Catalog catalog, ChangeRequest request, ChangeResult result)
        {
            var tracked = tracking.Find(Catalog.LoaderId);
            string current = ShaOnDisk(SafePath.Loader);
            var known = KnownFiles(tracked, catalog.Loader);
            bool ours = current != null && (current == tracked?.ShaOf(SafePath.Loader)
                || catalog.Loader.Files.Any(f => SafePath.Same(f.Path, SafePath.Loader) && f.Sha256 == current));
            if (current != null && !ours) known.RemoveAll(f => SafePath.Same(f.Path, SafePath.Loader)); // Not ours: leave it.
            foreach (var file in known) RemoveFile(change, file.Path, file.Sha256, true, result);
            result.LoaderRemoved = ours;

            if ((ours || current == null) && tracking.ReplacedLoader != null && File.Exists(Full(tracking.ReplacedLoader)))
            {
                change.Move(tracking.ReplacedLoader, SafePath.Loader);
                result.ForeignLoaderRestored = true;
                log.Write("The previous dinput8.dll was put back.");
            }
            tracking.ReplacedLoader = null;
            if (request.RemoveAll && !request.KeepSettings) DiscardConfig(change, tracked, catalog.Loader);
            tracking.Packages.RemoveAll(p => p.Id == Catalog.LoaderId);
        }

        /// <summary>Tracked files first. Without tracking, the names and SHA-256 values of the mod list are used.</summary>
        private static List<FileEntry> KnownFiles(TrackedPackage tracked, PackageInfo package)
        {
            var files = new List<FileEntry>(tracked?.Files ?? new List<FileEntry>());
            if (package?.Files != null) files.AddRange(package.Files.Where(f => files.All(t => !SafePath.Same(t.Path, f.Path))));
            return files;
        }

        /// <summary>Deletes a file that is exactly ours. A changed file goes to the backup folder, or stays if it is a setting.</summary>
        private void RemoveFile(Transaction change, string path, string sha, bool keepSettings, ChangeResult result)
        {
            string current = ShaOnDisk(path);
            if (current == null) return;
            if (current == sha || (SafePath.IsConfig(path) && !keepSettings)) change.Discard(path);
            else if (!SafePath.IsConfig(path)) Backup(change, path, result);
        }

        private void DiscardConfig(Transaction change, TrackedPackage tracked, PackageInfo package)
        {
            var files = (tracked?.ConfigFiles ?? new List<string>()).Union(package?.ConfigFiles ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            foreach (string path in files.Where(p => File.Exists(Full(p))).ToList()) change.Discard(path);
        }

        private string Backup(Transaction change, string path, ChangeResult result)
        {
            string target = change.Backup(path);
            result.Backups.Add(target);
            log.Write(path + " moved to " + target + ".");
            return target;
        }

        private void SaveTracking(Transaction change, TrackingFile tracking)
        {
            if (File.Exists(Full(TrackingFile.RelativePath))) change.Discard(TrackingFile.RelativePath);
            if (tracking.Packages.Count > 0) change.Put(TrackingFile.RelativePath, Json.Write(tracking));
        }
    }
}
