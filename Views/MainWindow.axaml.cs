/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Net.NetworkInformation;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using SiaGlobe.UI.Kit;
using SiaGlobe.UI.Kit.Controls;
using SiaGlobe.UI.Kit.Theming;
using SiaGlobe.UI.Kit.Updates;
using SiaGlobe.UI.Kit.Windows;
using SiaPLC.FbdMini.Controls;
using SiaPLC.FbdMini.Services;
using SiaPLCAtlas.Services;
using SiaPLCAtlas.ViewModels;

namespace SiaPLCAtlas.Views;

/// <summary>
/// Главное окно Atlas на SiaGlobe.UI.Kit: оболочка, шапка, темы, настройки и подвал
/// создаются ядром по ui.manifest.json. Прикладное тело — WebView2Panel и строка сети.
/// </summary>
public sealed class MainWindow : SiaShellWindow
{
    private readonly MainViewModel _vm;
    private readonly SiaPrivacyToggle _privacyToggle;
    private readonly WebView2Panel _webHost;
    private readonly TextBlock _lanLabel;
    private readonly TextBlock _lanUrlText;
    private readonly TextBlock _lanStatusText;
    private readonly TextBlock _statusCenterText;
    private readonly DispatcherTimer _networkTimer;
    private string _lastTheme;
    private string _lastLanguage;

    private static string ShotArg(string query, string name)
    {
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var at = pair.IndexOf('=');
            var key = at < 0 ? pair : pair[..at];
            if (!key.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            return at < 0 ? "" : Uri.UnescapeDataString(pair[(at + 1)..].Replace('+', ' '));
        }
        return "";
    }

    /// <summary>
    /// GET /api/showcase-shot?out=...png|webp&amp;format=png|webp&amp;theme=luma-1&amp;privacy=1
    /// Полный кадр Atlas: нативное окно и WebView2 через PrintWindow строго по клиентскому контуру.
    /// Privacy скрывает LAN-адрес в строке сети. После кадра подписи возвращаются.
    /// </summary>
    public string ShowcaseShot(string query)
    {
        var output = ShotArg(query, "out");
        if (string.IsNullOrWhiteSpace(output))
            return JsonSerializer.Serialize(new { ok = false, error = "не задан out" });
        output = Path.GetFullPath(output);
        var format = ShotArg(query, "format").TrimStart('.').ToLowerInvariant();
        if (format.Length == 0) format = Path.GetExtension(output).TrimStart('.').ToLowerInvariant();
        if (format is not ("png" or "webp"))
            return JsonSerializer.Serialize(new { ok = false, error = "формат только png или webp" });
        var quality = int.TryParse(ShotArg(query, "quality"), out var q) ? Math.Clamp(q, 1, 100) : 100;
        var privacy = ShotArg(query, "privacy") != "0";
        var shotTheme = Runtime.State.ThemeId;
        string? saved = null;
        var error = "";
        var oldLabel = ""; var oldUrl = ""; var oldStatus = "";
        try
        {
            if (privacy)
            {
                Dispatcher.UIThread.InvokeAsync(() =>
                {
                    oldLabel = _lanLabel.Text ?? ""; oldUrl = _lanUrlText.Text ?? ""; oldStatus = _lanStatusText.Text ?? "";
                    _lanLabel.Text = Runtime.Host.GetText("network.lan");
                    _lanUrlText.Text = Runtime.Host.GetText("network.hidden");
                    _lanStatusText.Text = "";
                }).GetAwaiter().GetResult();
                Thread.Sleep(180);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(output) ?? ".");
            var hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (format == "png")
            {
                saved = Dispatcher.UIThread.InvokeAsync(() => WindowShot.Capture(hwnd, output)).GetAwaiter().GetResult();
            }
            else
            {
                var temp = Path.Combine(Path.GetTempPath(), "sia-atlas-showcase-" + Guid.NewGuid().ToString("N") + ".png");
                try
                {
                    var png = Dispatcher.UIThread.InvokeAsync(() => WindowShot.Capture(hwnd, temp)).GetAwaiter().GetResult();
                    if (png is not null) saved = ShowcaseExport.TryWebp(png, output, quality, out error) ? output : null;
                    else error = "PrintWindow вернул пустой кадр";
                }
                finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
            }
            if (saved is null && error.Length == 0) error = "PrintWindow вернул пустой кадр";
        }
        catch (Exception ex) { error = ex.Message; }
        finally
        {
            try
            {
                if (privacy)
                    Dispatcher.UIThread.InvokeAsync(() => { _lanLabel.Text = oldLabel; _lanUrlText.Text = oldUrl; _lanStatusText.Text = oldStatus; }).GetAwaiter().GetResult();
            }
            catch (Exception ex) { FileLogger.Write("showcase: восстановление вида — " + ex.Message); }
        }
        var size = saved is null ? (0, 0) : ShowcaseExport.RasterSize(saved);
        return JsonSerializer.Serialize(new
        {
            ok = saved is not null, path = saved ?? "", format, theme = shotTheme, privacy,
            width = size.Item1, height = size.Item2, error
        });
    }

    public MainWindow(SiaUiRuntime runtime, MainViewModel vm) : base(runtime)
    {
        _vm = vm;
        ConfigureShellBaseSize(1500, 950, 1000, 650);
        _privacyToggle = new SiaPrivacyToggle(runtime);
        SetHeaderRight(_privacyToggle);

        var body = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        _webHost = new WebView2Panel { UserDataName = "Atlas" };
        Grid.SetRow(_webHost, 0);
        body.Children.Add(_webHost);

        _lanLabel = Track(new TextBlock { VerticalAlignment = VerticalAlignment.Center });
        _lanLabel.Themed(TextBlock.ForegroundProperty, "FlMutedBrush");
        _lanUrlText = Track(new TextBlock { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        _lanUrlText.Themed(TextBlock.ForegroundProperty, "FlAccentBrush");
        _lanStatusText = Track(new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 360 });
        _lanStatusText.Themed(TextBlock.ForegroundProperty, "FlMutedBrush");
        _statusCenterText = Track(new TextBlock { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        _statusCenterText.Themed(TextBlock.ForegroundProperty, "FlTextBrush");

        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(_lanLabel);
        left.Children.Add(_lanUrlText);
        left.Children.Add(_lanStatusText);
        var statusGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*"), Margin = new Thickness(12, 0) };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(_statusCenterText, 1);
        statusGrid.Children.Add(left);
        statusGrid.Children.Add(_statusCenterText);
        var statusBar = new Border
        {
            MinHeight = 38, Padding = new Thickness(0, 4), BorderThickness = new Thickness(0, 1, 0, 0),
            Child = statusGrid,
        }.Themed(Border.BackgroundProperty, "FlPanelAltBrush").Themed(Border.BorderBrushProperty, "FlLineBrush");
        Grid.SetRow(statusBar, 1);
        body.Children.Add(statusBar);
        Body = body;
        StatusChanged += OnShellStatusChanged;
        if (Runtime.Host is AtlasProgramHost atlasHost) atlasHost.UpdateLaunchIssue += OnUpdateLaunchIssue;

        _lastTheme = runtime.State.ThemeId;
        _lastLanguage = runtime.State.Language;
        _webHost.ZoomFactor = runtime.State.ZoomScale;
        _webHost.Source = vm.LocalUrl;
        _webHost.Ready += (_, _) => FileLogger.Write("WebView2: страница готова " + _webHost.Address);
        _webHost.Failed += (_, message) =>
        {
            FileLogger.Write("WebView2: " + message);
            _statusCenterText.Text = message;
        };
        _webHost.WebMessage += OnWebMessage;

        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;

        _networkTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };
        _networkTimer.Tick += (_, _) => RefreshNetwork();
        _networkTimer.Start();
        Opened += (_, _) => RefreshNetwork();
        Closed += (_, _) =>
        {
            _networkTimer.Stop();
            _privacyToggle.Dispose();
            if (Runtime.Host is AtlasProgramHost atlasHost) atlasHost.UpdateLaunchIssue -= OnUpdateLaunchIssue;
            NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
            NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
        };

        UpdateNativeText();
    }

    /// <summary>Регистрирует текстовый элемент в трекере ролей шрифта Kit.</summary>
    private TextBlock Track(TextBlock block)
    {
        Fonts.Add(block, 16);
        return block;
    }

    /// <summary>Результат действия обновления (включая отсутствие SiaSetup) — в видимой строке состояния.</summary>
    private void OnShellStatusChanged(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        if (Dispatcher.UIThread.CheckAccess())
            _statusCenterText.Text = message;
        else
            Dispatcher.UIThread.Post(() => _statusCenterText.Text = message);
    }

    private void OnUpdateLaunchIssue(SiaSetupLaunchResult launch)
    {
        void Show() => _ = SiaUpdateNoticeWindow.ShowAsync(this, Runtime, launch);
        if (Dispatcher.UIThread.CheckAccess()) Show();
        else Dispatcher.UIThread.Post(Show);
    }

    public void OpenSettings(string _ = "") => ShowSettings();

    public void RefreshNetworkStatus() => RefreshNetwork();

    private void UpdateNativeText()
    {
        _statusCenterText.Text = Runtime.Host.FormatText("status.snapshot_fmt",
            _vm.AtlasBlocks, _vm.AtlasWidgets, _vm.AtlasBuiltAt);
        RefreshNetwork();
    }

    private void RefreshNetwork()
    {
        try
        {
            _lanLabel.Text = Runtime.Host.GetText("network.lan");
            if (_privacyToggle.IsHidden)
            {
                _lanUrlText.Text = Runtime.Host.GetText("network.hidden");
                _lanStatusText.Text = "";
                return;
            }
            var info = NetAddress.Resolve();
            var state = WebServer.State;
            bool lanBound = state.StartsWith("+:", StringComparison.Ordinal);
            if (lanBound && info.IsAvailable)
            {
                _lanUrlText.Text = info.Url(Config.Port);
                _lanStatusText.Text = Runtime.Host.GetText("network.available") + " · " + info.InterfaceName;
            }
            else if (!info.IsAvailable)
            {
                _lanUrlText.Text = _vm.LocalUrl;
                _lanStatusText.Text = Runtime.Host.GetText("network.no_lan");
            }
            else
            {
                _lanUrlText.Text = _vm.LocalUrl;
                _lanStatusText.Text = Runtime.Host.GetText("network.local_only");
            }
        }
        catch (Exception error)
        {
            FileLogger.Write("сеть: отображение не обновлено — " + error.Message);
        }
    }

    private void OnNetworkChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(RefreshNetwork);
    }

    /// <summary>Ядро Kit уже применило тему, язык, шрифт и Zoom; окно догоняет WebView и подписи.</summary>
    protected override void OnRuntimeChanged()
    {
        string theme = Runtime.State.ThemeId;
        string language = Runtime.State.Language;
        bool themeChanged = !string.Equals(_lastTheme, theme, StringComparison.OrdinalIgnoreCase);
        bool languageChanged = !string.Equals(_lastLanguage, language, StringComparison.OrdinalIgnoreCase);
        _lastTheme = theme;
        _lastLanguage = language;

        base.OnRuntimeChanged();
        _webHost.ZoomFactor = Runtime.State.ZoomScale;
        UpdateNativeText();
        if (themeChanged || languageChanged) _webHost.Reload();
    }

    /// <summary>Переключатель языка или темы на странице также меняет состояние SiaGlobe.UI.Kit.</summary>
    private void OnWebMessage(object? sender, string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("type", out var type)) return;
            if (type.GetString() == "atlas-theme")
            {
                if (doc.RootElement.TryGetProperty("theme", out var themeNode))
                {
                    string? themeId = themeNode.GetString();
                    var theme = SiaThemeRuntime.Find(themeId);
                    if (theme is not null && Runtime.Descriptor.Themes.Ordered.Contains(theme.Id, StringComparer.Ordinal)
                        && !string.Equals(Runtime.State.ThemeId, theme.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        Dispatcher.UIThread.Post(() => Runtime.SetTheme(theme.Id));
                    }
                }
                return;
            }
            if (type.GetString() != "atlas-language") return;
            if (!doc.RootElement.TryGetProperty("lang", out var langNode)) return;
            string? code = langNode.GetString();
            if (string.IsNullOrEmpty(code)
                || !Runtime.Descriptor.Languages.Ordered.Contains(code, StringComparer.Ordinal)
                || code == Runtime.State.Language) return;
            Dispatcher.UIThread.Post(() => Runtime.SetLanguage(code));
        }
        catch (Exception error)
        {
            FileLogger.Write("WebView message: " + error.Message);
        }
    }
}
