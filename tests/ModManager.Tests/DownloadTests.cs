using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using PkModManager.Core;
using Xunit;

namespace PkModManager.Tests
{
    public sealed class DownloadTests : IDisposable
    {
        private readonly FakeWorld w = new FakeWorld();
        public void Dispose() => w.Dispose();

        [Theory]
        [InlineData("mods/plugins/a.dll", true)]
        [InlineData("dinput8.dll", true)]
        [InlineData("mods/../portal_knights_x64.exe", false)]
        [InlineData("../dinput8.dll", false)]
        [InlineData("mods\\..\\..\\a.dll", false)]
        [InlineData("/mods/a.dll", false)]
        [InlineData("C:/Windows/a.dll", false)]
        [InlineData("mods/a.dll:stream", false)]
        [InlineData("mods/plugins/a.dll.", false)]
        [InlineData("mods/CON.txt", false)]
        [InlineData("mods//a.dll", false)]
        [InlineData("portal_knights_x64.exe", false)]
        [InlineData("dxgi.dll", false)]
        [InlineData("mods/manager/installed.json", false)]
        [InlineData("", false)]
        public void Only_mod_paths_are_allowed(string path, bool allowed) => Assert.Equal(allowed, SafePath.IsAllowed(path));

        [Theory]
        [InlineData("../evil.dll")]
        [InlineData("mods/plugins/extra.dll")]
        public void Zip_with_an_unexpected_file_is_refused(string path)
        {
            var package = FakeWorld.Package("x", "1", ("mods/plugins/x.dll", "x"));
            byte[] zip = FakeWorld.MakeZip(("mods/plugins/x.dll", "x"), (path, "evil"));
            Assert.Throws<AppException>(() => PackageStore.Unzip(zip, package));
        }

        [Fact]
        public void Mod_list_with_a_path_outside_the_mods_is_refused()
        {
            Assert.Throws<AppException>(() => w.Publish("", FakeWorld.Loader("1"),
                FakeWorld.Package("bad", "1", ("mods/plugins/a.dll", "a"), ("../../evil.dll", "b"))));
            Assert.Throws<AppException>(() => w.Publish("", FakeWorld.Loader("1"),
                FakeWorld.Package("bad", "1", ("mods/plugins/a.dll", "a"), ("dinput8.dll", "b"))));
        }

        [Theory]
        [InlineData("http://github.com/Raevv/portal-knights-mods/releases/download/v1/a.zip")]
        [InlineData("https://github.com/Someone/portal-knights-mods/releases/download/v1/a.zip")]
        [InlineData("https://github.com/Raevv/portal-knights-mods/releases/download/../../../../Someone/x/a.zip")]
        [InlineData("https://github.com.evil.com/Raevv/portal-knights-mods/releases/download/v1/a.zip")]
        public void Links_outside_the_repository_are_refused(string url)
        {
            var mod = FakeWorld.Mod("alpha", "1");
            lock (FakeWorld.Zips) w.Web[url] = FakeWorld.Zips[mod];
            mod.DownloadUrl = url;
            Assert.Throws<AppException>(() => w.Publish("", FakeWorld.Loader("1"), mod));
        }

        [Theory]
        [InlineData("https://release-assets.githubusercontent.com/file?token=1", true)]
        [InlineData("https://evil.com/file", false)]
        [InlineData("http://release-assets.githubusercontent.com/file", false)]
        public async Task Redirects_only_go_to_GitHub(string target, bool allowed)
        {
            w.Web[target] = w.Web[PackageStore.CatalogUrl];
            w.Redirects[PackageStore.CatalogUrl] = target;
            var get = w.Http().GetAsync(PackageStore.CatalogUrl, 100000);
            if (allowed) Assert.NotEmpty(await get);
            else
            {
                await Assert.ThrowsAsync<AppException>(() => get);
                Assert.DoesNotContain(target, w.Requests);
            }
        }

        [Fact]
        public async Task Offline_uses_the_cache()
        {
            Assert.True((await w.Store().LoadCatalogAsync()).Online);
            await w.Install("alpha");
            await w.RemoveAll();
            w.Online = false;
            var result = await w.Store().LoadCatalogAsync();
            Assert.False(result.Online);
            await w.Install("alpha");
            Assert.True(w.Has("mods/plugins/alpha.dll"));
        }

        [Fact]
        public async Task Offline_without_cache_uses_the_built_in_copy()
        {
            w.BuiltIn["mods.json"] = w.Web[PackageStore.CatalogUrl];
            w.BuiltIn["loader.zip"] = w.Web[w.Catalog.Loader.DownloadUrl];
            w.BuiltIn["alpha.zip"] = w.Web[w.Catalog.Find("alpha").DownloadUrl];
            w.Online = false;
            Assert.False((await w.Store().LoadCatalogAsync()).Online);
            await w.Install("alpha");
            Assert.True(w.Has("mods/plugins/alpha.dll"));
        }

        [Fact]
        public async Task Damaged_cache_is_downloaded_again()
        {
            Directory.CreateDirectory(w.Cache);
            File.WriteAllText(Path.Combine(w.Cache, w.Catalog.Find("alpha").Sha256 + ".zip"), "broken");
            await w.Install("alpha");
            Assert.True(w.Has("mods/plugins/alpha.dll"));
        }

        [Fact]
        public async Task Newer_format_asks_for_an_app_update_and_still_works()
        {
            await w.Store().LoadCatalogAsync();
            w.Web[PackageStore.CatalogUrl] = Encoding.ASCII.GetBytes("{\"schemaVersion\":2,\"mods\":\"another format\"}");
            var result = await w.Store().LoadCatalogAsync();
            Assert.True(result.AppTooOld);
            Assert.Equal(2, result.Catalog.Mods.Count);
        }

        [Theory]
        [InlineData("<html>login</html>")]
        [InlineData("")]
        [InlineData("[]")]
        [InlineData("{\"schemaVersion\":1}")]
        public async Task Damaged_online_list_uses_the_cache(string text)
        {
            await w.Store().LoadCatalogAsync();
            w.Web[PackageStore.CatalogUrl] = Encoding.ASCII.GetBytes(text);
            var result = await w.Store().LoadCatalogAsync();
            Assert.False(result.Online);
            Assert.Equal(2, result.Catalog.Mods.Count);
        }

        [Fact]
        public async Task App_update_is_only_reported_when_newer()
        {
            var http = new RepoHttp(AppUpdate.RepoUrl, w);
            Assert.Null(await AppUpdate.FindAsync(http, new Version(1, 0, 0), w.Log));
            w.Web[AppUpdate.DownloadPage + "/download/app.json"] = Encoding.ASCII.GetBytes("{\"version\":\"1.0.1\"}");
            Assert.Equal(new Version(1, 0, 1), await AppUpdate.FindAsync(http, new Version(1, 0, 0), w.Log));
            Assert.Null(await AppUpdate.FindAsync(http, new Version(1, 0, 1), w.Log));
        }

        /// <summary>Runs with the real release files if PKMM_DIST points to them (scripts\test.ps1 sets it).</summary>
        [Fact]
        public async Task Real_release_installs_and_uninstalls()
        {
            string dist = Environment.GetEnvironmentVariable("PKMM_DIST");
            if (string.IsNullOrEmpty(dist)) return;
            foreach (string file in Directory.GetFiles(dist)) w.BuiltIn[Path.GetFileName(file)] = File.ReadAllBytes(file);
            w.Web.Clear();
            string before = w.Snapshot();
            w.Catalog = (await w.Store().LoadCatalogAsync()).Catalog;
            await w.Install(w.Catalog.Mods.Select(m => m.Id).ToArray());
            var scan = w.Engine().Scan(w.Catalog);
            Assert.All(scan.Mods, m => Assert.Equal(ModState.Installed, m.State));
            Assert.Equal(LoaderState.Installed, scan.Loader);
            await w.RemoveAll();
            Assert.Equal(before, w.Snapshot());
        }
    }
}
