/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SiaGlobe.UI.Kit.Contracts;

namespace SiaPLCAtlas.Services;

/// <summary>
/// Прикладная часть SiaPLC-Atlas для SiaGlobe.UI.Kit: только метаданные сборки,
/// локализация, журнал и единственная прикладная команда шапки — проверка обновлений.
/// Оболочку, темы, настройки и подвал рисует ядро.
/// </summary>
public sealed class AtlasProgramHost : ISiaProgramHost
{
    private readonly AtlasPipe _pipe = new("sia.atlas");

    public string ApplicationId => "SiaPLC-Atlas";
    public string Version => AppInfo.Version;
    public string BuildMode => AppInfo.Build;

    public string BuildTime
    {
        get
        {
            try
            {
                string path = Environment.ProcessPath
                    ?? Path.Combine(AppContext.BaseDirectory, "SiaPLC-Atlas.exe");
                return File.GetLastWriteTime(path).ToString("dd.MM.yyyy HH:mm");
            }
            catch { return "—"; }
        }
    }

    public string BookNumber => ReadConfigString("book_number") is { Length: > 0 } value ? value : "—";
    public string GetText(string key) => AtlasLocalizer.Instance[key];
    public string FormatText(string key, params object[] args) => AtlasLocalizer.Instance.Format(key, args);
    public void SetLanguage(string language) => AtlasLocalizer.Instance.SetLanguage(language, persist: false);

    /// <summary>Именованный канал для диагностики SiaSettingsWindow; Atlas работает по HTTP API.</summary>
    public string PipeName => _pipe.PipeName;
    public int CommandCount => _pipe.CommandCount;
    public event Action<int>? CommandCountChanged
    {
        add => _pipe.CommandCountChanged += value;
        remove => _pipe.CommandCountChanged -= value;
    }

    public void StartPipe(Func<JsonObject, CancellationToken, Task<JsonObject>> handler) => _pipe.Start(handler);
    public void StopPipe() => _pipe.Dispose();

    public void WriteLog(string message) => FileLogger.Write(message);

    /// <summary>Штатная кнопка ICON-001 открывает SiaSetup-SiaPLC.exe из папки основного комплекта.</summary>
    public string? ExecuteCommand(string command)
    {
        if (command != SiaBuiltInCommands.UpdatesCheck) return null;
        try
        {
            var appDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            var installDir = Directory.GetParent(appDir)?.FullName ?? appDir;
            string setup = Path.Combine(installDir, "SiaSetup-SiaPLC.exe");
            if (!File.Exists(setup)) return GetText("status.updater_missing");
            Process.Start(new ProcessStartInfo
            {
                FileName = setup,
                WorkingDirectory = installDir,
                UseShellExecute = true,
            });
            return GetText("status.updater_started");
        }
        catch (Exception error)
        {
            FileLogger.Write("SiaSetup не запущен: " + error.Message);
            return FormatText("status.updater_failed", error.Message);
        }
    }

    private static string? ReadConfigString(string name)
    {
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "config.json");
            if (!File.Exists(path)) return null;
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.TryGetProperty(name, out JsonElement value)
                && value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() : null;
        }
        catch { return null; }
    }
}
