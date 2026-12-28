using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using PkModManager.Core;

namespace PkModManager
{
    public partial class MainWindow : Window
    {
        private readonly MainViewModel model;
        private IInputElement focusBeforeQuestion;

        public MainWindow(MainViewModel model)
        {
            this.model = model;
            DataContext = model;
            InitializeComponent();
            // On a small screen or with a large Windows scale, the list scrolls instead.
            Width = Math.Min(Width, SystemParameters.WorkArea.Width);
            Height = Math.Min(Height, SystemParameters.WorkArea.Height);
            model.PropertyChanged += OnModelChanged;
            model.FocusMod += id => Later(() => FindButton(this, id)?.Focus());
            Loaded += async (s, e) => await model.StartAsync();
            Activated += async (s, e) => { if (!model.Loading) await model.RefreshAsync(); };
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            IntPtr window = new WindowInteropHelper(this).Handle;
            int dark = 1, color = 0x1F1619; // Title bar color, as BGR.
            DwmSetWindowAttribute(window, 20, ref dark, 4);
            DwmSetWindowAttribute(window, 35, ref color, 4);
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            // Files are being changed. It takes a moment, and an interrupted change is undone at the next start anyway.
            if (model.Busy) e.Cancel = true;
            base.OnClosing(e);
        }

        private void OnModelChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainViewModel.Question))
            {
                if (model.Question != null)
                {
                    focusBeforeQuestion = Keyboard.FocusedElement;
                    Later(() => NoButton.Focus());
                }
                else Later(() => focusBeforeQuestion?.Focus());
            }
            else if (e.PropertyName == nameof(MainViewModel.Banner) && model.Banner != null)
                Later(() =>
                {
                    ModsScroll.ScrollToTop();
                    UIElementAutomationPeer.CreatePeerForElement(BannerText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
                    if (model.Banner?.CanRetry == true) RetryButton.Focus();
                });
        }

        private void Later(Action action) => Dispatcher.BeginInvoke(DispatcherPriority.Input, action);

        private static Button FindButton(DependencyObject parent, string id)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is Button button && button.IsVisible && button.IsEnabled && (button.DataContext as ModRow)?.Id == id && id != null) return button;
                var found = FindButton(child, id);
                if (found != null) return found;
            }
            return null;
        }

        private void OnKey(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape || model.Question == null) return;
            model.Question.No.Execute(null);
            e.Handled = true;
        }

        private void OnBrowse(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Select " + GameFolder.ExeName,
                Filter = "Portal Knights (" + GameFolder.ExeName + ")|" + GameFolder.ExeName,
                InitialDirectory = GameFolder.FromUserPath(model.Candidate) ?? "",
            };
            if (dialog.ShowDialog(this) == true) model.Candidate = System.IO.Path.GetDirectoryName(dialog.FileName);
        }

        private void OnDragOver(object sender, DragEventArgs e)
        {
            e.Effects = model.OnFolder && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None;
            e.Handled = true;
        }

        private void OnDrop(object sender, DragEventArgs e)
        {
            if (!model.OnFolder || !(e.Data.GetData(DataFormats.FileDrop) is string[] paths) || paths.Length == 0) return;
            model.Candidate = GameFolder.FromUserPath(paths.First()) ?? paths.First();
            Activate();
        }

        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    }
}
