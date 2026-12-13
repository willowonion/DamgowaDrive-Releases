using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Windows.Markup;

namespace Drive.App.Services;

public static class Strings
{
    private static Dictionary<string, string> values = new();
    public static string Language { get; private set; } = "en";
    public static void Load(string requested)
    {
        var language = requested == "auto" ? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName : requested;
        Language = language is "ko" or "ja" ? language : "en";
        var asm = Assembly.GetExecutingAssembly();
        using var json = asm.GetManifestResourceStream($"Drive.App.Resources.{Language}.json")!;
        values = JsonSerializer.Deserialize<Dictionary<string,string>>(json)!;
    }
    public static string Get(string key) => values.GetValueOrDefault(key, key);
    public static string Format(string key, params object[] args) => string.Format(Get(key), args);
}

public sealed class TExtension(string key) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider provider) => Strings.Get(key);
}
