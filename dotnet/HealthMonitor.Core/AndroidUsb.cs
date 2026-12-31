using System.Diagnostics;
using System.Text.RegularExpressions;

namespace HealthMonitor.Core;

/// <summary>Installs the companion app on a phone connected by USB, with Google's adb tool. For the first install, or when the phone cannot reach this computer over Wi-Fi.</summary>
public static partial class AndroidUsb
{
    public sealed record Phone(string Serial, string State, string? Model);

    /// <summary>The Android SDK's adb first, then the usual install folders (apps opened from the Dock or a menu do not get your shell's PATH), then PATH.</summary>
    public static string? FindAdb()
    {
        var exe = OperatingSystem.IsWindows() ? "adb.exe" : "adb";
        string? Variable(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string?[] sdks = [Variable("ANDROID_HOME"), Variable("ANDROID_SDK_ROOT"), Path.Combine(home, "Library", "Android", "sdk"), Path.Combine(home, "Android", "Sdk"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk")];
        string[] shared = OperatingSystem.IsWindows() ? [] : ["/opt/homebrew/bin", "/usr/local/bin", "/opt/local/bin", "/usr/bin"];
        return sdks.OfType<string>().Select(s => Path.Combine(s, "platform-tools")).Concat(shared).Concat((Variable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            .Select(folder => Path.Combine(folder, exe)).FirstOrDefault(File.Exists);
    }

    /// <summary>Reads the output of "adb devices -l".</summary>
    internal static List<Phone> ParseDevices(string output) => output.Split('\n').Select(l => l.Trim())
        .SkipWhile(l => !l.StartsWith("List of devices", StringComparison.Ordinal)).Skip(1).Where(l => l.Length > 0 && !l.StartsWith('*'))
        .Select(l => l.Split((char[]?)null, 3, StringSplitOptions.RemoveEmptyEntries)).Where(p => p.Length >= 2)
        .Select(p => new Phone(p[0], p[1], p.Length > 2 && Model().Match(p[2]) is { Success: true } m ? m.Groups[1].Value.Replace('_', ' ') : null)).ToList();

    /// <summary>Installs the app on the one phone that is connected and returns what happened, in plain words. Throws <see cref="InvalidOperationException"/> with what to do when it cannot.</summary>
    public static async Task<string> InstallAsync(string apk, string? adb = null)
    {
        if (!File.Exists(apk)) throw new InvalidOperationException($"There is no phone app at {apk}");
        adb ??= FindAdb() ?? throw new InvalidOperationException("Installing over USB needs Google's adb tool (Android SDK Platform-Tools), which was not found on this computer.");
        var phones = ParseDevices((await RunAsync(adb, TimeSpan.FromSeconds(30), "devices", "-l")).Output);
        if (phones.Count == 0) throw new InvalidOperationException("No phone was found. Connect it by USB and turn on USB debugging in the phone's Developer options.");
        if (phones.All(p => p.State == "unauthorized")) throw new InvalidOperationException(Explain("unauthorized"));
        var ready = phones.Where(p => p.State == "device").ToList();
        if (ready.Count == 0) throw new InvalidOperationException($"The phone is connected but not ready ({phones[0].State}). Unlock it, reconnect the cable and try again.");
        if (ready.Count > 1) throw new InvalidOperationException($"More than one phone is connected ({string.Join(", ", ready.Select(p => p.Model ?? p.Serial))}). Leave only the one to install on.");
        var (code, output) = await RunAsync(adb, TimeSpan.FromMinutes(5), "-s", ready[0].Serial, "install", "-r", apk);
        // Older adb versions exit with 0 even when the phone refused the app.
        if (code != 0 || output.Contains("Failure [", StringComparison.Ordinal)) throw new InvalidOperationException(Explain(output));
        return $"Installed on {ready[0].Model ?? "the phone"}. Open it there and pair it with this computer.";
    }

    internal static string Explain(string output)
    {
        if (output.Contains("unauthorized", StringComparison.OrdinalIgnoreCase)) return "The phone has not allowed USB debugging yet. Unlock it, tap Allow on the question it shows, then try again.";
        if (Regex.IsMatch(output, "INSTALL_FAILED_(VERSION_DOWNGRADE|UPDATE_INCOMPATIBLE|SIGNATURE)", RegexOptions.IgnoreCase)) return "The app on the phone is newer, or was signed with another key, so this one cannot replace it. Sync the phone first so nothing is lost, uninstall the app there, then try again.";
        if (Regex.IsMatch(output, "device.*(not found|offline)", RegexOptions.IgnoreCase)) return "The phone was disconnected. Reconnect it and try again.";
        return $"The phone app could not be installed: {output.Trim()}";
    }

    private static async Task<(int Code, string Output)> RunAsync(string adb, TimeSpan limit, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(adb, arguments) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true })!;
        using var timeout = new CancellationTokenSource(limit);
        try
        {
            // The first call starts adb's own background server, which may keep these pipes open: wait for the program, not the pipes.
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var errors = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            return (process.ExitCode, await output + await errors);
        }
        catch (OperationCanceledException) { process.Kill(); throw new InvalidOperationException("The phone did not answer in time. Unlock it, reconnect the cable and try again."); }
    }

    [GeneratedRegex(@"model:(\S+)")] private static partial Regex Model();
}
