/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace SiaPLCAtlas.Services;

/// <summary>Словарь нативной оболочки Atlas: lang/{ru,en,zh}.json, ключи в блоке strings.</summary>
public sealed class AtlasLocalizer : INotifyPropertyChanged
{
    public static AtlasLocalizer Instance { get; } = new();
    private readonly Dictionary<string, Dictionary<string, string>> _languages = new(StringComparer.OrdinalIgnoreCase);
    private string _language = "ru";

    public string Language => _language;
    public event PropertyChangedEventHandler? PropertyChanged;

    private AtlasLocalizer() { }

    public void Initialize(string directory)
    {
        _languages.Clear();
        foreach (string code in new[] { "ru", "en", "zh" })
        {
            string path = Path.Combine(directory, code + ".json");
            if (!File.Exists(path)) continue;
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
                var strings = new Dictionary<string, string>(StringComparer.Ordinal);
                if (doc.RootElement.TryGetProperty("strings", out JsonElement block))
                {
                    foreach (JsonProperty property in block.EnumerateObject())
                        strings[property.Name] = property.Value.GetString() ?? property.Name;
                }
                _languages[code] = strings;
            }
            catch (Exception error)
            {
                FileLogger.Write($"Словарь оболочки {code}.json не загружен: {error.Message}");
            }
        }
    }

    public string this[string key]
    {
        get
        {
            if (_languages.TryGetValue(_language, out Dictionary<string, string>? table)
                && table.TryGetValue(key, out string? value))
                return value;
            if (_languages.TryGetValue("ru", out Dictionary<string, string>? ru)
                && ru.TryGetValue(key, out string? fallback))
                return fallback;
            return key;
        }
    }

    public string Format(string key, params object[] args)
    {
        string format = this[key];
        try { return string.Format(CultureInfo.InvariantCulture, format, args); }
        catch (FormatException) { return format; }
    }

    public void SetLanguage(string code, bool persist = true)
    {
        string normalized = (code ?? "").Trim().ToLowerInvariant();
        if (!_languages.ContainsKey(normalized) || _language == normalized) return;
        _language = normalized;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }
}
