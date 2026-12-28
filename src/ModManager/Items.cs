using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace PkModManager
{
    public abstract class Bindable : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        protected void Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        protected void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public sealed class Command : ICommand
    {
        private readonly Action<object> action;
        private readonly Func<bool> canRun;

        public Command(Action action, Func<bool> canRun = null) : this(_ => action(), canRun) { }

        public Command(Action<object> action, Func<bool> canRun = null)
        {
            this.action = action;
            this.canRun = canRun;
        }

        public event EventHandler CanExecuteChanged
        {
            add => CommandManager.RequerySuggested += value;
            remove => CommandManager.RequerySuggested -= value;
        }

        public bool CanExecute(object parameter) => canRun == null || canRun();
        public void Execute(object parameter) => action(parameter);
    }

    /// <summary>One mod in the list.</summary>
    public sealed class ModRow : Bindable
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Version { get; set; }
        public string Description { get; set; }
        public bool IsBeta { get; set; }
        /// <summary>"Install", "Update" or nothing.</summary>
        public string MainText { get; set; }
        public bool HasMain => MainText != null;
        public bool CanRemove { get; set; }
        public string MainLabel => MainText + " " + Name;
        public string RemoveLabel => "Remove " + Name;

        private string busyText;
        public string BusyText { get => busyText; set { Set(ref busyText, value); Changed(nameof(IsBusy)); } }
        public bool IsBusy => busyText != null;

        private double progress;
        public double Progress { get => progress; set => Set(ref progress, value); }

        public string Key => string.Join("|", Id, Version, MainText, CanRemove, Description);
    }

    /// <summary>A line above the list, for example "Offline mode".</summary>
    public sealed class Notice
    {
        public string Title { get; set; }
        public string Text { get; set; }
        public string ButtonText { get; set; }
        public ICommand Command { get; set; }
        public bool HasButton => ButtonText != null;
    }

    /// <summary>The result of the last action.</summary>
    public sealed class Banner
    {
        public bool IsError { get; set; }
        public string Title { get; set; }
        public string Text { get; set; }
        public string Details { get; set; }
        public ICommand Retry { get; set; }
        public bool CanRetry => Retry != null;
        public bool HasDetails => Details != null;
    }

    /// <summary>A question that covers the window until it is answered.</summary>
    public sealed class Question : Bindable
    {
        public string Title { get; set; }
        public string Text { get; set; }
        public string YesText { get; set; }
        public string OptionText { get; set; }
        public bool HasOption => OptionText != null;

        private bool option = true;
        public bool Option { get => option; set => Set(ref option, value); }

        public ICommand Yes { get; set; }
        public ICommand No { get; set; }
    }
}
