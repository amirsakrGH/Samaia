using System.Globalization;
using System.Windows;
using Samaia.Core.Models;

namespace Samaia.App.Localization;

/// <summary>Live UI language switching: swaps the string dictionary; XAML uses DynamicResource "S.*" keys.</summary>
public static class Loc
{
    static ResourceDictionary? _current;

    public static AppLanguage Language { get; private set; } = AppLanguage.Arabic;
    public static FlowDirection FlowDirection => Language == AppLanguage.Arabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
    public static CultureInfo Culture => Language == AppLanguage.Arabic ? CultureInfo.GetCultureInfo("ar-EG") : CultureInfo.GetCultureInfo("en-US");

    public static void Apply(AppLanguage language)
    {
        Language = language;
        var dict = new ResourceDictionary { Source = new Uri($"pack://application:,,,/Samaia;component/Localization/Strings.{(language == AppLanguage.Arabic ? "ar" : "en")}.xaml") };
        var merged = Application.Current.Resources.MergedDictionaries;
        if (_current is not null) merged.Remove(_current);
        merged.Add(dict);
        _current = dict;
    }

    public static string Get(string key) => Application.Current?.TryFindResource("S." + key) as string ?? key;

    public static string Format(string key, params object?[] args) => string.Format(Culture, Get(key), args);
}
