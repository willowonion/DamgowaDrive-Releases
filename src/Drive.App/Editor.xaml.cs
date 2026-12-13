using static Drive.App.Services.Strings;

namespace Drive.App;

public partial class Editor : Window
{
    private readonly Dashboard dashboard;
    private readonly DriveVm? row;
    private readonly Guid identity;
    public Guid? GroupFocus { get; private set; }
    public bool CreatedGroup { get; private set; }
    private bool testing;
    private LanBinding? binding;
    private ConnectionMode Mode => (ConnectionMode)ModeSelector.SelectedIndex;

    public Editor(Dashboard dashboard, DriveVm? row)
    {
        InitializeComponent();
        this.dashboard = dashboard;
        this.row = row;
        var p = row?.Model;
        identity = p?.Id ?? Guid.NewGuid();
        MaxHeight = SystemParameters.WorkArea.Height;
        Title = Get(p == null ? "Add" : "Edit");
        Remove.Visibility = p == null ? Visibility.Collapsed : Visibility.Visible;
        Letter.ItemsSource = Enumerable.Range('D',23).Reverse().Select(c => (char)c).ToArray();
        var used = Environment.GetLogicalDrives();
        Letter.SelectedItem = p?.Letter ?? Letter.Items.Cast<char>().FirstOrDefault(c =>
            dashboard.Drives.All(d => d.Model.Letter != c) && !used.Any(x => x[0] == c), 'Z');
        Display.Text = p?.Name ?? "";
        Host.Text = p?.Host ?? "";
        Scheme.SelectedIndex = p?.Https == false ? 1 : 0;
        Port.Text = (p?.Port ?? 443).ToString();
        Folder.Text = p?.Folder ?? "/";
        User.Text = p?.User ?? "";
        PasswordHint.Text = Get(p == null ? "Protected" : "KeepPassword");
        Auto.IsChecked = p?.AutoConnect ?? false;
        Reconnect.IsChecked = p?.AutoReconnect ?? true;
        ReadOnly.IsChecked = p?.ReadOnly ?? false;
        Cache.SelectedIndex = p?.FullCache == true ? 1 : 0;
        CacheSettings.IsExpanded = p is { FullCache: true } || p is { MaxGiB: not 10 } || p is { AgeHours: not 24 };
        Limit.Text = (p?.MaxGiB ?? 10).ToString();
        Age.Text = (p?.AgeHours ?? 24).ToString();
        LocalIp.Text = p?.Lan?.Ip ?? "";
        Share.Text = p?.Lan?.Share ?? Folder.Text.TrimEnd('/').Split('/').Last();
        binding = p?.Lan;
        if (dashboard.Components.WebDavIssue=="MissingWinFsp") dashboard.RefreshWinFsp();
        ModeSelector.SelectedIndex = (int)(p?.Mode ?? ConnectionMode.WebDav);
        Closing += (_, e) => e.Cancel = testing;
    }

    private static string DisplayMac(string hex) =>
        string.Join(":", Enumerable.Range(0,6).Select(i => hex.Substring(i*2,2)));
    private void ShowPair() => Paired.Text = binding == null ? Get("PairHelp") :
        Format("Paired", binding.Ip,DisplayMac(binding.Mac));
    private void ResetPair(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        binding = null;
        if (Paired != null) ShowPair();
    }

    private void ModeChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (DavSection == null || ModeSelector.SelectedIndex < 0) return;
        Multi.Visibility = row == null && Mode != ConnectionMode.WebDav ? Visibility.Visible : Visibility.Collapsed;
        LanSection.Visibility = Mode == ConnectionMode.WebDav ? Visibility.Collapsed : Visibility.Visible;
        DavSection.Visibility = CacheSettings.Visibility = Mode == ConnectionMode.Smb ? Visibility.Collapsed : Visibility.Visible;
        ReadOnlyNote.Visibility = Mode == ConnectionMode.WebDav ? Visibility.Collapsed : Visibility.Visible;
        ReadOnlyNote.Text = Get(Mode == ConnectionMode.Smb ? "SmbReadOnly" : "ReadOnlyDav");
        Scheme.IsEnabled = Mode == ConnectionMode.WebDav;
        if (!Scheme.IsEnabled) Scheme.SelectedIndex = 0;
        PathHint.Text = Get(Mode == ConnectionMode.Automatic ? "HybridPath" : "PathHint");
        TestButton.Content = Get(Mode == ConnectionMode.Smb ? "LocalTest" : "DavTest");
        Result.Text = "";
        ShowPair();
        Setup.ShowFor(dashboard,Mode);
    }

    private void OpenMulti(object sender, RoutedEventArgs e)
    {
        if (testing || row != null || Mode == ConnectionMode.WebDav) return;
        try
        {
            if (ReadOnly.IsChecked == true) throw new DriveException("SmbReadOnly");
            var existing = dashboard.Servers.FirstOrDefault(n => n.Ip == LocalIp.Text.Trim());
            var multi = new SmbWindow(dashboard,existing?.Id,existing == null) { Owner = this };
            if (existing == null)
                multi.Prefill(Mode == ConnectionMode.Automatic,Display.Text.Trim(),LocalIp.Text.Trim(),
                    User.Text.Trim(),Password.Password,Host.Text.Trim(),Port.Text.Trim(),Folder.Text.Trim(),
                    Share.Text.Trim(),Letter.SelectedItem is char letter ? letter : null,binding,
                    Auto.IsChecked == true,Reconnect.IsChecked == true);
            var saved=multi.ShowDialog();
            Setup.ShowFor(dashboard,Mode);
            if (saved!=true) return;
            GroupFocus = multi.FocusId;
            CreatedGroup = true;
            Password.Clear();
            DialogResult = true;
        }
        catch (Exception error) { ShowError(error); }
    }

    private void OnScheme(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (Port != null && Port.Text is "" or "443" or "80")
            Port.Text = Scheme.SelectedIndex == 0 ? "443" : "80";
    }

    private void Busy(bool value)
    {
        testing = value;
        Form.IsEnabled = Actions.IsEnabled = Remove.IsEnabled = !value;
    }

    private async void PairClicked(object sender, RoutedEventArgs e)
    {
        Busy(true);
        try
        {
            Result.Text = Get("CheckingLan");
            string name = Share.Text.Trim();
            var device = await LocalNas.CheckAsync(LocalIp.Text.Trim(),name,null);
            if (MessageBox.Show(this,Format("PairConfirm",device.Ip,DisplayMac(device.Mac)),Title,
                MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                Result.Text = "";
                return;
            }
            binding = device;
            if (Folder.Text.Trim() is "" or "/") Folder.Text = "/" + name + "/";
            ShowPair();
            Result.Text = Get("PairOK");
        }
        catch (Exception error) { ShowError(error); }
        finally { Busy(false); }
    }

    private Profile? Read(bool testDav = false)
    {
        int.TryParse(Port.Text,out var port);
        int.TryParse(Limit.Text,out var limit);
        int.TryParse(Age.Text,out var age);
        var previous = row?.Model;
        bool reuse = Password.Password.Length == 0 && previous != null;
        var lan = Mode == ConnectionMode.WebDav || testDav ? null :
            (binding ?? throw new DriveException("PairNeeded")) with { Share = Share.Text.Trim() };
        var profile = new Profile(identity, Display.Text.Trim(), Host.Text.Trim(), port,
            Scheme.SelectedIndex == 0, Mode == ConnectionMode.Smb ? "/" : Folder.Text.Trim(), User.Text.Trim(),
            reuse ? previous!.Password : Password.Password, (char)(Letter.SelectedItem ?? ' '),
            Auto.IsChecked == true, ReadOnly.IsChecked == true, Cache.SelectedIndex == 1, limit, age,
            Reconnect.IsChecked == true, testDav ? ConnectionMode.WebDav : Mode, lan);
        profile.Validate(dashboard.Drives.Select(x => x.Model));
        if (reuse && (testDav ? (previous!.Mode == ConnectionMode.Smb || previous.User != profile.User ||
            previous.Url != profile.Url) : !profile.SameTarget(previous!))) throw new DriveException("Reenter");
        if (!profile.Https && MessageBox.Show(this,Get("HttpWarning"),Title,MessageBoxButton.YesNo,
            MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return null;
        return profile;
    }

    private async void TestClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var p = Read(Mode != ConnectionMode.Smb);
            if (p == null) return;
            Busy(true);
            if (p.Mode == ConnectionMode.Smb)
            {
                Result.Text = Get("CheckingLan");
                var issue = await LocalNas.ProblemAsync(p.Lan!);
                if (issue != null) throw new DriveException(issue);
                Result.Text = Get("PairOK");
                return;
            }
            var engine = dashboard.Components.Engine ?? throw new DriveException(dashboard.Components.Problem ?? "MissingRclone");
            Result.Text = Get("Testing");
            await engine.TestAsync(p);
            Result.Text = Get("TestPass");
            Vault.Log("TestOK",p);
        }
        catch (Exception error) { ShowError(error); }
        finally { Busy(false); }
    }

    private void SaveClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var p = Read();
            if (p == null) return;
            dashboard.Update(row,p);
            Password.Clear();
            DialogResult = true;
        }
        catch (Exception error) { ShowError(error); }
    }

    private void DeleteClicked(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this,Get("DeleteConfirm"),Title,MessageBoxButton.YesNo,
            MessageBoxImage.Warning,MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try { dashboard.Update(row,null); DialogResult = true; }
        catch (Exception error) { ShowError(error); }
    }
    private void ShowError(Exception error)
    {
        var code = DriveException.Classify(error);
        if (code == "BadCache") CacheSettings.IsExpanded = true;
        Result.Text = Get(code);
        Vault.Log(code);
    }
}
