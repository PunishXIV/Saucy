using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Resources;

namespace Saucy.Localization;

// Saved in old configs: never reorder or reuse a number.
public enum UiLanguage
{
    English = 0,
    ChineseSimplified = 1
}

public static class Loc
{
    private static readonly Lazy<Dictionary<string, (ResourceManager Resources, string Name)>> ByEnglish = new(BuildEnglishIndex);

    public static string T(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return ByEnglish.Value.TryGetValue(text, out var entry)
            ? entry.Resources.GetString(entry.Name, Resources.Localization.Current) ?? text
            : text;
    }

    // InvariantCulture: a chat line must not disagree with the log line about "1.5" vs "1,5".
    public static string Format(string format, params object?[] args) =>
        string.Format(CultureInfo.InvariantCulture, format, args);

    // ImGui slider/drag formats reach native printf, so a translation must not introduce a specifier.
    public static string Printf(string text) => text.Replace("%", "%%");

    private static Dictionary<string, (ResourceManager, string)> BuildEnglishIndex()
    {
        var index = new Dictionary<string, (ResourceManager, string)>(StringComparer.Ordinal);
        var stringsTypes = typeof(Loc).Assembly.GetTypes()
            .Where(t => t.Namespace?.StartsWith("Saucy.Resources", StringComparison.Ordinal) == true && t.Name.EndsWith("Strings", StringComparison.Ordinal));
        foreach (var type in stringsTypes)
        {
            if (type.GetProperty("ResourceManager", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null) is not ResourceManager resources ||
                resources.GetResourceSet(CultureInfo.InvariantCulture, true, true) is not { } english)
            {
                continue;
            }

            foreach (var item in english)
            {
                if (item is DictionaryEntry { Key: string name, Value: string value })
                {
                    index.TryAdd(value, (resources, name));
                }
            }
        }

        return index;
    }
}

public readonly struct LocText
{
    private readonly ResourceManager _resources;
    private readonly string _name;
    private readonly object?[] _args;

    private LocText(ResourceManager resources, string name, object?[] args)
    {
        _resources = resources;
        _name = name;
        _args = args;
    }

    public static LocText Of(ResourceManager resources, string name, params object?[] args) => new(resources, name, args);

    public string English => Render(CultureInfo.InvariantCulture);

    public string Localized => Render(Resources.Localization.Current);

    private string Render(CultureInfo culture)
    {
        var format = _resources.GetString(_name, culture) ?? _name;
        return _args is not { Length: > 0 } ? format : Loc.Format(format, _args);
    }

    public override string ToString() => English;
}
