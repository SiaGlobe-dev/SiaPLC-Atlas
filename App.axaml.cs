/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using SiaGlobe.UI.Kit;
using SiaGlobe.UI.Kit.Composition;
using SiaGlobe.UI.Kit.Settings;
using SiaGlobe.UI.Kit.Theming;
using SiaPLCAtlas.Services;
using SiaPLCAtlas.ViewModels;
using SiaPLCAtlas.Views;

namespace SiaPLCAtlas;

/// <summary>Оболочка SiaPLC-Atlas на SiaGlobe.UI.Kit: manifest, runtime, трей и локальный сервер.</summary>
public partial class App : Application
{
    internal static bool IsShuttingDown;
    private TrayIcon? _tray;
    private MainWindow? _window;
    private MainViewModel? _vm;
    private SiaUiRuntime? _runtime;
    private string _trayLanguage = "ru";

    private MainWindow CreateWindow(MainViewModel vm)
    {
        var window = new MainWindow(_runtime!, vm);
        window.Closing += (_, e) =>
        {
            if (IsShuttingDown) return;
            e.Cancel = true;
            window.Hide();
            window.ShowInTaskbar = false;
            FileLogger.Write("окно: спрятано в трей по крестику");
        };
        window.Closed += (_, _) =>
        {
            if (!ReferenceEquals(_window, window)) return;
            _window = null;
            FileLogger.Write("окно: закрыто");
        };
        return window;
    }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            string baseDir = AppContext.BaseDirectory;
            AtlasLocalizer.Instance.Initialize(Path.Combine(baseDir, "lang"));
            PrepareUiState(Path.Combine(baseDir, "ui.json"), Path.Combine(baseDir, "config.json"));

            Assembly assembly = Assembly.GetExecutingAssembly();
            string manifestResource = assembly.GetManifestResourceNames()
                .Single(name => name.EndsWith("ui.manifest.json", StringComparison.Ordinal));
            string manifestJson;
            using (Stream manifest = assembly.GetManifestResourceStream(manifestResource)
                       ?? throw new InvalidOperationException("ui.manifest.json не встроен в SiaPLC-Atlas"))
            using (var reader = new StreamReader(manifest, Encoding.UTF8))
                manifestJson = reader.ReadToEnd();
            var descriptor = SiaManifestLoader.Load(manifestJson);
            var host = new AtlasProgramHost();
            SiaUiRuntime runtime = SiaUiBootstrap.Use(descriptor, host,
                Path.Combine(baseDir, "ui.json"), Path.Combine(baseDir, "config.json"));
            _runtime = runtime;
            runtime.ApplyToApplication();
            host.StartPipe((request, _) =>
            {
                string command = request["cmd"] is JsonValue value && value.TryGetValue<string>(out string? cmd)
                    ? cmd.Trim() : "";
                if (command == "ping")
                    return Task.FromResult(new JsonObject { ["ok"] = true, ["app"] = AppInfo.Name, ["version"] = AppInfo.Version });
                if (command == "state")
                    return Task.FromResult(new JsonObject
                    {
                        ["ok"] = true, ["app"] = AppInfo.Name, ["version"] = AppInfo.Version,
                        ["theme"] = runtime.State.ThemeId, ["language"] = runtime.State.Language,
                        ["atlas"] = _vm?.AtlasState ?? "",
                    });
                return Task.FromResult(new JsonObject { ["ok"] = false, ["error"] = "unknown command" });
            });

            var vm = Program.Services.GetRequiredService<MainViewModel>();
            _vm = vm;
            _window = CreateWindow(vm);
            _window.Icon = BuildIcon();
            _trayLanguage = runtime.State.Language;
            _tray = BuildTray();
            runtime.Changed += OnRuntimeChanged;

            var started = WebServer.Start(
                vm,
                ShowWindow,
                () => _window?.OpenSettings(AppInfo.Name),
                Program.Services.GetRequiredService<ILogger>());
            WebServer.ShowcaseShot = query => _window?.ShowcaseShot(query)
                ?? "{\"ok\":false,\"error\":\"окно ещё не создано\"}";
            vm.ServerStatus = started;
            _window.RefreshNetworkStatus();

            if (runtime.State.StartInTray)
            {
                _window.ShowInTaskbar = false;
                FileLogger.Write("окно: живёт в трее, откроется по ярлыку или значку");
            }
            else
            {
                ShowWindow();
            }

            desktop.Exit += (_, _) =>
            {
                WebServer.Stop();
                host.StopPipe();
                runtime.Changed -= OnRuntimeChanged;
                _tray?.Dispose();
                _tray = null;
                FileLogger.Write("выход");
            };
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Меняет подписи трея при смене языка Kit.</summary>
    private void OnRuntimeChanged()
    {
        if (_runtime is null) return;
        string language = _runtime.State.Language;
        if (string.Equals(language, _trayLanguage, StringComparison.OrdinalIgnoreCase)) return;
        _trayLanguage = language;
        var old = _tray;
        _tray = BuildTray();
        old?.Dispose();
    }

    /// <summary>
    /// Старый ui.json Atlas имеет numeric schema и вложенное window. До первого запуска Kit
    /// переносим шрифт, Zoom, тему, язык и поведение окна в sia.ui.state/1, сохраняя бэкап.
    /// </summary>
    private static void PrepareUiState(string path, string configPath)
    {
        if (!File.Exists(path)) return;
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;
            if (root.TryGetProperty("schema", out JsonElement schema)
                && schema.ValueKind == JsonValueKind.String
                && schema.GetString() == SiaUiState.CurrentSchema) return;

            double font = 20, zoom = 1;
            bool startInTray = false, openMaximized = false;
            if (root.TryGetProperty("font_size", out JsonElement fontNode) && fontNode.TryGetDouble(out double f)) font = f;
            if (root.TryGetProperty("zoom", out JsonElement zoomNode) && zoomNode.TryGetDouble(out double z)) zoom = z;
            if (root.TryGetProperty("window", out JsonElement window) && window.ValueKind == JsonValueKind.Object)
            {
                if (window.TryGetProperty("start_in_tray", out JsonElement tray) && tray.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    startInTray = tray.GetBoolean();
                if (window.TryGetProperty("open_maximized", out JsonElement max) && max.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    openMaximized = max.GetBoolean();
            }

            string? namedTheme = root.TryGetProperty("theme", out JsonElement themeNode) && themeNode.ValueKind == JsonValueKind.String
                ? themeNode.GetString() : null;
            SiaGlobe.UI.Kit.Theming.SiaThemeSpec? theme = SiaThemeRuntime.Find(namedTheme);
            if (theme is null || !new[] { "luma-1", "vectra-9", "kiber-7", "qubit-11" }.Contains(theme.Id, StringComparer.Ordinal))
                theme = SiaThemeRuntime.Find(ConfigText(configPath, "theme"));
            string themeId = theme?.Id ?? "luma-1";

            string? language = root.TryGetProperty("language", out JsonElement langNode) && langNode.ValueKind == JsonValueKind.String
                ? langNode.GetString() : null;
            if (language is not ("ru" or "en" or "zh"))
                language = ConfigText(configPath, "language");
            if (language is not ("ru" or "en" or "zh")) language = "ru";

            var state = new SiaUiState
            {
                ThemeId = themeId,
                Language = language,
                FontSize = font,
                Zoom = zoom,
                StartInTray = startInTray,
                OpenMaximized = openMaximized,
                Options = new JsonObject(),
            };
            File.Copy(path, path + ".before-kit", overwrite: true);
            File.WriteAllText(path, JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
            FileLogger.Write("ui.json: старое состояние перенесено в sia.ui.state/1");
        }
        catch (Exception error)
        {
            FileLogger.Write("ui.json: перенос не выполнен — " + error.Message);
        }
    }

    private static string? ConfigText(string path, string name)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using JsonDocument config = JsonDocument.Parse(File.ReadAllText(path));
            return config.RootElement.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()?.Trim() : null;
        }
        catch { return null; }
    }

    private TrayIcon? BuildTray()
    {
        var icon = _window?.Icon ?? BuildIcon();
        var nativeMenu = new NativeMenu();
        var open = new NativeMenuItem(AtlasLocalizer.Instance["tray.open"]);
        open.Click += (_, _) => ShowWindow();
        nativeMenu.Items.Add(open);
        nativeMenu.Items.Add(new NativeMenuItemSeparator());
        var exit = new NativeMenuItem(AtlasLocalizer.Instance["tray.exit"]);
        exit.Click += (_, _) =>
        {
            IsShuttingDown = true;
            desktopShutdown();
        };
        nativeMenu.Items.Add(exit);
        var tray = new TrayIcon
        {
            Icon = icon,
            ToolTipText = AtlasLocalizer.Instance["tray.tip"],
            IsVisible = true,
            Menu = nativeMenu
        };
        tray.Clicked += (_, _) => ShowWindow();
        var icons = new TrayIcons();
        TrayIcon.SetIcons(this, icons);
        icons.Add(tray);
        return tray;
    }

    private static void desktopShutdown()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime)
            lifetime.Shutdown();
    }

    internal void ShowWindow()
    {
        if (_window is null && _vm is not null)
        {
            _window = CreateWindow(_vm);
            _window.Icon = BuildIcon();
        }
        var window = _window;
        if (window is null) return;
        try
        {
            window.ShowInTaskbar = true;
            if (!window.IsVisible) window.Show();
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.WindowState = _runtime?.State.OpenMaximized == true ? WindowState.Maximized : WindowState.Normal;
            window.Activate();
            window.Focus();
            FileLogger.Write("окно: показано (" + window.WindowState + ")");
        }
        catch (Exception error)
        {
            FileLogger.Write("окно: " + error.Message);
        }
    }

    private static WindowIcon? BuildIcon()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://SiaPLC-Atlas/Assets/atlas.ico"));
            return new WindowIcon(stream);
        }
        catch
        {
            return null;
        }
    }
}
