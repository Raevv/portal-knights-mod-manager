using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using PkModManager.Core;

namespace PkModManager
{
    public enum Page { Folder, Mods, Settings }

    public sealed class MainViewModel : Bindable
    {
        [DataContract]
        private class SavedSettings
        {
            [DataMember(Name = "gameFolder")] public string GameFolder;
        }

        private readonly AppOptions options;
        private readonly Log log;
        private readonly PackageStore store;
        private CatalogResult catalog;
        private ScanResult scan;
        private ModEngine engine;
        private string gameFolder;
        private Version newerApp;
        private bool scanning;

        public MainViewModel(AppOptions options, Log log)
        {
            this.options = options;
            this.log = log;
            store = new PackageStore(new RepoHttp(Catalog.RepoUrl), Path.Combine(options.DataFolder, "cache"),
                name => Assembly.GetExecutingAssembly().GetManifestResourceStream("BuiltIn/" + name), log);

            bool Idle() => !Busy;
            ShowMods = new Command(() => { Page = Page.Mods; });
            ShowSettings = new Command(() => { Page = Page.Settings; });
            ChangeFolder = new Command(() => { Candidate = gameFolder; CheckCandidate(); Page = Page.Folder; }, Idle);
            CancelFolder = new Command(() => { Page = Page.Settings; });
            ConfirmFolder = new Command(async () => await OpenFolderAsync(GameFolder.FromUserPath(Candidate)), () => FolderIsGood && !Busy);
            MainAction = new Command(async row => await RunMainAsync((ModRow)row), Idle);
            RemoveMod = new Command(async row => await RemoveAsync((ModRow)row), Idle);
            UpdateAll = new Command(async () => await UpdateAllAsync(), Idle);
            RemoveAll = new Command(async () => await RemoveAllAsync(), () => !Busy && scan != null);
            LaunchGame = new Command(() => Open("steam://rungameid/" + GameFolder.SteamAppId, "Steam could not be opened. Start the game from Steam."), Idle);
            OpenGameFolder = new Command(() => Open(gameFolder, "The game folder could not be opened."));
            OpenLog = new Command(() => { log.Write("Log opened."); Open(log.FilePath, "The log could not be opened."); });
            OpenGitHub = new Command(() => Open(AppUpdate.RepoUrl, "The page could not be opened."));
            CopyDetails = new Command(DoCopyDetails);
        }

        public ICommand ShowMods { get; }
        public ICommand ShowSettings { get; }
        public ICommand ChangeFolder { get; }
        public ICommand CancelFolder { get; }
        public ICommand ConfirmFolder { get; }
        public ICommand MainAction { get; }
        public ICommand RemoveMod { get; }
        public ICommand UpdateAll { get; }
        public ICommand RemoveAll { get; }
        public ICommand LaunchGame { get; }
        public ICommand OpenGameFolder { get; }
        public ICommand OpenLog { get; }
        public ICommand OpenGitHub { get; }
        public ICommand CopyDetails { get; }

        /// <summary>Asks the window to put the keyboard focus back on a mod after its row was replaced.</summary>
        public event Action<string> FocusMod;

        public static Version AppVersion
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                return new Version(v.Major, v.Minor, v.Build);
            }
        }

        public string VersionText => "Version " + AppVersion;

        private Page page;
        public Page Page
        {
            get => page;
            private set
            {
                Set(ref page, value);
                foreach (string name in new[] { nameof(OnFolder), nameof(OnMods), nameof(OnSettings), nameof(ShowNavigation), nameof(CanCancelFolder) }) Changed(name);
            }
        }

        public bool OnFolder => page == Page.Folder;
        public bool OnMods => page == Page.Mods;
        public bool OnSettings => page == Page.Settings;
        public bool ShowNavigation => page != Page.Folder;
        public bool CanCancelFolder => gameFolder != null;

        private bool busy;
        public bool Busy
        {
            get => busy;
            private set
            {
                Set(ref busy, value);
                CommandManager.InvalidateRequerySuggested();
            }
        }

        private bool loading = true;
        public bool Loading { get => loading; private set => Set(ref loading, value); }

        // ---- Folder page ----

        private string candidate;
        public string Candidate
        {
            get => candidate;
            set { Set(ref candidate, value); CheckCandidate(); }
        }

        private string folderTitle = "Where is your game?";
        public string FolderTitle { get => folderTitle; private set => Set(ref folderTitle, value); }

        private string folderHint = "Choose the Portal Knights folder. You only need to do this once.";
        public string FolderHint { get => folderHint; private set => Set(ref folderHint, value); }

        private string folderMessage;
        public string FolderMessage { get => folderMessage; private set => Set(ref folderMessage, value); }

        private bool folderIsGood;
        public bool FolderIsGood { get => folderIsGood; private set => Set(ref folderIsGood, value); }

        private void CheckCandidate()
        {
            string folder = GameFolder.FromUserPath(candidate);
            FolderIsGood = folder != null;
            FolderMessage = folder != null ? "Portal Knights found."
                : string.IsNullOrWhiteSpace(candidate) ? ""
                : "The game is not in this folder. Choose the folder that contains " + GameFolder.ExeName + ".";
            CommandManager.InvalidateRequerySuggested();
        }

        // ---- Mods page ----

        public ObservableCollection<ModRow> Installed { get; } = new ObservableCollection<ModRow>();
        public ObservableCollection<ModRow> Available { get; } = new ObservableCollection<ModRow>();
        public ObservableCollection<string> Others { get; } = new ObservableCollection<string>();
        public ObservableCollection<Notice> Notices { get; } = new ObservableCollection<Notice>();
        public bool HasInstalled => Installed.Count > 0;
        public bool HasAvailable => Available.Count > 0;
        public bool HasOthers => Others.Count > 0;

        private string summary;
        public string Summary { get => summary; private set => Set(ref summary, value); }

        private bool canUpdateAll;
        public bool CanUpdateAll { get => canUpdateAll; private set => Set(ref canUpdateAll, value); }

        private Banner banner;
        public Banner Banner { get => banner; private set => Set(ref banner, value); }

        private Question question;
        public Question Question { get => question; private set { Set(ref question, value); Changed(nameof(HasQuestion)); } }
        public bool HasQuestion => question != null;

        private string gameFolderText;
        public string GameFolderText { get => gameFolderText; private set => Set(ref gameFolderText, value); }

        private string aboutText = "Portal Knights Mod Manager " + AppVersion + ". Unofficial, not made by the creators of the game.";
        public string AboutText { get => aboutText; private set => Set(ref aboutText, value); }

        // ---- Start ----

        public async Task StartAsync()
        {
            string saved = GameFolder.FromUserPath(options.GameFolder ?? LoadSettings().GameFolder);
            if (saved != null) await OpenFolderAsync(saved);
            else
            {
                string found = await Task.Run(() => GameFolder.FindInSteam());
                if (found != null)
                {
                    FolderTitle = "Welcome! Is this your game?";
                    FolderHint = "We found Portal Knights on this PC. You only need to do this once.";
                    Candidate = found;
                }
                Loading = false;
            }
            newerApp = await AppUpdate.FindAsync(new RepoHttp(AppUpdate.RepoUrl), AppVersion, log);
            if (newerApp != null)
            {
                AboutText = "Portal Knights Mod Manager " + AppVersion + ". Version " + newerApp + " is available.";
                ShowNotices();
            }
        }

        private async Task OpenFolderAsync(string folder)
        {
            if (folder == null) return;
            Loading = true;
            gameFolder = folder;
            GameFolderText = folder;
            engine = new ModEngine(folder, store, log);
            log.Write("App " + AppVersion + ", game folder: " + folder);
            SaveSettings();
            Banner = null;
            Page = Page.Mods;
            if (catalog == null || !catalog.Online) await LoadCatalogAsync();
            await RefreshAsync();
            Loading = false;
        }

        private async Task LoadCatalogAsync()
        {
            try { catalog = await Task.Run(() => store.LoadCatalogAsync()); }
            catch (AppException e) { ShowError("The mod list is not available.", e, new Command(async () => await RetryOnlineAsync())); }
        }

        private async Task RetryOnlineAsync()
        {
            Banner = null;
            Busy = true;
            await LoadCatalogAsync();
            Busy = false;
            await RefreshAsync();
        }

        /// <summary>Looks at the game folder again. Called at start, after each change and when the window comes back.</summary>
        public async Task RefreshAsync()
        {
            if (engine == null || catalog == null || Busy || scanning) return;
            scanning = true;
            try
            {
                var current = engine;
                scan = await Task.Run(() => { current.RecoverIfNeeded(); return current.Scan(catalog.Catalog); });
                ShowScan();
            }
            catch (Exception e) when (e is AppException || e is IOException || e is UnauthorizedAccessException)
            {
                if (!GameFolder.IsValid(gameFolder))
                {
                    Candidate = gameFolder;
                    Page = Page.Folder;
                }
                else ShowError("Your mods could not be read.", AppException.FromFileError(e, gameFolder), new Command(async () => { Banner = null; await RefreshAsync(); }));
            }
            finally
            {
                scanning = false;
                CommandManager.InvalidateRequerySuggested();
            }
        }

        private void ShowScan()
        {
            var installed = scan.Mods.Where(m => m.State != ModState.NotInstalled).ToList();
            var rows = installed.Select(ToRow).ToList();
            if (installed.Count > 0 && scan.Loader != LoaderState.Installed) rows.Insert(0, LoaderRow());
            Fill(Installed, rows, r => r.Key);
            Fill(Available, scan.Mods.Where(m => m.State == ModState.NotInstalled).Select(ToRow).ToList(), r => r.Key);
            Fill(Others, scan.Others, o => o);
            int updates = installed.Count(m => m.State == ModState.UpdateAvailable);
            Summary = (installed.Count == 0 ? "No mod installed yet" : installed.Count + " installed")
                + (updates == 1 ? ", 1 update available" : updates > 1 ? ", " + updates + " updates available" : "");
            CanUpdateAll = updates > 0;
            Changed(nameof(HasInstalled));
            Changed(nameof(HasAvailable));
            Changed(nameof(HasOthers));
            ShowNotices();
        }

        private static ModRow ToRow(ModStatus status)
        {
            var package = status.Package;
            bool update = status.State == ModState.UpdateAvailable;
            return new ModRow
            {
                Id = package.Id, Name = package.Name, Description = package.Description, IsBeta = package.IsBeta,
                Version = !update ? status.InstalledVersion ?? package.Version
                    : status.InstalledVersion == package.Version ? package.Version
                    : (status.InstalledVersion ?? "other version") + " \u2192 " + package.Version,
                MainText = update ? "Update" : status.State == ModState.NotInstalled ? "Install" : null,
                CanRemove = status.State != ModState.NotInstalled,
            };
        }

        private ModRow LoaderRow()
        {
            bool foreign = scan.Loader == LoaderState.Foreign, missing = scan.Loader == LoaderState.Missing;
            return new ModRow
            {
                Id = Catalog.LoaderId, Name = "Mod loader", Version = catalog.Catalog.Loader.Version,
                Description = missing ? "The mods need this file to start (dinput8.dll). It is missing."
                    : foreign ? "Another mod loader is installed. Your mods may not start with it."
                    : "The mods need this file to start. A new version is available.",
                MainText = missing ? "Install" : foreign ? "Replace" : "Update",
            };
        }

        private static void Fill<T>(ObservableCollection<T> list, List<T> items, Func<T, string> key)
        {
            if (list.Select(key).SequenceEqual(items.Select(key))) return;
            list.Clear();
            foreach (var item in items) list.Add(item);
        }

        private void ShowNotices()
        {
            Notices.Clear();
            if (newerApp != null || catalog?.AppTooOld == true)
                Notices.Add(new Notice
                {
                    Title = newerApp != null ? "Version " + newerApp + " of this app is available." : "Please update this app.",
                    Text = newerApp != null ? "" : "The newest mod list needs a newer version. An older list is shown for now.",
                    ButtonText = "Open download page",
                    Command = new Command(() => Open(AppUpdate.DownloadPage, "The page could not be opened.")),
                });
            if (catalog != null && !catalog.Online && !catalog.AppTooOld)
                Notices.Add(new Notice
                {
                    Title = "Offline mode.", Text = "The mods saved on this PC are used.", ButtonText = "Try again",
                    Command = new Command(async () => await RetryOnlineAsync(), () => !Busy),
                });
            if (scan != null && !scan.KnownGame)
                Notices.Add(new Notice
                {
                    Title = "Your game has another version.",
                    Text = "These mods were made for Portal Knights " + catalog.Catalog.Game.Version + ". Some of them may turn themselves off.",
                });
        }

        // ---- Actions ----

        private Task RunMainAsync(ModRow row)
        {
            bool isLoader = row.Id == Catalog.LoaderId;
            bool update = row.MainText == "Update";
            return ChangeAsync(new ChangeRequest { Install = { row.Id } }, new[] { row }, update ? "Updating..." : "Installing...",
                row.Name + (update ? " is up to date." : " is installed."),
                isLoader ? "Your mods will start with the game." : "It will be there the next time you start the game.",
                row.Name + (update ? " was not updated." : " was not installed."), row.Id);
        }

        private Task UpdateAllAsync()
        {
            var ids = scan.Mods.Where(m => m.State == ModState.UpdateAvailable).Select(m => m.Package.Id).ToList();
            var rows = Installed.Where(r => r.HasMain).ToList();
            return ChangeAsync(new ChangeRequest { Install = ids }, rows, "Updating...", "Your mods are up to date.", "Your settings were kept.", "Your mods were not updated.", ids.First());
        }

        private async Task RemoveAsync(ModRow row)
        {
            var ask = new Question { Title = "Remove " + row.Name + "?", Text = "You can install it again at any time.", YesText = "Remove", OptionText = "Keep my settings for this mod" };
            if (!await AskAsync(ask)) return;
            await ChangeAsync(new ChangeRequest { Remove = { row.Id }, KeepSettings = ask.Option }, new[] { row }, "Removing...",
                row.Name + " was removed.", ask.Option ? "Its settings were kept." : "Its settings were deleted too.", row.Name + " was not removed.", row.Id);
        }

        private async Task RemoveAllAsync()
        {
            var ask = new Question
            {
                Title = "Uninstall everything?", YesText = "Uninstall everything", OptionText = "Keep my settings for these mods",
                Text = "This removes the mods of this app and their mod loader. Your saves, your game and other mods are not touched.",
            };
            if (!await AskAsync(ask)) return;
            Page = Page.Mods;
            await ChangeAsync(new ChangeRequest { RemoveAll = true, KeepSettings = ask.Option }, Installed.ToList(), "Removing...",
                "The mods were removed.", ask.Option ? "Your settings were kept." : "Your settings were deleted too.", "The mods were not removed.", null);
        }

        private async Task ChangeAsync(ChangeRequest request, IList<ModRow> rows, string busyText, string goodTitle, string goodText, string badTitle, string focusId)
        {
            if (Busy) return;
            Banner = null;
            Busy = true;
            foreach (var row in rows) { row.Progress = 0; row.BusyText = busyText; }
            AppException error = null;
            try
            {
                var progress = new Progress<double>(p => { foreach (var row in rows) row.Progress = p; });
                var result = await Task.Run(() => engine.ApplyAsync(request, catalog.Catalog, ((IProgress<double>)progress).Report));
                Banner = new Banner { Title = goodTitle, Text = goodText + Extra(request, result) };
            }
            catch (AppException e) { error = e; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { error = AppException.FromFileError(e, ""); }
            finally
            {
                foreach (var row in rows) row.BusyText = null;
                Busy = false;
            }
            await RefreshAsync();
            if (error == null)
            {
                FocusMod?.Invoke(focusId);
                return;
            }

            log.Write(badTitle + " " + error);
            var retry = new Command(async () => await ChangeAsync(request, rows, busyText, goodTitle, goodText, badTitle, focusId), () => !Busy);
            if (error.Kind == ErrorKind.ForeignLoader)
            {
                bool yes = await AskAsync(new Question
                {
                    Title = "Another mod loader was found", YesText = "Back up and replace",
                    Text = "Your game folder already has a dinput8.dll file from another mod. These mods need their own version of this file.\n\n"
                        + "If you replace it, the other mod may stop working. We will keep a backup and put it back when you uninstall.",
                });
                if (!yes) return;
                request.ReplaceForeignLoader = true;
                await ChangeAsync(request, rows, busyText, goodTitle, goodText, badTitle, focusId);
            }
            else if (error.Kind == ErrorKind.NeedsAdmin && !IsAdmin()) await OfferAdminAsync(badTitle, error, retry);
            else ShowError(badTitle, error, retry);
        }

        private static string Extra(ChangeRequest request, ChangeResult result)
        {
            string text = "";
            if (result.ForeignLoaderRestored) text += " Your previous dinput8.dll is back.";
            else if (request.RemoveAll && !result.LoaderRemoved) text += " The mod loader stays, because other mods use it.";
            if (result.Backups.Count > 0) text += " Older files were moved to mods\\manager\\backup.";
            return text;
        }

        private async Task OfferAdminAsync(string badTitle, AppException error, ICommand retry)
        {
            bool yes = await AskAsync(new Question
            {
                Title = "Administrator rights are needed", YesText = "Restart as administrator",
                Text = "Windows protects your game folder, so this app cannot change it. Nothing was changed.\n\n"
                    + "You can restart the app as administrator. Windows will ask you to confirm.",
            });
            if (yes)
            {
                try
                {
                    Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, AppOptions.ForRestart(gameFolder, options.DataFolder)) { Verb = "runas", UseShellExecute = true })?.Dispose();
                    Application.Current.Shutdown();
                    return;
                }
                catch (Win32Exception e) { log.Write("Restart as administrator was refused: " + e.Message); }
            }
            ShowError(badTitle, error, retry);
        }

        private static bool IsAdmin()
        {
            using (var identity = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }

        private Task<bool> AskAsync(Question ask)
        {
            var answer = new TaskCompletionSource<bool>();
            void Close(bool yes)
            {
                Question = null;
                answer.TrySetResult(yes);
            }
            ask.Yes = new Command(() => Close(true));
            ask.No = new Command(() => Close(false));
            Question = ask;
            return answer.Task;
        }

        private void ShowError(string title, AppException error, ICommand retry)
        {
            Banner = new Banner
            {
                IsError = true, Title = title, Text = error.Message, Retry = retry,
                Details = Log.HideUser("Portal Knights Mod Manager " + AppVersion + "\r\nWindows: " + Environment.OSVersion.Version
                    + "\r\nMod list: " + catalog?.Catalog?.Release + (catalog?.Online == true ? " (online)" : " (offline)")
                    + "\r\nGame folder: " + gameFolder + "\r\n" + title + "\r\n" + error),
            };
        }

        private void DoCopyDetails()
        {
            if (Banner?.Details == null) return;
            try { Clipboard.SetDataObject(Banner.Details, true); }
            catch (System.Runtime.InteropServices.COMException e) { log.Write("Copy failed: " + e.Message); }
        }

        private void Open(string target, string errorText)
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose(); }
            catch (Exception e) when (e is Win32Exception || e is IOException)
            {
                Page = Page.Mods;
                ShowError("That did not work.", new AppException(ErrorKind.General, errorText, e), null);
            }
        }

        // ---- Saved settings ----

        private string SettingsPath => Path.Combine(options.DataFolder, "settings.json");

        private SavedSettings LoadSettings()
        {
            try
            {
                if (File.Exists(SettingsPath)) return Json.Read<SavedSettings>(File.ReadAllBytes(SettingsPath)) ?? new SavedSettings();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is SerializationException || e is System.Xml.XmlException) { }
            return new SavedSettings();
        }

        private void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(options.DataFolder);
                File.WriteAllBytes(SettingsPath, Json.Write(new SavedSettings { GameFolder = gameFolder }));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { log.Write("Settings not saved: " + e.Message); }
        }
    }
}
