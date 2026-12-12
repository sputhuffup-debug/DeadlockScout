using System.Windows;
using DeadlockScout.App.Services;
using DeadlockScout.Core.Cues;

namespace DeadlockScout.App.Settings;

/// <summary>
/// Every setting in one place, so the main window keeps only its actions: overlay panels and hotkeys, the rank gate,
/// laning timers, objectives, audio cues, the live feed and API key, benchmarks, OCR, and session options. Changes are
/// written to settings.json at once and apply live; "Open settings.json" is still there for anything not shown here.
/// </summary>
public partial class SettingsPage : System.Windows.Controls.UserControl
{
    private readonly SettingsViewModel _vm;
    private readonly AudioCuePlayer? _audio;
    private readonly Action _calibrate;
    private readonly Action _openFile;

    public SettingsPage(SettingsViewModel vm, AudioCuePlayer? audio, Action calibrate, Action openFile)
    {
        InitializeComponent();
        _vm = vm;
        _audio = audio;
        _calibrate = calibrate;
        _openFile = openFile;
        DataContext = vm;
    }

    /// <summary>The scrolling sections, for the screenshot renderer.</summary>
    public FrameworkElement BodyPart => Body;
    /// <summary>The whole page, the section sidebar included (the screenshot).</summary>
    public FrameworkElement RootPart => Root;

    private void Jump(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { CommandParameter: string name } && FindName(name) is FrameworkElement section)
        {
            var top = section.TransformToAncestor(Body).Transform(new System.Windows.Point(0, 0)).Y;
            Scroller.ScrollToVerticalOffset(top);
        }
    }

    private void RestoreSpawns(object sender, RoutedEventArgs e) => _vm.RestoreSpawns();
    private void ApplyPreset(object sender, RoutedEventArgs e) => _vm.ApplyPreset();
    private void SavePreset(object sender, RoutedEventArgs e) => _vm.SavePreset();
    private void DeletePreset(object sender, RoutedEventArgs e) => _vm.DeletePreset();

    private async void TestAudio(object sender, RoutedEventArgs e)
    {
        if (_audio is null) return;
        foreach (var cue in new[] { Cue.PushNow, Cue.Objective, Cue.PaceBehind })
        {
            _audio.Play(cue);
            await Task.Delay(1000);
        }
    }

    private void Calibrate(object sender, RoutedEventArgs e) => _calibrate();

    private void OpenFile(object sender, RoutedEventArgs e) => _openFile();

    private void BackUp(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Back up DeadlockScout's settings",
            FileName = Core.Settings.SettingsBackup.FileName(DateTimeOffset.Now),
            Filter = BackupFilter,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) _vm.BackUp(dialog.FileName);
    }

    private void Restore(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Restore DeadlockScout's settings",
            Filter = BackupFilter,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        if (System.Windows.MessageBox.Show(Window.GetWindow(this)!, "Replace every setting and the overlay layout with the backup's? The API key and this PC's Steam folder stay as they are.",
                "Restore settings", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
            _vm.Restore(dialog.FileName);
    }

    private const string BackupFilter = "DeadlockScout settings backup (*.dsbackup.json)|*.dsbackup.json|All files (*.*)|*.*";
}
