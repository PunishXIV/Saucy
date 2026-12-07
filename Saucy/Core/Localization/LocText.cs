using System.Globalization;
using System.Resources;

namespace Saucy.Localization;

/// <summary>
/// A user-facing message carried as its resx entry plus arguments, so the same message can be
/// logged in English and printed to chat in the current UI language.
/// </summary>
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

    /// <summary>The message in English, for logs.</summary>
    public string English => Render(CultureInfo.InvariantCulture);

    /// <summary>The message in the current UI language, for chat.</summary>
    public string Localized => Render(Resources.Localization.Current);

    private string Render(CultureInfo culture)
    {
        var format = _resources.GetString(_name, culture) ?? _name;
        return _args is not { Length: > 0 } ? format : Loc.Format(format, _args);
    }

    public override string ToString() => English;
}
