using System;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading.Tasks;
using PkModManager.Core;
using Xunit;

namespace PkModManager.Tests
{
    public sealed class EngineTests : IDisposable
    {
        private readonly FakeWorld w = new FakeWorld();
        public void Dispose() => w.Dispose();

        private static async Task<AppException> Fails(ErrorKind kind, Func<Task> action)
        {
            var e = await Assert.ThrowsAsync<AppException>(action);
            Assert.Equal(kind, e.Kind);
            return e;
        }

        private void UpdateAvailable() => w.Publish("2026-02-01T00:00:00Z", FakeWorld.Loader("2"), FakeWorld.Mod("alpha", "2"), FakeWorld.Mod("beta", "1"));

        [Fact]
        public async Task Install_adds_only_the_chosen_mod_and_the_loader()
        {
            await w.Install("alpha");
            Assert.Equal("loader 1", w.Read("dinput8.dll"));
            Assert.True(w.Has("mods/plugins/alpha.dll"));
            Assert.False(w.Has("mods/plugins/beta.dll"));
            Assert.Equal(ModState.Installed, w.Status("alpha").State);
            Assert.Equal(ModState.NotInstalled, w.Status("beta").State);
            Assert.False(Directory.Exists(w.At("mods/manager/work")));
        }

        [Fact]
        public async Task Adding_a_second_mod_leaves_the_first_one_alone()
        {
            await w.Install("alpha");
            var before = File.GetCreationTimeUtc(w.At("mods/plugins/alpha.dll"));
            await w.Install("beta");
            Assert.Equal(before, File.GetCreationTimeUtc(w.At("mods/plugins/alpha.dll")));
            Assert.Equal(1, w.Requests.Count(r => r.EndsWith("loader.zip")));
        }

        [Fact]
        public async Task Dependencies_between_mods_are_installed_and_protected()
        {
            w.Publish("2026-01-01T00:00:00Z", FakeWorld.Loader("1"), FakeWorld.Mod("alpha", "1"), FakeWorld.Mod("beta", "1", "alpha"));
            await w.Install("beta");
            Assert.True(w.Has("mods/plugins/alpha.dll"));
            var e = await Fails(ErrorKind.General, () => w.Remove(true, "alpha"));
            Assert.Contains("BETA needs ALPHA", e.Message);
        }

        [Fact]
        public async Task Update_keeps_the_settings()
        {
            await w.Install("alpha");
            w.Write("mods/config/alpha.ini", "my settings");
            w.Write("mods/config/alpha.png", "my own picture");
            UpdateAvailable();
            Assert.Equal(ModState.UpdateAvailable, w.Status("alpha").State);
            Assert.Equal("1", w.Status("alpha").InstalledVersion);
            await w.Install("alpha");
            Assert.Equal("alpha dll 2", w.Read("mods/plugins/alpha.dll"));
            Assert.Equal("loader 2", w.Read("dinput8.dll"));
            Assert.Equal("my settings", w.Read("mods/config/alpha.ini"));
            Assert.Equal("my own picture", w.Read("mods/config/alpha.png"));
            Assert.False(Directory.Exists(w.At("mods/manager/backup")));
        }

        [Fact]
        public async Task Update_replaces_a_picture_that_was_not_changed()
        {
            await w.Install("alpha");
            UpdateAvailable();
            await w.Install("alpha");
            Assert.Equal("alpha picture 2", w.Read("mods/config/alpha.png"));
        }

        [Fact]
        public async Task Older_offline_list_does_not_offer_a_downgrade()
        {
            var old = w.Catalog;
            UpdateAvailable();
            await w.Install("alpha");
            w.Catalog = old;
            Assert.Equal(ModState.Installed, w.Status("alpha").State);
            Assert.Equal("2", w.Status("alpha").InstalledVersion);
            Assert.Equal(LoaderState.Installed, w.Engine().Scan(old).Loader);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Remove_asks_about_settings(bool keep)
        {
            await w.Install("alpha", "beta");
            w.Write("mods/config/alpha.ini", "my settings");
            await w.Remove(keep, "alpha");
            Assert.False(w.Has("mods/plugins/alpha.dll"));
            Assert.Equal(keep, w.Has("mods/config/alpha.ini"));
            Assert.True(w.Has("dinput8.dll"));
            Assert.True(w.Has("mods/plugins/beta.dll"));
        }

        [Fact]
        public async Task Removing_the_last_mod_removes_the_loader()
        {
            string before = w.Snapshot();
            await w.Install("alpha");
            Assert.True((await w.Remove(true, "alpha")).LoaderRemoved);
            Assert.Equal(before, w.Snapshot());
        }

        [Fact]
        public async Task Remove_all_never_touches_other_files()
        {
            await w.Install("alpha", "beta");
            w.Write("mods/plugins/friend.dll", "someone else");
            w.Write("mods/config/friend.ini", "someone else");
            w.Write("mods/config/alpha.ini", "x");
            await w.RemoveAll(false);
            Assert.True(w.Has("mods/plugins/friend.dll"));
            Assert.True(w.Has("mods/config/friend.ini"));
            Assert.False(w.Has("mods/config/alpha.ini"));
            Assert.True(w.Has("dinput8.dll")); // The other mod still needs it.
            Assert.Equal("reshade", w.Read("dxgi.dll"));
            Assert.Equal("game data", w.Read("core_game.kfc_data"));
            Assert.Contains("friend.dll", w.Engine().Scan(w.Catalog).Others);
        }

        [Fact]
        public async Task Mods_installed_by_hand_are_recognized_and_removable()
        {
            await w.Install("alpha", "beta");
            File.Delete(w.At("mods/manager/installed.json"));
            Assert.Equal(ModState.Installed, w.Status("alpha").State);
            Assert.Equal("1", w.Status("alpha").InstalledVersion);
            await w.RemoveAll();
            Assert.False(w.Has("mods/plugins/alpha.dll"));
            Assert.False(w.Has("dinput8.dll"));
        }

        [Fact]
        public async Task Unknown_version_is_backed_up_before_the_update()
        {
            w.Write("mods/plugins/alpha.dll", "unknown build");
            Assert.Equal(ModState.UpdateAvailable, w.Status("alpha").State);
            Assert.Null(w.Status("alpha").InstalledVersion);
            var result = await w.Install("alpha");
            Assert.Equal("unknown build", w.Read(Assert.Single(result.Backups)));
        }

        [Fact]
        public async Task Old_file_names_are_shown_and_moved_to_the_backup()
        {
            w.Write("mods/plugins/old_alpha.dll", "old");
            Assert.Equal(ModState.UpdateAvailable, w.Status("alpha").State);
            Assert.DoesNotContain("old_alpha.dll", w.Engine().Scan(w.Catalog).Others);
            var result = await w.Install("alpha");
            Assert.False(w.Has("mods/plugins/old_alpha.dll"));
            Assert.Equal("old", w.Read(Assert.Single(result.Backups)));
            Assert.Equal(ModState.Installed, w.Status("alpha").State);
        }

        [Fact]
        public async Task Another_loader_needs_a_yes_and_comes_back()
        {
            w.Write("dinput8.dll", "foreign loader");
            string before = w.Snapshot();
            Assert.Equal(LoaderState.Foreign, w.Engine().Scan(w.Catalog).Loader);
            await Fails(ErrorKind.ForeignLoader, () => w.Install("alpha"));
            Assert.Equal(before, w.Snapshot());

            await w.Engine().ApplyAsync(new ChangeRequest { Install = { "alpha" }, ReplaceForeignLoader = true }, w.Catalog);
            Assert.Equal("loader 1", w.Read("dinput8.dll"));
            UpdateAvailable();
            await w.Install("alpha"); // The backup must survive an update.
            Assert.True((await w.RemoveAll()).ForeignLoaderRestored);
            Assert.Equal("foreign loader", w.Read("dinput8.dll"));
            Assert.Equal(before, w.Snapshot());
        }

        [Fact]
        public async Task A_loader_replaced_later_by_the_player_is_not_removed()
        {
            await w.Install("alpha");
            w.Write("dinput8.dll", "put there by the player");
            await w.RemoveAll();
            Assert.Equal("put there by the player", w.Read("dinput8.dll"));
        }

        [Fact]
        public async Task Running_game_blocks_every_change()
        {
            string before = w.Snapshot();
            w.GameRunning = true;
            await Fails(ErrorKind.GameRunning, () => w.Install("alpha"));
            Assert.Equal(before, w.Snapshot());
        }

        [Fact]
        public async Task Game_started_during_the_download_blocks_the_change()
        {
            string before = w.Snapshot();
            w.OnRequest = _ => w.GameRunning = true;
            await Fails(ErrorKind.GameRunning, () => w.Install("alpha"));
            Assert.Equal(before, w.Snapshot());
        }

        [Fact]
        public async Task Damaged_zip_changes_nothing()
        {
            string before = w.Snapshot();
            string url = w.Catalog.Find("alpha").DownloadUrl;
            w.Web[url] = (byte[])w.Web[url].Clone();
            w.Web[url][20] ^= 1;
            await Fails(ErrorKind.BadDownload, () => w.Install("alpha"));
            Assert.Equal(before, w.Snapshot());
        }

        [Fact]
        public async Task Connection_lost_between_two_downloads_changes_nothing()
        {
            string before = w.Snapshot();
            w.OnRequest = url => { if (url.EndsWith("alpha.zip")) w.Online = false; };
            await Fails(ErrorKind.Network, () => w.Install("alpha"));
            Assert.Equal(before, w.Snapshot());
        }

        [Fact]
        public async Task Read_only_folder_asks_for_admin_rights()
        {
            string before = w.Snapshot();
            var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User,
                FileSystemRights.CreateFiles | FileSystemRights.CreateDirectories | FileSystemRights.Delete, AccessControlType.Deny);
            var security = Directory.GetAccessControl(w.Game);
            security.AddAccessRule(rule);
            Directory.SetAccessControl(w.Game, security);
            try { await Fails(ErrorKind.NeedsAdmin, () => w.Install("alpha")); }
            finally
            {
                security.RemoveAccessRule(rule);
                Directory.SetAccessControl(w.Game, security);
            }
            Assert.Equal(before, w.Snapshot());
        }

        [Fact]
        public async Task Locked_file_in_the_middle_of_an_update_undoes_everything()
        {
            await w.Install("alpha", "beta");
            w.Write("mods/config/alpha.ini", "mine");
            w.Publish("2026-02-01T00:00:00Z", FakeWorld.Loader("2"), FakeWorld.Mod("alpha", "2"), FakeWorld.Mod("beta", "2"));
            string before = w.Snapshot();
            // Readable but not movable: the loader and alpha are already replaced when beta fails.
            using (new FileStream(w.At("mods/plugins/beta.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var e = await Fails(ErrorKind.FileInUse, () => w.Install("alpha", "beta"));
                Assert.Contains("beta.dll", e.Message);
            }
            Assert.Equal(before, w.Snapshot());
        }

        [Fact]
        public async Task Locked_file_during_a_removal_undoes_everything()
        {
            await w.Install("alpha", "beta");
            string before = w.Snapshot();
            using (new FileStream(w.At("mods/plugins/beta.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
                await Fails(ErrorKind.FileInUse, () => w.RemoveAll());
            Assert.Equal(before, w.Snapshot());
        }

        [Fact]
        public async Task Interrupted_change_is_undone_at_the_next_start()
        {
            await w.Install("alpha");
            string before = w.Snapshot();
            // What a power cut leaves: the old file is moved away, the new one is there, the last line is cut.
            w.Write("mods/manager/work/journal.txt",
                "MOVE|mods/plugins/alpha.dll|mods/manager/work/old0\nPUT|mods/plugins/alpha.dll|" + Hash.Of(FakeWorld.Bytes("new")) + "\nMOVE|mods/pl");
            File.Move(w.At("mods/plugins/alpha.dll"), w.At("mods/manager/work/old0"));
            w.Write("mods/plugins/alpha.dll", "new");
            w.Engine().RecoverIfNeeded();
            Assert.Equal(before, w.Snapshot());
        }

        [Fact]
        public async Task Edited_tracking_file_cannot_delete_game_files()
        {
            await w.Install("alpha");
            string tracking = w.Read("mods/manager/installed.json");
            string exeSha = Hash.OfFile(w.At(GameFolder.ExeName));
            w.Write("mods/manager/installed.json", tracking.Replace("\"files\": [", "\"files\": [ {\"path\":\"" + GameFolder.ExeName
                + "\",\"sha256\":\"" + exeSha + "\"}, {\"path\":\"mods/../core_game.kfc_data\",\"sha256\":\"x\"},"));
            Assert.Contains(GameFolder.ExeName, w.Read("mods/manager/installed.json"));
            await w.RemoveAll(false);
            Assert.True(w.Has(GameFolder.ExeName));
            Assert.True(w.Has("core_game.kfc_data"));
        }

        [Fact]
        public async Task Damaged_tracking_file_is_not_a_problem()
        {
            await w.Install("alpha");
            w.Write("mods/manager/installed.json", "{ not json");
            Assert.Equal(ModState.Installed, w.Status("alpha").State);
            await w.Remove(true, "alpha");
            Assert.False(w.Has("mods/plugins/alpha.dll"));
        }

        [Fact]
        public async Task Mod_that_left_the_list_can_still_be_removed()
        {
            await w.Install("alpha", "beta");
            w.Publish("2026-03-01T00:00:00Z", FakeWorld.Loader("1"), FakeWorld.Mod("alpha", "1"));
            Assert.Equal(ModState.Installed, w.Status("beta").State);
            await w.Remove(true, "beta");
            Assert.False(w.Has("mods/plugins/beta.dll"));
            Assert.True(w.Has("mods/plugins/alpha.dll"));
        }

        [Fact]
        public void Steam_library_on_another_disk_is_found()
        {
            string steam = Path.Combine(w.Base, "steam"), library = Path.Combine(w.Base, "library");
            Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
            File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), "\"0\" { \"path\"  \"" + library.Replace("\\", "\\\\") + "\" }");
            string game = Path.Combine(library, "steamapps", "common", "Portal Knights");
            Directory.CreateDirectory(game);
            Assert.Null(GameFolder.FindInSteam(steam));
            File.WriteAllText(Path.Combine(game, GameFolder.ExeName), "");
            Assert.Equal(game, GameFolder.FindInSteam(steam));
            Assert.Equal(game, GameFolder.FromUserPath("\"" + Path.Combine(game, GameFolder.ExeName) + "\""));
        }
    }
}
