using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Automation;
using static Drive.App.Services.Strings;

namespace Drive.App;

public partial class SmbWindow : Window
{
    private sealed record Row(Guid Id, string Name, CheckBox Use, ComboBox Letter, Grid Panel, TextBlock Route)
    {
        public char? Choice => Use.IsChecked == true && Letter.SelectedIndex > 0 ? (char)(Letter.SelectedIndex + 'D' - 1) : null;
    }
    private readonly Dashboard dashboard;
    private readonly List<Row> rows = [];
    private SmbNas? current;
    private LanBinding? device;
    private bool busy, loading;
    private bool Hybrid => GroupMode.SelectedIndex == 0;
    private bool SingleRoot => Hybrid && Whole.IsChecked == true;
    private char? RootLetter => SingleRoot && WholeLetter.SelectedIndex >= 0 ?
        (char)('Z' - WholeLetter.SelectedIndex) : null;
    private IEnumerable<char> RootReservation => RootLetter.HasValue ? [RootLetter.Value] : [];
    private void WholeLetterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!loading && IsInitialized) ShowPaths();
    }
    private void WholeChanged(object sender, RoutedEventArgs e)
    {
        Result.Text = "";
        if (SingleRoot)
        {
            var occupied = dashboard.Drives.Where(d => d.Model.NasId != id).Select(d => d.Model.Letter)
                .Concat(rows.Where(r => r.Choice.HasValue).Select(r => r.Choice!.Value))
                .Concat(Environment.GetLogicalDrives().Select(d => d[0])).ToHashSet();
            var preferred = current?.RootDrive?.Letter;
            var suggested = preferred.HasValue && !occupied.Contains(preferred.Value)
                ? preferred : SmbNas.SuggestLetter("Z",occupied);
            WholeLetter.SelectedIndex = suggested.HasValue ? 'Z' - suggested.Value : -1;
            if (suggested == null) Result.Text = Get("NoLetters");
        }
        RefreshState();
    }

    private HashSet<string>? localList, remoteList;
    private readonly HashSet<string> verifiedPaths = new(StringComparer.Ordinal);
    private GroupDav? ReadDav() => Hybrid ? GroupDav.Create(DavHost.Text,
        int.TryParse(DavPort.Text, out var port) ? port : 0,DavRoot.Text) : null;
    private void ProtocolChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading || !IsInitialized) return;
        Result.Text = "";
        RefreshState();
    }
    private void AccountChanged(object sender, RoutedEventArgs e)
    {
        if (loading || !IsInitialized) return;
        localList = null;
        ClearDavChecks();
    }
    private void DavChanged(object sender, TextChangedEventArgs e)
    {
        if (!loading && IsInitialized) ClearDavChecks();
    }
    private void ClearDavChecks()
    {
        remoteList = null;
        verifiedPaths.Clear();
        Result.Text = "";
        RefreshState();
    }

    private void ShowPaths()
    {
        GroupDav? dav = null;
        string? issue = null;
        if (Hybrid)
        {
            try { dav = GroupDav.Create("example.org",443,DavRoot.Text); }
            catch (DriveException error) { issue = Get(error.Code); }
        }
        foreach (var r in rows)
        {
            r.Route.Visibility = Hybrid && !SingleRoot ? Visibility.Visible : Visibility.Collapsed;
            if (!Hybrid || SingleRoot) continue;
            if (dav == null) { r.Route.Text = issue; continue; }
            string marker = verifiedPaths.Contains(r.Name) ? "  ✓" :
                remoteList != null && !remoteList.Contains(r.Name) ? "  ·  " + Get("NoDavMatch") : "";
            if (localList != null && !localList.Contains(r.Name)) marker += "  ·  " + Get("NoSmbMatch");
            var path = dav.Folder(r.Name);
            r.Route.Text = "WebDAV  " + path + marker;
            r.Route.ToolTip = r.Route.Text;
        }
    }
    private int selected = -1;
    private string initial = "";
    private string Snapshot() => string.Join("\n",new[] { NasName.Text, Ip.Text, User.Text, ManualName.Text,
        Hybrid.ToString(),SingleRoot.ToString(),RootLetter.ToString()!,DavHost.Text,DavPort.Text,DavRoot.Text,
        device?.Network.ToString() ?? "", device?.Mac ?? "", Auto.IsChecked.ToString()!, Reconnect.IsChecked.ToString()! }
        .Concat(rows.Select(r => r.Name + "/" + r.Choice)));
    private Guid id;
    public Guid? FocusId { get; private set; }

    public SmbWindow(Dashboard dashboard, Guid? nasId, bool newEntry = false)
    {
        InitializeComponent();
        this.dashboard = dashboard;
        if (dashboard.Components.WebDavIssue=="MissingWinFsp") dashboard.RefreshWinFsp();
        MaxHeight = SystemParameters.WorkArea.Height;
        foreach (int c in Enumerable.Range('D',23).Reverse()) WholeLetter.Items.Add(((char)c).ToString() + ":");
        foreach (var nas in dashboard.Servers) ServerList.Items.Add(nas);
        ServerList.Items.Add(Get("NewNas"));
        if (newEntry) ServerList.SelectedIndex = ServerList.Items.Count - 1;
        else ServerList.SelectedItem = (object?)dashboard.Servers.FirstOrDefault(s => s.Id == nasId) ?? ServerList.Items[0];
        Closing += (_,e) => e.Cancel = busy;
    }

    // This is an unsaved new profile. Never extract another profile's protected password.
    public void Prefill(bool hybrid, string name, string ip, string user, string password,
        string host, string port, string folder, string share, char? letter, LanBinding? paired, bool auto, bool reconnect)
    {
        loading = true;
        try
        {
            GroupMode.SelectedIndex = hybrid ? 0 : 1;
            NasName.Text = name;
            Ip.Text = ip;
            User.Text = user;
            Password.Password = password;
            DavHost.Text = host;
            DavPort.Text = port;
            DavRoot.Text = GroupDav.ParentOf(folder,share);
            device = paired?.Ip == ip ? paired : null;
            Auto.IsChecked = auto;
            Reconnect.IsChecked = reconnect;
            if (!string.IsNullOrEmpty(share)) AddRow(new NasShare(Guid.NewGuid(),share,letter));
        }
        finally { loading = false; RefreshState(); }
    }

    private void NewClicked(object sender, RoutedEventArgs e) => ServerList.SelectedIndex = ServerList.Items.Count - 1;
    private void SelectServer(object sender, SelectionChangedEventArgs e)
    {
        if (loading) return;
        loading = true;
        if (selected >= 0 && (Password.Password.Length != 0 || Snapshot() != initial) &&
            MessageBox.Show(this,Get("GroupUpdate"),Title,MessageBoxButton.YesNo,MessageBoxImage.Question,
                MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            ServerList.SelectedIndex = selected;
            loading = false;
            return;
        }
        selected = ServerList.SelectedIndex;
        current = ServerList.SelectedItem as SmbNas;
        id = current?.Id ?? Guid.NewGuid();
        NasName.Text = current?.Name ?? "";
        Ip.Text = current?.Ip ?? "";
        User.Text = current?.User ?? "";
        Password.Clear();
        ManualName.Clear();
        PassHint.Text = Get(current == null ? "Protected" : "KeepPassword");
        Auto.IsChecked = current?.AutoConnect ?? false;
        Reconnect.IsChecked = current?.AutoReconnect ?? true;
        GroupMode.SelectedIndex = current == null || current.WebDav != null ? 0 : 1;
        Whole.IsChecked = current?.RootDrive != null;
        WholeLetter.SelectedIndex = current?.RootDrive is RootDrive root ? 'Z' - root.Letter : -1;
        DavHost.Text = current?.WebDav?.Host ?? "";
        DavPort.Text = (current?.WebDav?.Port ?? 443).ToString();
        DavRoot.Text = current?.WebDav?.Root ?? "/";
        localList = remoteList = null;
        verifiedPaths.Clear();
        device = current?.Binding(current.Shares[0].Name);
        Remove.Visibility = current == null ? Visibility.Collapsed : Visibility.Visible;
        Result.Text = "";
        rows.Clear();
        Entries.Items.Clear();
        if (current != null) foreach (var item in current.Shares) AddRow(item);
        initial = Snapshot();
        loading = false;
        RefreshState();
    }
    private void RefreshState()
    {
        Setup.ShowFor(dashboard, Hybrid ? ConnectionMode.Automatic : ConnectionMode.Smb);
        DavBox.Visibility = CheckPaths.Visibility = Hybrid ? Visibility.Visible : Visibility.Collapsed;
        ModeHint.Text = Get(SingleRoot ? "SplitHint" : Hybrid ? "GroupHybrid" : "LocalOnly");
        WholeLetter.Visibility = SingleRoot ? Visibility.Visible : Visibility.Collapsed;
        BrowseWeb.Visibility = SingleRoot ? Visibility.Collapsed : Visibility.Visible;
        RootHelp.Text = Get(SingleRoot ? "WholeHelp" : "BaseHelp");
        CheckPaths.Content = Get(SingleRoot ? "CheckRoot" : "CheckPaths");
        Auto.Content = Get(Hybrid ? "Auto" : "LocalAuto");
        ShowPaths();
        BindingStatus.Text = device == null ? Get("LocalOnly") : Format("Paired",device.Ip,
            string.Join(":", Enumerable.Range(0,6).Select(i => device.Mac.Substring(i*2,2))));
        Empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        DisconnectGroup.Visibility = dashboard.Group(id).Any(d => d.Live) ? Visibility.Visible : Visibility.Collapsed;
        ConnectButton.IsEnabled = rows.Any(r => r.Use.IsChecked == true);
        CheckPaths.IsEnabled = SingleRoot || ConnectButton.IsEnabled;
    }
    private void ResetBinding(object sender, TextChangedEventArgs e)
    {
        if (loading || BindingStatus == null) return;
        device = null;
        localList = null;
        Result.Text = "";
        RefreshState();
    }
    private void Busy(bool value)
    {
        busy = value;
        Form.IsEnabled = Actions.IsEnabled = !value;
        if (!value) RefreshState();
    }
    private async Task RunAsync(Func<Task> operation)
    {
        if (busy) return;
        Busy(true);
        try { await operation(); }
        catch (Exception ex)
        {
            string code = DriveException.Classify(ex);
            Result.Text = Get(code);
            Vault.Log(code);
        }
        finally { Busy(false); }
    }

    private IEnumerable<char> Taken(Row except) =>
        dashboard.Drives.Where(d => d.Model.NasId != id).Select(d => d.Model.Letter)
        .Concat(rows.Where(r => r != except && r.Choice != null).Select(r => r.Choice!.Value))
        .Concat(RootReservation).Concat(Environment.GetLogicalDrives().Select(s => s[0]));

    private void AddRow(NasShare share)
    {
        LanBinding.ValidateShare(share.Name);
        if (rows.Any(r => r.Name.Equals(share.Name,StringComparison.OrdinalIgnoreCase))) throw new DriveException("DuplicateShare");
        var grid = new Grid { Margin = new Thickness(10,3,10,3) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(66) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(105) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        var use = new CheckBox { IsChecked = share.Letter != null, VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { Text = share.Name, ToolTip = share.Name, TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0,0,8,0), VerticalAlignment = VerticalAlignment.Center };
        var letter = new ComboBox { Width=88, HorizontalAlignment=HorizontalAlignment.Left,
            IsEnabled = share.Letter != null, VerticalContentAlignment=VerticalAlignment.Center };
        letter.Items.Add("—");
        foreach (var c in Enumerable.Range('D',23)) letter.Items.Add(((char)c).ToString() + ":");
        letter.SelectedIndex = share.Letter.HasValue ? share.Letter.Value - 'D' + 1 : 0;
        var remove = new Button { Content="×", Style=(Style)FindResource("SmallAction"), FontSize=17, ToolTip=Get("Delete") };
        AutomationProperties.SetName(use,share.Name);
        AutomationProperties.SetName(letter,share.Name + " " + Get("Letter"));
        AutomationProperties.SetName(remove,share.Name + " " + Get("Delete"));
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,3,6,3) };
        var route = new TextBlock { FontSize = 12, Margin = new Thickness(0,3,0,0),
            TextTrimming = TextTrimming.CharacterEllipsis };
        route.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        name.FontWeight = FontWeights.SemiBold;
        labels.Children.Add(name);
        labels.Children.Add(route);
        Grid.SetColumn(labels,1); Grid.SetColumn(letter,2); Grid.SetColumn(remove,3);
        grid.Children.Add(use); grid.Children.Add(labels); grid.Children.Add(letter); grid.Children.Add(remove);
        var row = new Row(share.Id,share.Name,use,letter,grid,route);
        rows.Add(row);
        Entries.Items.Add(grid);
        use.Click += (_,_) =>
        {
            letter.IsEnabled = use.IsChecked == true;
            if (letter.IsEnabled)
            {
                var suggestion = SmbNas.SuggestLetter(row.Name, Taken(row));
                if (suggestion.HasValue) letter.SelectedIndex = suggestion.Value - 'D' + 1;
                else { Result.Text = Get("NoLetters"); use.IsChecked = false; letter.IsEnabled = false; }
            }
            else letter.SelectedIndex = 0;
            RefreshState();
        };
        remove.Click += (_,_) => { rows.Remove(row); Entries.Items.Remove(grid); RefreshState(); };
    }

    private void ManualKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; AddClicked(sender,e); }
    }
    private void AddClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var name = ManualName.Text.Trim();
            var suggestion = SmbNas.SuggestLetter(name,dashboard.Drives.Where(d => d.Model.NasId != id)
                .Select(d => d.Model.Letter).Concat(rows.Where(r => r.Choice.HasValue).Select(r => r.Choice!.Value))
                .Concat(RootReservation).Concat(Environment.GetLogicalDrives().Select(d => d[0])));
            AddRow(new NasShare(Guid.NewGuid(),name,suggestion));
            ManualName.Clear();
            Result.Text = suggestion == null ? Get("NoLetters") : "";
            RefreshState();
        }
        catch (Exception ex) { Result.Text = Get(DriveException.Classify(ex)); }
    }

    private async Task<bool> PairAsync(bool reset)
    {
        if (!reset && device != null) return true;
        Result.Text = Get("CheckingLan");
        var candidate = await LocalNas.CheckAsync(Ip.Text.Trim(),rows.FirstOrDefault()?.Name ?? "share",null);
        var mac = string.Join(":", Enumerable.Range(0,6).Select(i => candidate.Mac.Substring(i*2,2)));
        if (MessageBox.Show(this, Format("PairConfirm",candidate.Ip,mac),Title,MessageBoxButton.YesNo,
            MessageBoxImage.Question,MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            Result.Text = "";
            return false;
        }
        device = candidate;
        Result.Text = Get("PairOK");
        return true;
    }
    private string Secret(GroupDav? target = null)
    {
        var user = User.Text.Trim();
        var password = Password.Password;
        if (password.Length == 0 && current != null)
        {
            if (device == null || !current.CanReuse(user,device,target)) throw new DriveException("Reenter");
            password = current.Password;
        }
        SmbNas.ValidateLogin(user,password);
        return password;
    }
    private async void PairClicked(object sender, RoutedEventArgs e) =>
        await RunAsync(async () => { await PairAsync(true); });

    private async void BrowseClicked(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (!await PairAsync(false)) return;
        var password = Secret();
        Result.Text = Get("SearchingShares");
        var server = device!;
        await LocalNas.CheckAsync(server.Ip,server.Share,server);
        var list = await ShareBrowser.BrowseAsync(server,User.Text.Trim(),password).WaitAsync(TimeSpan.FromSeconds(15));
        localList = list.ToHashSet(StringComparer.OrdinalIgnoreCase);
        MergeList(list);
    });

    private void MergeList(string[] list)
    {
        if (list.Length > 1000) throw new DriveException("TooManyFolders");
        var existing = rows.Select(r => r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var name in list)
            if (existing.Add(name)) AddRow(new NasShare(Guid.NewGuid(),name,null));
        Result.Text = list.Length == 0 ? Get("BrowseFailed") : Format("SharesFound",list.Length);
    }

    private Rclone Engine => dashboard.Components.Engine ??
        throw new DriveException(dashboard.Components.Problem ?? "MissingRclone");

    private async void BrowseDavClicked(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        var dav = ReadDav() ?? throw new DriveException("BadMode");
        var profile = dav.Probe(User.Text.Trim(),Secret(dav));
        Result.Text = Get("Testing");
        var list = await Engine.BrowseAsync(profile);
        remoteList = list.ToHashSet(StringComparer.Ordinal);
        MergeList(list);
    });

    private async void CheckPathsClicked(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        var dav = ReadDav() ?? throw new DriveException("BadMode");
        var profile = dav.Probe(User.Text.Trim(),Secret(dav));
        if (SingleRoot)
        {
            Result.Text = Get("Testing");
            await Engine.TestAsync(profile);
            Result.Text = Get("RootVerified");
            return;
        }
        var selectedRows = rows.Where(r => r.Choice != null).ToArray();
        if (selectedRows.Length == 0) throw new DriveException("NeedShare");
        verifiedPaths.Clear();
        var failures = new List<string>();
        foreach (var row in selectedRows)
        {
            Result.Text = row.Name + "  ·  " + Get("Testing");
            try
            {
                await Engine.TestAsync(profile with { Folder = dav.Folder(row.Name) });
                verifiedPaths.Add(row.Name);
                ShowPaths();
            }
            catch (DriveException ex) when (ex.Code == "NoFolder") { failures.Add(row.Name); }
            catch (Exception ex) { Result.Text = row.Name + "  ·  " + Get(DriveException.Classify(ex)); return; }
        }
        Result.Text = failures.Count == 0 ? Format("PathsReady",verifiedPaths.Count)
            : Get("NoFolder") + "  " + string.Join(", ",failures);
    });

    private async void DisconnectClicked(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (MessageBox.Show(this,Get(dashboard.Group(id).Any(d => d.UsesVfs) ? "ExitConfirmGroup" : "DisconnectSmb"),Title,MessageBoxButton.YesNo,MessageBoxImage.Question,
            MessageBoxResult.No) != MessageBoxResult.Yes) return;
        var issues = await dashboard.DisconnectAsync(dashboard.Group(id)).WaitAsync(TimeSpan.FromSeconds(75));
        Result.Text = issues.Length == 0 ? Get("Offline") : string.Join("\n",issues.Select(d=>d.ExitDetail));
    });

    private async void SaveClicked(object sender, RoutedEventArgs e) => await RunAsync(() => SaveAsync(false));
    private async void SaveConnectClicked(object sender, RoutedEventArgs e) => await RunAsync(() => SaveAsync(true));
    private async Task SaveAsync(bool connect)
    {
        if (!dashboard.Ready) throw new DriveException("Busy");
        if (ManualName.Text.Trim().Length != 0) throw new DriveException("AddBeforeSave");
        if (rows.Count == 0) throw new DriveException("NeedShare");
        if (rows.Any(r => r.Use.IsChecked == true && !r.Choice.HasValue)) throw new DriveException("BadLetter");
        if (!await PairAsync(false)) return;
        var dav = ReadDav();
        var root = SingleRoot ? new RootDrive(current?.RootDrive?.Id ?? Guid.NewGuid(),
            RootLetter ?? throw new DriveException("NoLetters")) : null;
        var nas = new SmbNas(id,NasName.Text.Trim(),device!.Ip,device.Network,device.Mac,User.Text.Trim(),Secret(dav),
            Auto.IsChecked == true,Reconnect.IsChecked == true,
            rows.Select(r => new NasShare(r.Id,r.Name,r.Choice)).ToList(),dav,root);
        nas.Validate();
        // Check the old group by letter before deriving fresh cache identities for moved shares.
        nas = nas.IsolateChangedTargets(current);
        if (root != null && !dashboard.Group(id).Any(d => d.Live && d.Model.Letter == root.Letter))
            WindowsHost.CheckFree(nas.RootProfile());
        foreach (var share in nas.Shares.Where(s => s.Letter.HasValue))
        {
            var p = nas.ProfileFor(share);
            if (!dashboard.Group(id).Any(d => d.Model.Letter == p.Letter && d.Live))
                WindowsHost.CheckFree(p);
        }
        if (dav != null && !SingleRoot && remoteList != null)
        {
            var missing = nas.Shares.Where(s => s.Letter != null && !remoteList.Contains(s.Name) &&
                !verifiedPaths.Contains(s.Name)).Select(s => s.Name).ToArray();
            if (missing.Length > 0 && MessageBox.Show(this,Format("MissingDavWarn",string.Join(", ",missing)),Title,
                MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No) != MessageBoxResult.Yes) return;
        }
        dashboard.SaveGroup(current,nas);
        current = nas;
        var drives = dashboard.Group(id);
        Password.Clear();
        if (connect)
        {
            Result.Text = Get("Connecting");
            DriveVm[] errors;
            try { errors = await dashboard.ConnectAsync(drives).WaitAsync(TimeSpan.FromSeconds(75)); }
            catch (TimeoutException)
            {
                MessageBox.Show(this,Get("StillConnecting"),Title,MessageBoxButton.OK,MessageBoxImage.Information);
                errors=[];
            }
            if (errors.Any(d=>d.LastError=="MissingWinFsp") && dashboard.Components.WebDavIssue=="MissingWinFsp")
            {
                errors=errors.Where(d=>d.LastError!="MissingWinFsp").ToArray();
                WebDavSetup.OpenDialog(dashboard,this);
            }
            if (errors.Length > 0)
                MessageBox.Show(this,Get("SavedWithIssues") + "\n\n" + string.Join("\n",errors.Take(6).Select(d=>d.ExitDetail)),
                    Title,MessageBoxButton.OK,MessageBoxImage.Warning);
        }
        FocusId = dashboard.Displayed.FirstOrDefault(d=>d.Model.NasId==id)?.Model.Id;
        busy = false;
        DialogResult = true;
    }

    private void DeleteClicked(object sender, RoutedEventArgs e)
    {
        if (!dashboard.Ready || current == null || MessageBox.Show(this,Get("DeleteNasConfirm"),Title,MessageBoxButton.YesNo,
            MessageBoxImage.Question,MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try { dashboard.SaveGroup(current,null); Password.Clear(); DialogResult = true; }
        catch (Exception ex) { Result.Text = Get(DriveException.Classify(ex)); }
    }
}
