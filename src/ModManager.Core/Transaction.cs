using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace PkModManager.Core
{
    /// <summary>
    /// A group of file changes that is applied completely or not at all. Every step is written to a journal before it is
    /// made, so that it can also be undone after a crash. Files are moved, never deleted, until Commit.
    /// </summary>
    public sealed class Transaction : IDisposable
    {
        public const string BackupFolder = SafePath.ManagerFolder + "/backup";
        private const string WorkFolder = SafePath.ManagerFolder + "/work";
        private const string JournalFile = WorkFolder + "/journal.txt";

        private readonly string root;
        private readonly string backupFolder;
        private readonly FileStream journal;
        private readonly List<FileEntry> written = new List<FileEntry>();
        private int counter;
        private bool closed;

        public Transaction(string root)
        {
            this.root = root;
            backupFolder = BackupFolder + "/" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
            Recover(root);
            try
            {
                Directory.CreateDirectory(Full(WorkFolder));
                journal = new FileStream(Full(JournalFile), FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            }
            catch (Exception e) when (IsFileError(e))
            {
                RemoveEmptyFolders(root);
                throw AppException.FromFileError(e, "mods");
            }
        }

        private string Full(string path) => SafePath.Full(root, path);

        /// <summary>Removes a file. It is really deleted only by Commit.</summary>
        public void Discard(string path) => Move(path, WorkFolder + "/old" + counter++);

        /// <summary>Moves a file to the backup folder and returns its new path.</summary>
        public string Backup(string path)
        {
            string target = backupFolder + "/" + path;
            Move(path, target);
            return target;
        }

        public void Move(string from, string to)
        {
            Try(from, () =>
            {
                CreateFolderFor(to);
                Note("MOVE", from, to);
                File.Move(Full(from), Full(to));
            });
        }

        /// <summary>Writes a new file. The target must be free.</summary>
        public void Put(string path, byte[] data)
        {
            Try(path, () =>
            {
                string staged = WorkFolder + "/new" + counter++, sha = Hash.Of(data);
                using (var file = new FileStream(Full(staged), FileMode.CreateNew))
                {
                    file.Write(data, 0, data.Length);
                    file.Flush(true);
                }
                CreateFolderFor(path);
                Note("PUT", path, sha);
                File.Move(Full(staged), Full(path));
                written.Add(new FileEntry { Path = path, Sha256 = sha });
            });
        }

        /// <summary>Checks the new files, then makes the changes final.</summary>
        public void Commit()
        {
            foreach (var file in written)
                Try(file.Path, () =>
                {
                    if (!File.Exists(Full(file.Path)) || Hash.OfFile(Full(file.Path)) != file.Sha256)
                        throw new AppException(ErrorKind.General, Path.GetFileName(file.Path)
                            + " disappeared right after it was copied. Your antivirus may have blocked it.");
                });
            Try(JournalFile, () =>
            {
                journal.Dispose();
                File.Delete(Full(JournalFile));
            });
            closed = true;
            DeleteWork(root);
        }

        /// <summary>Undoes everything if Commit was not reached.</summary>
        public void Dispose()
        {
            if (closed) return;
            closed = true;
            journal.Dispose();
            Recover(root);
        }

        /// <summary>Undoes an operation that was interrupted. Returns true if there was one.</summary>
        public static bool Recover(string root)
        {
            string journalPath = SafePath.Full(root, JournalFile);
            if (!File.Exists(journalPath))
            {
                DeleteWork(root);
                return false;
            }
            var errors = new List<Exception>();
            // A last line without its line break was cut by a crash: its step was never started.
            string text = File.ReadAllText(journalPath);
            var lines = text.Substring(0, text.LastIndexOf('\n') + 1).Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string[] step in lines.Reverse().Select(l => l.Split('|')))
            {
                try { Undo(root, step); }
                catch (Exception e) when (IsFileError(e)) { errors.Add(e); }
            }
            // The journal is kept if something is left to undo: it is tried again next time.
            if (errors.Count > 0)
                throw new AppException(ErrorKind.General, "Some files could not be put back yet. Close the game and other "
                    + "programs that use its folder, then open this app again.", new AggregateException(errors));
            File.Delete(journalPath);
            DeleteWork(root);
            return true;
        }

        private static void Undo(string root, string[] step)
        {
            if (step[0] == "DIR" && step.Length == 2)
            {
                string folder = SafePath.Full(root, step[1]);
                if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
            }
            else if (step[0] == "PUT" && step.Length == 3)
            {
                string file = SafePath.Full(root, step[1]);
                if (File.Exists(file) && Hash.OfFile(file) == step[2]) File.Delete(file);
            }
            else if (step[0] == "MOVE" && step.Length == 3)
            {
                string from = SafePath.Full(root, step[1]), to = SafePath.Full(root, step[2]);
                if (!File.Exists(to)) return;
                Directory.CreateDirectory(Path.GetDirectoryName(from));
                if (File.Exists(from))
                {
                    // Another program made this file again. Keep both.
                    from = SafePath.Full(root, BackupFolder + "/recovered-" + Guid.NewGuid().ToString("N") + "-" + Path.GetFileName(from));
                    Directory.CreateDirectory(Path.GetDirectoryName(from));
                }
                File.Move(to, from);
            }
        }

        /// <summary>Removes the folders of the mods that are empty.</summary>
        public static void RemoveEmptyFolders(string root)
        {
            string backups = SafePath.Full(root, BackupFolder);
            try
            {
                if (Directory.Exists(backups))
                    foreach (string folder in Directory.GetDirectories(backups, "*", SearchOption.AllDirectories).OrderByDescending(f => f.Length))
                        if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
            }
            catch (Exception e) when (IsFileError(e)) { }
            foreach (string name in new[] { BackupFolder, SafePath.ManagerFolder, "mods/plugins", "mods/licenses", "mods/config", "mods/logs", "mods" })
            {
                try
                {
                    string folder = SafePath.Full(root, name == "mods" ? "mods/x" : name);
                    if (name == "mods") folder = Path.GetDirectoryName(folder);
                    if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
                }
                catch (Exception e) when (IsFileError(e)) { }
            }
        }

        private static void DeleteWork(string root)
        {
            string work = SafePath.Full(root, WorkFolder);
            if (!Directory.Exists(work)) return;
            try
            {
                foreach (string file in Directory.GetFiles(work))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                    File.Delete(file);
                }
                Directory.Delete(work);
                string manager = Path.GetDirectoryName(work);
                if (!Directory.EnumerateFileSystemEntries(manager).Any()) RemoveEmptyFolders(root);
            }
            catch (Exception e) when (IsFileError(e)) { }
        }

        private void CreateFolderFor(string path)
        {
            var missing = new Stack<string>();
            for (int cut = path.LastIndexOf('/'); cut > 0; cut = path.LastIndexOf('/', cut - 1))
            {
                string folder = path.Substring(0, cut);
                if (folder == "mods" || Directory.Exists(Full(folder))) break;
                missing.Push(folder);
            }
            foreach (string folder in missing)
            {
                Note("DIR", folder);
                Directory.CreateDirectory(Full(folder));
            }
        }

        private void Note(params string[] step)
        {
            byte[] line = Encoding.UTF8.GetBytes(string.Join("|", step) + "\n");
            journal.Write(line, 0, line.Length);
            journal.Flush(true);
        }

        private static bool IsFileError(Exception e) => e is IOException || e is UnauthorizedAccessException || e is AppException;

        private static void Try(string path, Action action)
        {
            try { action(); }
            catch (Exception e) when (IsFileError(e)) { throw AppException.FromFileError(e, path); }
        }
    }
}
