using System.Windows.Controls;
using static Drive.App.Services.Strings;

namespace Drive.App;

// The same opt-in instructions are shown inline while editing, or in a small dialog
// after a manual connection that actually needed the driver. Startup never opens it.
public partial class WebDavSetup : UserControl
{
    private Dashboard? dashboard;
    private Window? dialog;
    public WebDavSetup() => InitializeComponent();

    internal void ShowFor(Dashboard model,ConnectionMode mode)
    {
        dashboard=model;
        Visibility=WebDavSupport.Offer(mode,model.Components.WebDavIssue)
            ? Visibility.Visible : Visibility.Collapsed;
    }

    internal static void OpenDialog(Dashboard model, Window? owner)
    {
        if (model.Components.WebDavIssue!="MissingWinFsp") return;
        var panel=new WebDavSetup { dashboard=model, Margin=new Thickness(14,7,14,11) };
        var window=new Window
        {
            Title=Get("Title"), Content=panel, Width=Math.Min(518,SystemParameters.WorkArea.Width),
            SizeToContent=SizeToContent.Height, ResizeMode=ResizeMode.NoResize,
            ShowInTaskbar=owner==null,
            WindowStartupLocation=owner==null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner
        };
        window.SetResourceReference(Window.BackgroundProperty,"Surface");
        if (owner!=null) window.Owner=owner;
        panel.dialog=window;
        panel.Later.IsCancel=true;
        if (model.RefreshWinFsp()) panel.Installed();
        window.ShowDialog();
    }

    private void Feedback(string message)
    {
        Status.Text=message;
        Status.Visibility=Visibility.Visible;
    }

    private void OpenClicked(object sender,RoutedEventArgs args)
    {
        try
        {
            // No elevated process, automatic download, installation, or per-user data in the URL.
            Process.Start(new ProcessStartInfo(WebDavSupport.Page) { UseShellExecute=true });
            Feedback(Get("SetupOpened"));
        }
        catch { Feedback(Get("SetupBrowserFailed")+"  "+WebDavSupport.Page); }
    }

    private void CheckClicked(object sender,RoutedEventArgs args)
    {
        if (dashboard==null) return;
        if (dashboard.RefreshWinFsp()) Installed();
        else Feedback(Get("SetupNotFound"));
    }

    private void Installed()
    {
        Explanation.Visibility=OpenPage.Visibility=Check.Visibility=Visibility.Collapsed;
        Feedback(Format("SetupFound",dashboard!.Components.WinFspVersion) +
            (dialog==null ? "" : " "+Get("SetupReconnect")));
        Later.Content=Get("TrayOK");
        Later.Focus();
    }

    private void LaterClicked(object sender,RoutedEventArgs args)
    {
        if (dialog!=null) { dialog.Close(); return; }
        if (dashboard?.Components.Ready==true) { Visibility=Visibility.Collapsed; return; }
        Notice.Visibility=Visibility.Collapsed;
        Restore.Visibility=Visibility.Visible;
        Restore.Focus();
    }

    private void Expand(object sender,RoutedEventArgs args)
    {
        Restore.Visibility=Visibility.Collapsed;
        Notice.Visibility=Visibility.Visible;
        Check.Focus();
    }
}
