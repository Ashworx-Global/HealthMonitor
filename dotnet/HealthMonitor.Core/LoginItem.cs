using System.Security;
using Microsoft.Win32;

namespace HealthMonitor.Core;

/// <summary>Starts the app when you log in, the way each system expects: a LaunchAgent on macOS, an autostart entry on Linux, the Run key on Windows.</summary>
public sealed class LoginItem(string program, string? home = null)
{
    /// <summary>Passed at login, so the app can start without opening its window.</summary>
    public const string Argument = "--at-login";
    private const string Label = "com.ashworx.healthmonitor.login", RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "HealthMonitor";
    private readonly string _home = home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private string EntryFile => OperatingSystem.IsMacOS()
        ? Path.Combine(_home, "Library", "LaunchAgents", Label + ".plist")
        : Path.Combine(home is null && Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } config ? config : Path.Combine(_home, ".config"), "autostart", "healthmonitor.desktop");

    public bool Enabled
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return File.Exists(EntryFile);
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunName) is not null;
        }
    }

    public void Set(bool enabled)
    {
        if (OperatingSystem.IsWindows())
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) key.SetValue(RunName, $"\"{program}\" {Argument}"); else key.DeleteValue(RunName, throwOnMissingValue: false);
            return;
        }
        if (!enabled) { File.Delete(EntryFile); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(EntryFile)!);
        File.WriteAllText(EntryFile, OperatingSystem.IsMacOS() ? Plist() : Desktop());
    }

    private string Plist() => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
          <key>Label</key><string>{Label}</string>
          <key>ProgramArguments</key><array><string>{SecurityElement.Escape(program)}</string><string>{Argument}</string></array>
          <key>RunAtLoad</key><true/>
          <key>ProcessType</key><string>Interactive</string>
        </dict>
        </plist>

        """;

    // In a quoted Exec value these four need a backslash, which the file format then doubles; a percent sign is doubled.
    private string Desktop() => $"""
        [Desktop Entry]
        Type=Application
        Name=Health Monitor
        Exec="{string.Concat(program.Select(c => c is '"' or '`' or '$' ? $"\\\\{c}" : c == '\\' ? @"\\\\" : c == '%' ? "%%" : c.ToString()))}" {Argument}
        X-GNOME-Autostart-enabled=true

        """;
}
