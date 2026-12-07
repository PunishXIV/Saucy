using System;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace Saucy.Resources;

internal static class Localization
{
    internal static readonly (string Code, string Name, string EnglishName)[] SupportedLanguages =
    [
        ("en", "English", "English"),
        ("de", "Deutsch", "German"),
        ("fr", "Français", "French"),
        ("ja", "日本語", "Japanese"),
        ("zh", "简体中文", "Chinese (Simplified)"),
        ("tw", "繁體中文", "Chinese (Traditional)"),
        ("ko", "한국어", "Korean"),
    ];

    internal static CultureInfo CultureFor(string code) => CultureInfo.GetCultureInfo(CultureNameFor(code));

    internal static CultureInfo Current { get; private set; } = CultureInfo.GetCultureInfo("en");

    private static string CultureNameFor(string code) => code switch
    {
        "zh" => "zh-Hans",
        "tw" => "zh-Hant",
        _ => code,
    };

    internal static void Init()
    {
        Svc.PluginInterface.LanguageChanged += OnDalamudLanguageChanged;
        Apply();
    }

    internal static void Dispose() => Svc.PluginInterface.LanguageChanged -= OnDalamudLanguageChanged;

    internal static void Apply()
    {
        var code = string.IsNullOrEmpty(C.Language) ? Svc.PluginInterface.UiLanguage : C.Language;
        Current = ResolveCulture(code);

        foreach (var property in CultureProperties.Value)
        {
            property.SetValue(null, Current);
        }

        global::Saucy.Saucy.RefreshCommandHelp();
        TripleTriad.Data.GameDataLoader.ApplyNameLanguage();
    }

    private static readonly Lazy<PropertyInfo[]> CultureProperties = new(() =>
        typeof(Localization).Assembly.GetTypes()
            .Where(t => t.Namespace is { } ns && ns.StartsWith(typeof(Localization).Namespace!, StringComparison.Ordinal) && t.Name.EndsWith("Strings", StringComparison.Ordinal))
            .Select(t => t.GetProperty("Culture", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            .Where(p => p is not null && p.PropertyType == typeof(CultureInfo) && p.CanWrite)
            .ToArray()!);

    private static void OnDalamudLanguageChanged(string langCode)
    {
        if (string.IsNullOrEmpty(C.Language))
        {
            Apply();
        }
    }

    private static CultureInfo ResolveCulture(string? code)
    {
        foreach (var (supported, _, _) in SupportedLanguages)
        {
            if (string.Equals(supported, code, StringComparison.OrdinalIgnoreCase))
            {
                return CultureInfo.GetCultureInfo(CultureNameFor(supported));
            }
        }

        return CultureInfo.GetCultureInfo("en");
    }
}
