using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using static Drive.App.Services.Strings;
using Forms = System.Windows.Forms;
using PixelPoint = System.Drawing.Point;

namespace Drive.App;

internal sealed class QuickInbox { public string? PendingError { get; set; } }

public partial class QuickWindow : Window
{
    private readonly Action showMain;
    private readonly Dashboard dashboard;
    private readonly DriveActions actions;
    private PixelPoint anchor, dismissed;
    private long dismissal;
    private bool placing, scheduled, closed, settling;
    private readonly OverlayConfirmation confirmation=new();
    private readonly QuickInbox inbox;
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);

    internal QuickWindow(Dashboard dashboard,Action showMain,Func<bool> available,QuickInbox inbox,Action setup)
    {
        this.inbox=inbox;
        this.showMain=showMain;
        this.dashboard=dashboard;
        actions=new DriveActions(dashboard,()=>available() && IsVisible,Ask,Report,setup);
        InitializeComponent();
        DataContext=dashboard;
        DpiChanged += (_,_)=>Relayout();
        dashboard.PropertyChanged += OnRows;
        IsVisibleChanged += (_,_)=> { if (!IsVisible) FinishPrompt(false); };
        Closed += (_,_)=> { closed=true; dashboard.PropertyChanged-=OnRows; FinishPrompt(false); DataContext=null; };
    }
    private void OnRows(object? sender,PropertyChangedEventArgs e)
    {
        if (e.PropertyName==null || e.PropertyName==nameof(Dashboard.Total)) Relayout();
    }
    private void Relayout()
    {
        if (!IsVisible || scheduled || closed) return;
        scheduled=true;
        Dispatcher.InvokeAsync(()=> { scheduled=false; Place(); }, DispatcherPriority.Loaded);
    }
    private void Place(bool preparing=false)
    {
        if (placing || (!preparing && !IsVisible) || closed) return;
        placing=true;
        try
        {
            var monitor=Forms.Screen.FromPoint(anchor);
            var screen=monitor.Bounds;
            var work=monitor.WorkingArea;
            var dpi=VisualTreeHelper.GetDpi(this);
            Width=Math.Min(TrayPlacement.Width,work.Width/dpi.DpiScaleX);
            double target;
            if (Prompt.Visibility==Visibility.Visible)
            {
                Question.Measure(new Size(Math.Max(1,Width-82),double.PositiveInfinity));
                target=Math.Clamp(144+Math.Ceiling(Question.DesiredSize.Height),182,TrayPlacement.MaxHeight);
            }
            else target=TrayPlacement.Height(dashboard.Displayed.Count,dashboard.Displayed.Count(d=>d.NeedsApproval));
            Height=Math.Min(target,work.Height/dpi.DpiScaleY);
            UpdateLayout();
            var edge=TrayPlacement.Edge(work.Left-screen.Left,work.Top-screen.Top,screen.Right-work.Right,screen.Bottom-work.Bottom);
            int w=(int)Math.Round(Width*dpi.DpiScaleX), h=(int)Math.Round(Height*dpi.DpiScaleY);
            var pos=TrayPlacement.Anchor(work.Left,work.Top,work.Width,work.Height,w,h,edge);
            // Move above the taskbar on the icon's monitor. WPF handles size changes.
            if (!SetWindowPos(new WindowInteropHelper(this).Handle,new IntPtr(-1),pos.X,pos.Y,0,0,0x0011))
                Vault.Log("QuickPositionFailed");
        }
        finally { placing=false; }
    }
    internal void Pop(PixelPoint point)
    {
        anchor=point;
        dismissal=0;
        // Pre-position before drawing. The window never starts at zero opacity.
        new WindowInteropHelper(this).EnsureHandle();
        Place(preparing:true);
        settling=true;
        Show();
        Place();
        Activate();
        Scroller.ScrollToHome();
        if (inbox.PendingError is string text) { inbox.PendingError=null; Report(text); }
        Dispatcher.InvokeAsync(()=>
        {
            settling=false;
            if (!IsVisible || closed) return;
            Place();
            if (!IsActive)
            {
                var cursor=Forms.Cursor.Position;
                if (Math.Abs(cursor.X-anchor.X)<=14 && Math.Abs(cursor.Y-anchor.Y)<=14) Activate();
            }
        },DispatcherPriority.ContextIdle);
    }
    internal bool JustDismissedAt(PixelPoint p)
    {
        // Clicking the icon again often deactivates the overlay before NotifyIcon receives mouse-up.
        bool same=dismissal>0 && TrayClick.SameDismissal(Environment.TickCount64-dismissal,
            p.X-dismissed.X,p.Y-dismissed.Y);
        dismissal=0;
        return same;
    }
    private void LeavePopup(object? sender,EventArgs e)
    {
        if (!IsVisible || Dispatcher.HasShutdownStarted || closed) return;
        var cursor=Forms.Cursor.Position;
        if (settling && Math.Abs(cursor.X-anchor.X)<=14 && Math.Abs(cursor.Y-anchor.Y)<=14) return;
        dismissed=cursor;
        dismissal=Environment.TickCount64;
        Hide();
    }

    // Confirmation never runs a modal message loop. A focus change cancels the pending action.
    private Task<bool> Ask(string question,string accept)
    {
        if (!IsVisible || confirmation.Pending || closed) return Task.FromResult(false);
        var response=confirmation.Begin();
        ShowPrompt(question,accept,true);
        return response;
    }
    private void Report(string text)
    {
        if (Dispatcher.HasShutdownStarted) return;
        if (closed || !IsVisible) { inbox.PendingError=text; return; }
        FinishPrompt(false);
        ShowPrompt(text,Get("TrayOK"),false);
    }
    private void ShowPrompt(string text,string accept,bool confirm)
    {
        Home.Visibility=Visibility.Collapsed;
        Prompt.Visibility=Visibility.Visible;
        CancelAction.Visibility=confirm ? Visibility.Visible : Visibility.Collapsed;
        AcceptAction.Content=accept;
        PromptTitle.Text=confirm ? accept : Get("Error");
        Question.Text=text;
        QuestionScroll.ScrollToHome();
        Place();
        (confirm ? CancelAction : AcceptAction).Focus();
    }
    private void FinishPrompt(bool accepted)
    {
        if (Prompt.Visibility==Visibility.Visible)
        {
            Prompt.Visibility=Visibility.Collapsed;
            Home.Visibility=Visibility.Visible;
            Relayout();
        }
        confirmation.Finish(accepted,IsVisible && !closed);
    }
    private void QuickKey(object sender,KeyEventArgs e)
    {
        if (e.Key!=Key.Escape) return;
        if (Prompt.Visibility==Visibility.Visible) FinishPrompt(false);
        else Hide();
        e.Handled=true;
    }
    private void AcceptPrompt(object sender,RoutedEventArgs e) => FinishPrompt(true);
    private void CancelPrompt(object sender,RoutedEventArgs e) => FinishPrompt(false);
    private void RevealMain(object sender,RoutedEventArgs e) { Hide(); showMain(); }
    private static DriveVm Item(object sender) => (DriveVm)((FrameworkElement)sender).DataContext;
    private async void ChangeOne(object sender,RoutedEventArgs e) => await actions.Toggle(Item(sender));
    private async void ReturnHome(object sender,RoutedEventArgs e) => await actions.Approve(Item(sender));
    private void OpenOne(object sender,RoutedEventArgs e)
    {
        var item=Item(sender);
        if (item.CanOpen) { if (actions.Open(item)) Hide(); }
        else if (item.CanPick) item.QuickPick=!item.QuickPick;
    }
    private async void ConnectBatch(object sender,RoutedEventArgs e) =>
        await actions.RunBatch(dashboard.QuickMode);
}
