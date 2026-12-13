using Microsoft.Win32;
using static Drive.App.Services.Strings;

namespace Drive.App;
public partial class PreferencesWindow : Window
{
    private readonly Vault vault;
    private readonly string[] languages = ["auto","ko","en","ja"];
    private readonly string[] themes = ["System","Light","Dark"];
    public PreferencesWindow(Vault vault)
    {
        InitializeComponent();
        this.vault = vault;
        Locale.SelectedIndex = Math.Max(0, Array.IndexOf(languages, vault.Data.Language));
        Mode.SelectedIndex = Math.Max(0, Array.IndexOf(themes, vault.Data.Appearance));
        MaxHeight = SystemParameters.WorkArea.Height;
        Executable.Text = vault.Data.RclonePath;
        UseIcon.IsChecked = vault.Data.ExplorerIcon;
        StartInTray.IsChecked = vault.Data.StartInTray;
    }
    private void BrowseClicked(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "rclone.exe|rclone.exe", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true && string.Equals(Path.GetFileName(dialog.FileName),
            "rclone.exe", StringComparison.OrdinalIgnoreCase)) Executable.Text = dialog.FileName;
    }
    private void ResetClicked(object sender, RoutedEventArgs e) => Executable.Clear();
    private void SaveClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            vault.Save(vault.Data with { Language = languages[Locale.SelectedIndex],
                Appearance = themes[Mode.SelectedIndex], RclonePath = Executable.Text, ExplorerIcon = UseIcon.IsChecked == true,
                StartInTray = StartInTray.IsChecked == true });
            ((App)Application.Current).Palette();
            DialogResult = true;
        }
        catch (Exception error) { MessageBox.Show(this, Get(DriveException.Classify(error))); }
    }
    private void Launch(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch { MessageBox.Show(this, Get("Unexpected")); }
    }
    private void RcloneLink(object sender, RoutedEventArgs e) => Launch("https://rclone.org/downloads/");
    private void WinFspLink(object sender, RoutedEventArgs e) => Launch(WebDavSupport.Page);
    private void WinFspSource(object sender, RoutedEventArgs e) => Launch("https://github.com/winfsp/winfsp");
    private void Notices(object sender, RoutedEventArgs e) => Launch(Path.Combine(AppContext.BaseDirectory,"THIRD-PARTY-NOTICES.txt"));
    private void Privacy(object sender, RoutedEventArgs e) => Launch(Path.Combine(AppContext.BaseDirectory,"PRIVACY.txt"));
    private void ViewLog(object sender, RoutedEventArgs e) => Launch(Path.Combine(Vault.Root,"events.log"));
}
