/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
namespace SiaPLC.FbdMini.Services;

/// <summary>
/// Константы для общего WebView2Panel (он проверяет имена локальных хостов).
/// Оболочка, темы и настройки Atlas больше не используют legacy-классы FBD.
/// </summary>
public static class AppConfig
{
    public const string ProgramId = "SiaPLC-Atlas";
    public const string ProgramName = "SiaPLC-Atlas";
    public const string WebHostName = "atlas.local";
    public const string WidgetHostName = "atlaswidgets.local";
}
