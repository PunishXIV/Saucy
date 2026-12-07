using System;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace Saucy.Resources;

/// <summary>
/// Selects which language of the *Strings.resx files is used. The files without a language suffix
/// (English) are the fallback for anything untranslated.
/// </summary>
internal static class Localization
{
    /// <summary>
    /// Language code and the name shown in the settings dropdown (always in its own language).
    /// The codes are Dalamud's UI language codes, so "Automatic" can match them directly.
    /// </summary>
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

    /// <summary>The resx culture for a Dalamud language code.</summary>
    internal static CultureInfo CultureFor(string code) => CultureInfo.GetCultureInfo(CultureNameFor(code));

    internal static CultureInfo Current { get; private set; } = CultureInfo.GetCultureInfo("en");

    /// <summary>The .NET culture whose resx files hold a language, where it differs from Dalamud's code.</summary>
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

    /// <summary>Applies the configured language, or Dalamud's UI language when none is configured.</summary>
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

    /// <summary>
    /// The Culture property of every generated *Strings class under this namespace, so a newly added
    /// resx file is picked up without having to be listed here.
    /// </summary>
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
