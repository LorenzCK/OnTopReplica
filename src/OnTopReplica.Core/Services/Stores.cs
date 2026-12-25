using System.Text.Json;
using OnTopReplica.Core.Models;

namespace OnTopReplica.Core.Services;

/// <summary>JSON settings persistence with atomic replace and one-time backup of corrupt files.</summary>
public sealed class SettingsStore {
    readonly string _path;
    static readonly JsonSerializerOptions Opt = new() { WriteIndented = true };

    public string DirectoryPath => System.IO.Path.GetDirectoryName(_path)!;
    public SettingsStore(string? path = null) =>
        _path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OnTopReplica", "settings.json");

    public AppSettings Load() {
        try {
            if (!File.Exists(_path)) return new AppSettings();
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path), Opt) ?? new AppSettings();
        } catch {
            try { File.Copy(_path, _path + ".corrupt", overwrite: true); } catch { /* best effort */ }
            return new AppSettings();
        }
    }

    public void Save(AppSettings s) {
        Directory.CreateDirectory(DirectoryPath);
        string tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(s, Opt));
        File.Move(tmp, _path, overwrite: true); // atomic-ish replace; no partial JSON on crash
    }
}

/// <summary>Small capped file log (replaces crash-dump spam: one diagnostic file, rotated at 1 MB).</summary>
public sealed class SimpleLog {
    readonly string _path; readonly object _gate = new();
    public SimpleLog(string? path = null) =>
        _path = path ?? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OnTopReplica", "ontopreplica.log");
    public string Path => _path;

    public void Write(string msg) {
        lock (_gate) {
            try {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_path)!);
                if (File.Exists(_path) && new FileInfo(_path).Length > 1_000_000)
                    File.Copy(_path, _path + ".old", overwrite: true);
                File.AppendAllText(_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {msg}{Environment.NewLine}");
                if (File.Exists(_path) && new FileInfo(_path).Length > 2_000_000) File.WriteAllText(_path, "");
            } catch { /* logging must never crash the app */ }
        }
    }
    public void WriteException(string ctx, Exception? ex) => Write($"[{ctx}] {ex}");
}

/// <summary>Parses/formats hotkey strings like "Ctrl+Alt+T" for RegisterHotKey (MOD_* / VK_*).</summary>
public static class HotKeyParser {
    public const uint MOD_ALT = 0x0001, MOD_CONTROL = 0x0002, MOD_SHIFT = 0x0004, MOD_WIN = 0x0008;
    public static bool TryParse(string? s, out uint mods, out uint vk) {
        mods = 0; vk = 0;
        if (string.IsNullOrWhiteSpace(s)) return false;
        var parts = s.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        uint key = 0;
        foreach (var p in parts) {
            switch (p.ToUpperInvariant()) {
                case "CTRL": case "CONTROL": mods |= MOD_CONTROL; break;
                case "ALT": mods |= MOD_ALT; break;
                case "SHIFT": mods |= MOD_SHIFT; break;
                case "WIN": case "WINDOWS": mods |= MOD_WIN; break;
                default:
                    if (!TryVirtualKey(p, out key)) return false;
                    break;
            }
        }
        vk = key; return vk != 0;
    }
    static bool TryVirtualKey(string p, out uint vk) {
        vk = 0; string u = p.ToUpperInvariant();
        if (u.Length == 1 && char.IsLetterOrDigit(u[0])) { vk = u[0]; return true; }
        if (u.StartsWith('F') && int.TryParse(u.AsSpan(1), out int n) && n is >= 1 and <= 24) { vk = (uint)(0x70 + n - 1); return true; }
        vk = u switch {
            "SPACE" => 0x20, "TAB" => 0x09, "ENTER" => 0x0D, "ESC" => 0x1B, "HOME" => 0x24,
            "END" => 0x23, "PAGEUP" => 0x21, "PAGEDOWN" => 0x22, "INSERT" => 0x2D, "DELETE" => 0x2E,
            "LEFT" => 0x25, "UP" => 0x26, "RIGHT" => 0x27, "DOWN" => 0x28, _ => 0u,
        };
        return vk != 0;
    }
    public static string Format(uint mods, uint vk) {
        var parts = new List<string>();
        if ((mods & MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((mods & MOD_ALT) != 0) parts.Add("Alt");
        if ((mods & MOD_SHIFT) != 0) parts.Add("Shift");
        if ((mods & MOD_WIN) != 0) parts.Add("Win");
        parts.Add(vk is >= (uint)'0' and <= (uint)'9' or >= (uint)'A' and <= (uint)'Z' ? ((char)vk).ToString()
            : vk is >= 0x70 and <= 0x87 ? $"F{vk - 0x70 + 1}" : vk.ToString("X2"));
        return string.Join("+", parts);
    }
}
