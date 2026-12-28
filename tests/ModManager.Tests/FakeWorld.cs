using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PkModManager.Core;

namespace PkModManager.Tests
{
    /// <summary>A fake game folder, a fake mods page and a fake internet connection.</summary>
    public sealed class FakeWorld : HttpMessageHandler
    {
        public readonly string Base = Path.Combine(Path.GetTempPath(), "pkmm-test-" + Guid.NewGuid().ToString("N"));
        public readonly Dictionary<string, byte[]> Web = new Dictionary<string, byte[]>();
        public readonly Dictionary<string, string> Redirects = new Dictionary<string, string>();
        public readonly Dictionary<string, byte[]> BuiltIn = new Dictionary<string, byte[]>();
        public readonly List<string> Requests = new List<string>();
        public Catalog Catalog;
        public bool Online = true, GameRunning;
        public Action<string> OnRequest = _ => { };

        public string Game => Path.Combine(Base, "game");
        public string Cache => Path.Combine(Base, "cache");
        public Log Log => new Log(Path.Combine(Base, "app.log"));

        public FakeWorld()
        {
            Directory.CreateDirectory(Game);
            Write(GameFolder.ExeName, "game exe");
            Write("core_game.kfc_data", "game data");
            Write("dxgi.dll", "reshade");
            Publish("2026-01-01T00:00:00Z", Loader("1"), Mod("alpha", "1"), Mod("beta", "1"));
        }

        public static PackageInfo Loader(string version) => Package("loader", version, ("dinput8.dll", "loader " + version), ("mods/licenses/loader.txt", "MIT"));

        public static PackageInfo Mod(string id, string version, params string[] dependencies)
        {
            var mod = Package(id, version,
                ("mods/plugins/" + id + ".dll", id + " dll " + version),
                ("mods/licenses/" + id + ".txt", "license"),
                ("mods/config/" + id + ".png", id + " picture " + version));
            mod.Dependencies = new[] { "loader" }.Concat(dependencies).ToList();
            mod.ConfigFiles = new List<string> { "mods/config/" + id + ".ini" };
            mod.ObsoleteFiles = new List<string> { "mods/plugins/old_" + id + ".dll" };
            return mod;
        }

        public static readonly Dictionary<PackageInfo, byte[]> Zips = new Dictionary<PackageInfo, byte[]>();

        public static PackageInfo Package(string id, string version, params (string path, string text)[] files)
        {
            var package = new PackageInfo
            {
                Id = id, Name = id.ToUpperInvariant(), Description = "", Version = version, Status = "beta",
                Dependencies = new List<string>(), ConfigFiles = new List<string>(), ObsoleteFiles = new List<string>(),
                Files = files.Select(f => new FileEntry { Path = f.path, Size = f.text.Length, Sha256 = Hash.Of(Bytes(f.text)) }).ToList(),
                DownloadUrl = Catalog.RepoUrl + "releases/download/v" + version + "/" + id + ".zip",
            };
            SetZip(package, files);
            return package;
        }

        public static void SetZip(PackageInfo package, params (string path, string text)[] files)
        {
            byte[] zip = MakeZip(files);
            package.Size = zip.Length;
            package.Sha256 = Hash.Of(zip);
            lock (Zips) Zips[package] = zip;
        }

        public static byte[] MakeZip(params (string path, string text)[] files)
        {
            var stream = new MemoryStream();
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
                foreach (var (path, text) in files)
                    using (var entry = zip.CreateEntry(path).Open()) entry.Write(Bytes(text), 0, text.Length);
            return stream.ToArray();
        }

        public static byte[] Bytes(string text) => Encoding.ASCII.GetBytes(text);

        public Catalog Publish(string date, params PackageInfo[] packages)
        {
            var catalog = new Catalog
            {
                SchemaVersion = 1, Date = date, Release = "v1", Loader = packages[0], Mods = packages.Skip(1).ToList(),
                Game = new GameInfo { Version = "1", ExeSha256 = Hash.Of(Bytes("game exe")) },
            };
            Web[PackageStore.CatalogUrl] = Json.Write(catalog);
            lock (Zips) foreach (var p in packages) Web[p.DownloadUrl] = Zips[p];
            return Catalog = Catalog.Parse(Json.Write(catalog));
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            string url = request.RequestUri.AbsoluteUri;
            Requests.Add(url);
            OnRequest(url);
            if (!Online) throw new HttpRequestException("no network");
            var response = new HttpResponseMessage(HttpStatusCode.NotFound);
            if (Redirects.TryGetValue(url, out string target))
            {
                response.StatusCode = HttpStatusCode.Redirect;
                response.Headers.Location = new Uri(target);
            }
            else if (Web.TryGetValue(url, out var data))
            {
                response.StatusCode = HttpStatusCode.OK;
                response.Content = new ByteArrayContent(data);
            }
            return Task.FromResult(response);
        }

        public RepoHttp Http() => new RepoHttp(Catalog.RepoUrl, this);
        public PackageStore Store() => new PackageStore(Http(), Cache, n => BuiltIn.TryGetValue(n, out var d) ? new MemoryStream(d) : null, Log);
        public ModEngine Engine() => new ModEngine(Game, Store(), Log, () => GameRunning);

        public Task<ChangeResult> Install(params string[] ids) => Engine().ApplyAsync(new ChangeRequest { Install = ids.ToList() }, Catalog);
        public Task<ChangeResult> Remove(bool keep, params string[] ids) => Engine().ApplyAsync(new ChangeRequest { Remove = ids.ToList(), KeepSettings = keep }, Catalog);
        public Task<ChangeResult> RemoveAll(bool keep = true) => Engine().ApplyAsync(new ChangeRequest { RemoveAll = true, KeepSettings = keep }, Catalog);

        public ModStatus Status(string id) => Engine().Scan(Catalog).Mods.First(m => m.Package.Id == id);
        public string At(string path) => Path.Combine(Game, path.Replace('/', '\\'));
        public bool Has(string path) => File.Exists(At(path));
        public string Read(string path) => File.ReadAllText(At(path));

        public void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(At(path)));
            File.WriteAllText(At(path), text);
        }

        /// <summary>All files and folders of the game with their content, to check that nothing changed.</summary>
        public string Snapshot()
        {
            return string.Join("\n", Directory.EnumerateFileSystemEntries(Game, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal)
                .Select(p => p.Substring(Game.Length) + (File.Exists(p) ? "=" + Hash.OfFile(p) : "")));
        }

        protected override void Dispose(bool disposing)
        {
            if (Directory.Exists(Base)) Directory.Delete(Base, true);
            base.Dispose(disposing);
        }
    }
}
