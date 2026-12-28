using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using PkModManager.Core;

namespace PkModManager
{
    public partial class App : Application
    {
        private Mutex single;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            var options = AppOptions.Parse(e.Args);
            single = new Mutex(false, @"Local\PortalKnightsModManager");
            bool first;
            // After "restart as administrator", the old window needs a moment to close.
            try { first = single.WaitOne(options.Restarted ? 10000 : 0); }
            catch (AbandonedMutexException) { first = true; }
            if (!first)
            {
                ShowOtherWindow();
                Shutdown();
                return;
            }

            var log = new Log(Path.Combine(options.DataFolder, "app.log"));
            DispatcherUnhandledException += (s, a) =>
            {
                log.Write("Unexpected error. " + a.Exception);
                MessageBox.Show("Something went wrong and the app must close.\n\nThe details are in the log:\n" + log.FilePath,
                    "Portal Knights Mod Manager", MessageBoxButton.OK, MessageBoxImage.Error);
                a.Handled = true;
                Shutdown(1);
            };
            MainWindow = new MainWindow(new MainViewModel(options, log));
            MainWindow.Show();
        }

        private static void ShowOtherWindow()
        {
            using (var me = Process.GetCurrentProcess())
            {
                var other = Process.GetProcessesByName(me.ProcessName).FirstOrDefault(p => p.Id != me.Id && p.MainWindowHandle != IntPtr.Zero);
                if (other == null) return;
                ShowWindow(other.MainWindowHandle, 9);
                SetForegroundWindow(other.MainWindowHandle);
            }
        }

        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    }
}
