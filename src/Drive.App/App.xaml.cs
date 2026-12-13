using Microsoft.Win32;
using System.Windows.Media;
using static Drive.App.Services.Strings;

namespace Drive.App;

public partial class App : Application
{
    private Vault? vault;
    private TrayHost? host;
    private bool paletteReady;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            Strings.Load("auto");
            WindowsHost.RequireNative();
            vault = new Vault();
            Strings.Load(vault.Data.Language);
            ExplorerIcons.ClearOwned();
            host = new TrayHost(vault);
            host.Start();
        }
        catch (Exception error)
        {
            MessageBox.Show(Get(DriveException.Classify(error)), "Damgowa Drive Mount",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(1);
        }
    }
    internal void EnsurePalette()
    {
        if (paletteReady) return;
        Palette();
        paletteReady=true;
        SystemEvents.UserPreferenceChanged+=OnPreference;
    }

    private void OnPreference(object sender, UserPreferenceChangedEventArgs e) =>
        Dispatcher.InvokeAsync(Palette);

    internal void Palette()
    {
        string preference = vault!.Data.Appearance;
#pragma warning disable WPF0001
        ThemeMode = preference switch
        {
            "Dark" => ThemeMode.Dark, "Light" => ThemeMode.Light, _ => ThemeMode.System
        };
#pragma warning restore WPF0001
        var dark = preference == "Dark" || (preference == "System" &&
            Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0);
        void Brush(string key, string light, string night)
        {
            var value = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? night : light));
            value.Freeze();
            Resources[key] = value;
        }
        Brush("Flyout", "#F1F1F4", "#242529");
        Brush("FlyoutHover", "#FAFAFC", "#323439");
        Brush("FlyoutLine", "#DFE0E5", "#383B43");
        Brush("FlyoutInk", "#24262C", "#F2F3F6");
        Brush("Surface", "#F5F7F9", "#13171B");
        Brush("Panel", "#FFFFFF", "#22272F");
        Brush("Edge", "#DDE3EB", "#38414E");
        Brush("Ink", "#172337", "#F3F6FA");
        Brush("Muted", "#536478", "#B3C0D1");
        Brush("Blue", "#145CCC", "#8BBAFF");
        Brush("Teal", "#006E71", "#69E2D9");
        Brush("Accent", "#007679", "#00777A");
        Brush("Hover", "#005F63", "#006769");
        Brush("Soft", "#F2F5F7", "#2B333E");
        Brush("Selected", "#E5F5F4", "#14393B");
        Brush("Outline", "#58AEAC", "#4BA9A7");
        Brush("Track", "#E4EBEE", "#3D4855");
        Brush("Tint", "#E1F4F2", "#143D40");
        Brush("Note", "#FFF4D8", "#47381C");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (paletteReady) SystemEvents.UserPreferenceChanged -= OnPreference;
        host?.Dispose();
        if (vault != null) ExplorerIcons.ClearOwned();
        vault?.Dispose();
        base.OnExit(e);
    }
}
