using static Drive.App.Services.Strings;

namespace Drive.App;

public partial class MainWindow : Window
{
    private readonly TrayHost owner;
    private readonly Vault vault;
    private readonly Dashboard dashboard;
    private readonly DriveActions actions;
    private bool exiting => owner.Exiting;
    private bool dialog { get=>owner.Dialog; set=>owner.Dialog=value; }

    internal MainWindow(TrayHost owner,Vault vault,Dashboard dashboard,DriveActions actions,Guid? selected)
    {
        this.owner=owner;
        this.vault=vault;
        this.dashboard=dashboard;
        this.actions=actions;
        InitializeComponent();
        DataContext=dashboard;
        dashboard.DisplayChanged+=DisplayChanged;
        DriveList.SelectionChanged+=(_,_)=>Details.ScrollToHome();
        DriveList.SelectedItem=dashboard.Displayed.FirstOrDefault(d=>d.Model.Id==selected);
        DisplayChanged();
        Height=Math.Max(MinHeight,Math.Min(Height,SystemParameters.WorkArea.Height));
        Closed+=(_,_) =>
        {
            dashboard.DisplayChanged-=DisplayChanged;
            var last=(DriveList.SelectedItem as DriveVm)?.Model.Id;
            DataContext=null;
            owner.MainClosed(this,last);
        };
    }

    internal void SelectDrive(DriveVm item) => DriveList.SelectedItem=item;
    internal void SetExit(string key) => NormalExit.Content=Get(key);
    private void Warn(string message) => owner.Warn(message);
    private Task Inspect() => owner.Inspect();
    private async void ExitApp(object sender,RoutedEventArgs e) => await owner.ExitAsync();
    private async void ForceExitClicked(object sender,RoutedEventArgs e) => await owner.ForceExitAsync();

    private void DisplayChanged()
    {
        if (DriveList.SelectedItem == null && dashboard.Displayed.Count > 0) DriveList.SelectedIndex=0;
    }
    private void ShowSetup(object sender,RoutedEventArgs e) => owner.ShowSetup();

    private async void CheckTools(object sender, RoutedEventArgs e)
    {
        if (exiting || dialog) return;
        await Inspect();
        if (exiting) return;
        try
        {
            await Task.WhenAll(dashboard.Drives.Select(d => d.PollAsync(dashboard.Components, true, true)));
            if (!exiting) await dashboard.UpdateRoutesAsync(true,true);
        }
        catch (Exception ex) { if (!exiting) Warn(Get(DriveException.Classify(ex))); }
    }
    private void Edit(DriveVm? item)
    {
        if (dialog || exiting || !dashboard.Ready || item is { Editable: false }) return;
        if (item?.Model.NasId is Guid id) { ShowShares(id); return; }
        dialog = true;
        try
        {
            var index = item == null ? vault.Data.Profiles.Count : dashboard.Drives.IndexOf(item);
            var editor = new Editor(dashboard, item) { Owner = this };
            if (editor.ShowDialog() == true)
            {
                if (editor.CreatedGroup)
                    DriveList.SelectedItem = dashboard.Displayed.FirstOrDefault(d => d.Model.Id == editor.GroupFocus)
                        ?? dashboard.Displayed.FirstOrDefault();
                else DriveList.SelectedIndex = Math.Min(index, dashboard.Drives.Count - 1);
                if (DriveList.SelectedItem is DriveVm chosen) DriveList.ScrollIntoView(chosen);
            }
        }
        finally { dialog = false; }
    }
    private void ManageShares(object sender, RoutedEventArgs e) => ShowShares((DriveList.SelectedItem as DriveVm)?.Model.NasId);

    private void ShowShares(Guid? nasId)
    {
        if (dialog || exiting || !dashboard.Ready) return;
        var before = (DriveList.SelectedItem as DriveVm)?.Model.Id;
        dialog = true;
        try
        {
            var form = new SmbWindow(dashboard,nasId) { Owner = this };
            form.ShowDialog();
            DriveList.SelectedItem = dashboard.Displayed.FirstOrDefault(x => x.Model.Id == form.FocusId)
                ?? dashboard.Displayed.FirstOrDefault(x => x.Model.Id == before) ?? dashboard.Displayed.FirstOrDefault();
            if (DriveList.SelectedItem is DriveVm row) DriveList.ScrollIntoView(row);
        }
        finally { dialog = false; }
    }
    private void NewDrive(object sender, RoutedEventArgs e) => Edit(null);
    private void EditDrive(object sender, RoutedEventArgs e) => Edit(Row(sender));
    private static DriveVm Row(object sender) => (DriveVm)((FrameworkElement)sender).DataContext;

    private async void Preferences(object sender, RoutedEventArgs e)
    {
        if (dialog || exiting) return;
        dialog = true;
        try
        {
            if (new PreferencesWindow(vault) { Owner = this }.ShowDialog() == true)
            {
                foreach (var drive in dashboard.Drives) drive.RefreshIcon();
                await Inspect();
            }
        }
        finally { dialog = false; }
    }

    private void Open(DriveVm item) => actions.Open(item);
    private void OpenDrive(object sender, RoutedEventArgs e) => Open(Row(sender));
    private void OpenEntry(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ChangedButton == System.Windows.Input.MouseButton.Left && dashboard.Ready && !dialog)
            Open(Row(sender));
    }
    private void DriveKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter && DriveList.SelectedItem is DriveVm item
            && dashboard.Ready && !dialog)
        {
            Open(item);
            e.Handled = true;
        }
    }
    private async void ToggleDrive(object sender, RoutedEventArgs e) => await actions.Toggle(Row(sender));
    private async void ConnectAllClicked(object sender,RoutedEventArgs e) => await actions.RunBatch(dashboard.AllMode);
    private async void ApproveDrive(object sender,RoutedEventArgs e) => await actions.Approve(Row(sender));

}
