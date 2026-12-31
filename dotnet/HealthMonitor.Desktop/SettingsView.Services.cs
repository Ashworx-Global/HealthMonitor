using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>The settings tabs that change <see cref="AppSettings"/>: general, AI, backup and Hevy, and installing the phone app over USB.</summary>
public partial class SettingsView
{
    private readonly MainWindow _owner;
    private AppSettings Settings => _owner.Settings;

    private void SetUpServices()
    {
        AiTabButton.Click += (_, _) => SelectTab("ai");
        BackupTabButton.Click += (_, _) => SelectTab("backup");
        HevyTabButton.Click += (_, _) => SelectTab("hevy");
        SetUpGeneral();
        SetUpAi();
        SetUpBackup();
        SetUpHevy();
        UsbButton.Click += async (_, _) => await InstallPhoneAppAsync();
    }

    private static string? Typed(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private async Task<string?> PickFolderAsync(string title)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return null;
        var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    private void Browse(Button button, TextBox box, string title) => button.Click += async (_, _) => { if (await PickFolderAsync(title) is { } folder) box.Text = folder; };

    /// <summary>Saves the settings; a full disk or a read-only folder is said, not thrown.</summary>
    private bool Save(TextBlock message, string saved)
    {
        try { _owner.SaveSettings(); message.Text = saved; return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { message.Text = $"The settings could not be saved: {ex.Message}"; return false; }
    }

    // ---- general ----

    private void SetUpGeneral()
    {
        ShowThemes();
        ArchiveBox.Text = Settings.ArchiveFolder ?? _owner.Archive.ArchiveRoot;
        ZoneBox.ItemsSource = TimeZoneInfo.GetSystemTimeZones().Select(z => z.Id).Order(StringComparer.OrdinalIgnoreCase).ToList();
        ZoneBox.Text = Settings.TimeZone ?? "";
        WatchBox.Text = Settings.WatchFolder ?? "";
        Browse(ArchiveBrowse, ArchiveBox, "Choose the archive folder");
        Browse(WatchBrowse, WatchBox, "Choose the watch's folder");
        GeneralSaveButton.Click += (_, _) => SaveGeneral();
        RebuildButton.Click += async (_, _) =>
        {
            RebuildButton.IsEnabled = false;
            RebuildMessage.Text = "Reading… The status row behind this window shows how far it is.";
            RebuildMessage.Text = await _owner.RunImportAsync("Reading the archived files failed", async progress =>
            {
                var result = await Task.Run(() => ArchiveRebuild.RunAsync(_owner.Archive, Settings.Zone, progress));
                _owner.RefreshAll();
                return $"{result.Files} archived watch files read, {result.Updated.Count} day(s) gained data" + (result.Problems.Count > 0 ? $". {result.Problems.Count} problem(s), first: {result.Problems[0]}" : "");
            });
            RebuildButton.IsEnabled = true;
        };

        KeepRunningCheck.IsChecked = Settings.KeepRunning;
        BackgroundNote.Text = "Keeps receiving from your phone and importing from your watch, with an icon in the " + (OperatingSystem.IsMacOS() ? "menu bar." : OperatingSystem.IsWindows() ? "taskbar's notification area." : "system tray. Some Linux desktops show no tray; open Health Monitor again from the menu to get the window back.");
        KeepRunningCheck.IsCheckedChanged += (_, _) =>
        {
            Settings.KeepRunning = KeepRunningCheck.IsChecked == true;
            if (Save(BackgroundNote, "Saved.")) (Application.Current as App)?.ShowTray(Settings.KeepRunning);
        };
        var login = new LoginItem(_owner.ProgramPath);
        // A developer build has no fixed place to be started from.
        LoginCheck.IsEnabled = _owner.Updates.Install is not null;
        LoginCheck.IsChecked = LoginCheck.IsEnabled && login.Enabled;
        LoginCheck.IsCheckedChanged += (_, _) =>
        {
            try { login.Set(LoginCheck.IsChecked == true); BackgroundNote.Text = LoginCheck.IsChecked != true ? "Health Monitor no longer starts by itself." : "Health Monitor starts when you log in" + (Settings.KeepRunning ? ", without opening its window." : "."); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { BackgroundNote.Text = $"That could not be changed: {ex.Message}"; }
        };
    }

    private void SaveGeneral()
    {
        var archive = Typed(ArchiveBox.Text);
        if (archive == _owner.Archive.ArchiveRoot && Settings.ArchiveFolder is null || archive == Path.Combine(AppSettings.DefaultFolder, "archive")) archive = null;
        var (zone, watch) = (Typed(ZoneBox.Text), Typed(WatchBox.Text));
        if ((AppSettings.CheckFolder(archive, "The archive folder") ?? AppSettings.CheckFolder(watch, "The watch folder")) is { } problem) { GeneralMessage.Text = problem; return; }
        if (zone is not null && !TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _)) { GeneralMessage.Text = $"{zone} is not a time zone this computer knows. Choose one from the list, for example Africa/Johannesburg."; return; }
        var restart = archive != Settings.ArchiveFolder;
        (Settings.ArchiveFolder, Settings.TimeZone, Settings.WatchFolder) = (archive, zone, watch);
        if (Save(GeneralMessage, restart ? "Saved. Quit and open Health Monitor again to use the new archive folder." : "Saved.")) _owner.RefreshAll();
    }

    private void ShowThemes()
    {
        ThemeOptions.Children.Clear();
        foreach (var (id, label, hint, back, accent) in new[] { ("system", "System", "Match your computer", "#F5F8F7", "#0B1416"), ("dark", "Dark", "Easy on the eyes", "#0B1416", "#5ED3B5"), ("light", "Light", "Daylight and printing", "#F5F8F7", "#0B7A62") })
        {
            var option = new Border { Classes = { "hm-theme-option" }, Child = new StackPanel { Spacing = 6, Children =
            {
                new Border
                {
                    Height = 40, CornerRadius = new CornerRadius(8), Background = Brush.Parse(back),
                    Child = new Border { Width = 20, Height = 5, CornerRadius = new CornerRadius(3), Background = Brush.Parse(accent), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 7) },
                },
                new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Palette.Text },
                new TextBlock { Text = hint, FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = Palette.Muted },
            } } };
            if (Settings.Theme == id) option.Classes.Add("selected");
            // A button, so that it works from the keyboard too.
            var button = new Button { Classes = { "hm-card-button" }, Margin = new Thickness(4), Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = option };
            Avalonia.Automation.AutomationProperties.SetName(button, $"{label} theme");
            button.Click += (_, _) =>
            {
                Settings.Theme = id;
                if (!Save(GeneralMessage, "")) return;
                Palette.Use(Application.Current!, id);
                ShowThemes();
            };
            ThemeOptions.Children.Add(button);
        }
    }

    // ---- AI ----

    private void SetUpAi()
    {
        AiEndpointBox.Text = Settings.Ai?.Endpoint ?? "";
        AiKeyBox.Text = Settings.Ai?.KeyRef ?? "";
        AiModelBox.Text = Settings.Ai?.Model ?? "";
        AiMessage.Text = Settings.Ai is null ? "AI is off." : "AI is on.";
        AiSaveButton.Click += async (_, _) =>
        {
            var (ai, problem) = AppSettings.CheckAi(AiEndpointBox.Text, AiModelBox.Text, AiKeyBox.Text);
            if (problem is not null) { AiMessage.Text = problem; return; }
            Settings.Ai = ai;
            if (!Save(AiMessage, ai is null ? "Saved. AI is off." : "Saved.") || ai is null) return;
            AiEndpointBox.Text = ai.Endpoint;
            if (await AiClient.ReadVariableAsync(ai.KeyRef) is null) AiMessage.Text = $"Saved, but {ai.KeyRef} is not set, so nothing can be sent yet.";
        };
        AiOffButton.Click += (_, _) => { Settings.Ai = null; Save(AiMessage, "AI is off. Nothing is sent."); };
        AiModelsButton.Click += async (_, _) =>
        {
            AiModelsButton.IsEnabled = false; AiModelsMessage.Text = "Asking for the list…";
            var key = AiKeyBox.Text?.Trim() ?? "";
            var (models, problem) = key.Length > 0 && AppSettings.CheckKeyName(key) is { } wrong ? ([], wrong) : await AiClient.ListModelsAsync(AiEndpointBox.Text ?? "", key);
            AiModelsButton.IsEnabled = true;
            if (problem is not null) { AiModelsMessage.Text = problem; return; }
            AiModelBox.ItemsSource = models.Select(m => m.Id).ToList();
            var free = models.Count(m => m.Free);
            AiModelsMessage.Text = $"{models.Count} models" + (free > 0 ? $", of which {free} are free (listed first)" : "") + ". Type part of a name to choose one.";
            AiModelBox.Focus();
            AiModelBox.IsDropDownOpen = true;
        };
        ClaudeButton.Click += (_, _) =>
        {
            try
            {
                var file = ClaudeServer.BuildExtension(AppSettings.DefaultFolder, _owner.ProgramPath, AppVersion.Display(_owner.Updates.Version));
                var byHand = $"Settings → Extensions → Advanced settings → Install extension, and choose {file}";
                try
                {
                    using var _ = Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
                    ClaudeMessage.Text = $"Confirm the install in Claude Desktop. If it did not open, go there to {byHand}";
                }
                catch (System.ComponentModel.Win32Exception) { ClaudeMessage.Text = $"Claude Desktop did not open. In it, go to {byHand}"; }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ClaudeMessage.Text = $"The extension could not be made: {ex.Message}"; }
        };
    }

    // ---- backup ----

    private void SetUpBackup()
    {
        BackupBox.Text = Settings.BackupFolder ?? "";
        BackupCheck.IsChecked = Settings.BackupEnabled;
        Browse(BackupBrowse, BackupBox, "Choose the backup folder");
        foreach (var drive in GoogleDrive.FindMounts())
        {
            // ~/Library/CloudStorage/GoogleDrive-<account>/My Drive
            var account = Path.GetFileName(Path.GetDirectoryName(drive)) is { } parent && parent.StartsWith("GoogleDrive-", StringComparison.Ordinal) ? parent["GoogleDrive-".Length..] : drive;
            var use = new Button { Classes = { "hm-secondary" }, Content = $"Use {account}", FontSize = 12 };
            use.Click += (_, _) => { BackupBox.Text = drive; BackupCheck.IsChecked = true; };
            DriveChoices.Children.Add(use);
        }
        if (DriveChoices.Children.Count == 0) DriveChoices.Children.Add(new TextBlock { Classes = { "hm-subtle" }, FontSize = 12, Text = "Google Drive for desktop was not found on this computer. Any folder works." });
        void Show()
        {
            BackupNowButton.IsEnabled = !_owner.Backup.Running;
            if (_owner.Backup.Message.Length > 0) BackupMessage.Text = _owner.Backup.Message;
        }
        BackupMessage.Text = Settings.BackupEnabled ? "Automatic backup is on." : "Automatic backup is off.";
        AttachedToVisualTree += (_, _) => { _owner.Backup.Changed += Show; Show(); };
        DetachedFromVisualTree += (_, _) => _owner.Backup.Changed -= Show;
        BackupSaveButton.Click += (_, _) => { if (SaveBackup() && Settings.BackupEnabled) _owner.Backup.Soon(); };
        BackupNowButton.Click += async (_, _) => { if (SaveBackup()) await _owner.Backup.RunAsync(); };
    }

    private bool SaveBackup()
    {
        var folder = Typed(BackupBox.Text);
        if (AppSettings.CheckFolder(folder, "The backup folder") is { } problem) { BackupMessage.Text = problem; return false; }
        if (folder is null && BackupCheck.IsChecked == true) { BackupMessage.Text = "Choose a backup folder first."; return false; }
        (Settings.BackupFolder, Settings.BackupEnabled) = (folder, BackupCheck.IsChecked == true);
        return Save(BackupMessage, Settings.BackupEnabled ? "Saved. Automatic backup is on." : "Saved. Automatic backup is off.");
    }

    // ---- Hevy ----

    private void SetUpHevy()
    {
        HevyKeyBox.Text = _owner.HevyKey.LoadSaved() ?? "";
        HevyVariableBox.Text = Settings.HevyKeyRef ?? "";
        HevyCsvBox.Text = Settings.HevyCsvFolder ?? "";
        Browse(HevyCsvBrowse, HevyCsvBox, "Choose the folder with Hevy exports");
        HevySaveButton.Click += (_, _) => SaveHevy();
        HevySyncButton.Click += async (_, _) => await SyncHevyAsync(everything: false);
        HevyAllButton.Click += async (_, _) => await SyncHevyAsync(everything: true);
        HevyFileButton.Click += async (_, _) => await ImportHevyFileAsync();
    }

    private bool SaveHevy()
    {
        var (key, variable, folder) = (Typed(HevyKeyBox.Text), Typed(HevyVariableBox.Text), Typed(HevyCsvBox.Text));
        if ((variable is null ? null : AppSettings.CheckKeyName(variable)) is { } wrong) { HevyMessage.Text = wrong; return false; }
        if (AppSettings.CheckFolder(folder, "The folder with exports") is { } problem) { HevyMessage.Text = problem; return false; }
        (Settings.HevyKeyRef, Settings.HevyCsvFolder) = (variable, folder);
        if (!Save(HevyMessage, "Saved.")) return false;
        try { if (key is null) _owner.HevyKey.Forget(); else _owner.HevyKey.Save(key); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { HevyMessage.Text = $"The key could not be saved: {ex.Message}"; return false; }
    }

    private async Task SyncHevyAsync(bool everything)
    {
        if (!SaveHevy()) return;
        await RunHevyAsync(async progress => await _owner.SyncHevyAsync(progress, everything) ?? "Enter an API key first, or the name of a variable that is set.");
    }

    private async Task ImportHevyFileAsync()
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Choose a Hevy export", FileTypeFilter = [new FilePickerFileType("CSV") { Patterns = ["*.csv", "*.CSV"] }] });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } file) return;
        await RunHevyAsync(async progress => MainWindow.HevyOutcome(await Task.Run(() => HevySync.ImportCsvAsync(_owner.Archive, Settings.Zone, file, progress))));
    }

    private async Task RunHevyAsync(Func<IProgress<string>, Task<string>> work)
    {
        HevySyncButton.IsEnabled = HevyAllButton.IsEnabled = HevyFileButton.IsEnabled = false;
        HevyMessage.Text = "Reading workouts…";
        HevyMessage.Text = await _owner.RunImportAsync("Reading Hevy workouts failed", async progress => { var outcome = await work(progress); _owner.RefreshAll(); return outcome; });
        HevySyncButton.IsEnabled = HevyAllButton.IsEnabled = HevyFileButton.IsEnabled = true;
    }

    // ---- phone app over USB ----

    private async Task InstallPhoneAppAsync()
    {
        var apk = BundledApk.Find(InstallInfo.SharedFolder(AppContext.BaseDirectory))?.Path;
        if (apk is null && TopLevel.GetTopLevel(this) is { } top)
        {
            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Choose the phone app (APK)", FileTypeFilter = [new FilePickerFileType("Android app") { Patterns = ["*.apk"] }] });
            apk = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        }
        if (apk is null) return;
        UsbButton.IsEnabled = false; UsbMessage.Text = "Looking for the phone and installing…";
        try { UsbMessage.Text = await Task.Run(() => AndroidUsb.InstallAsync(apk)); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException) { UsbMessage.Text = ex.Message; }
        UsbButton.IsEnabled = true;
    }
}
