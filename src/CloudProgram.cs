using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Net.NetworkInformation;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

namespace Drive.Cloud;
internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        bool check=args.FirstOrDefault()=="--app-test";
        try
        {
            if(args.FirstOrDefault() is "--self-test" or "--cf-reader")return CloudTests.Main(args);
            if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,22000))throw new CloudError("Windows 11 ARM64에서 실행하세요.");
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            app.Resources=new ResourceDictionary{Source=new Uri("/DamgowaDrive.Cloud;component/CloudStyles.xaml",UriKind.Relative)};
            // Resolve the packaged typeface from the assembly root, including when
            // loaded from a separate resource dictionary or a transparent tray window.
            app.Resources["AppFont"]=new FontFamily(new Uri("pack://application:,,,/"),"./Assets/Fonts/#NanumSquare Neo");
            if(check)
            {
                SyncTests.Note("WPF");
                CloudWindow.TestPicker();
                SyncTests.Note("WebDAV");
                Task.Run(CloudLoopback.Run).GetAwaiter().GetResult();
                SyncTests.Note("playback");
                string media=CloudPlayer.TestPlayback();
                File.WriteAllText(Path.Combine(Path.GetTempPath(),"Damgowa-Cloud-UI-check.txt"),
                    "PASS WPF picker, zero / one of 13 / multiple / select all / unavailable, DPAPI reopen, embedded NanumSquare Neo, tray popup, ARM64 rclone, WebDAV Unicode, NTFS + Cloud Files + WebDAV 9 MiB seek and SHA-256"+Environment.NewLine+
                    "PASS exclusion reasons, file identity, two WebDAV uploads, original preserved, 5 minute cadence and two new cloud entries\nPASS Explorer create, edit, atomic save, offline retry, restart, deletion isolation, 412 and lost responses"+Environment.NewLine+media);
                app.Shutdown();
                return 0;
            }
            using var store=new CloudStore();
            var window=new CloudWindow(store);
            return app.Run(window);
        }
        catch(Exception ex)
        {
            var fail=UserMessage.For(ex.GetBaseException());
            if(check)File.WriteAllText(Path.Combine(Path.GetTempPath(),"Damgowa-Cloud-UI-check.txt"),"FAIL "+ex);
            else MessageBox.Show(fail,"담고와 Drive Cloud · Beta 5",MessageBoxButton.OK,MessageBoxImage.Warning);
            return 2;
        }
    }
}
public partial class CloudWindow : Window
{
    readonly CloudStore store;
    readonly Func<Account,CancellationToken,Task> connectRegistered;
    readonly Dictionary<Guid,CloudSession> sessions=[];
    readonly DispatcherTimer tick=new(){Interval=TimeSpan.FromSeconds(10)};
    readonly Forms.NotifyIcon? tray;
    Window? flyout;
    Account? chosen, draft;
    CancellationTokenSource? operation;
    bool exiting,checking;
    internal CloudWindow(CloudStore store,Func<Account,CancellationToken,Task>? testConnection=null)
    {
        this.store=store;
        connectRegistered=testConnection??((a,ct)=>Change(a,true,ct));
        InitializeComponent();
        if(testConnection==null)
        {
            Width=Math.Min(Width,SystemParameters.WorkArea.Width-18);
            Height=Math.Min(Height,SystemParameters.WorkArea.Height-18);
            tray=new Forms.NotifyIcon{Icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!),
                Text="담고와 Drive Cloud 1.0.0 · Beta 5",Visible=true};
            tray.MouseClick+=(_,e)=>Dispatcher.BeginInvoke(new Action(()=>
            {
                if(e.Button==Forms.MouseButtons.Left)ShowQuick();
                else BringBack();
            }));
            Closing+=(_,e)=>{if(!exiting){e.Cancel=true;Hide();}};
            tick.Tick+=(_,_)=>ProbeAll(false);tick.Start();
            NetworkChange.NetworkAddressChanged+=OnNetwork;
            SystemEvents.PowerModeChanged+=Power;
            Application.Current.SessionEnding+=(_,_)=>Stop(true);
        }
        Side();
        if(store.Accounts.Count==0)StartNew();else Choose(store.Accounts[0]);
    }
    void OnNetwork(object? sender,EventArgs e)=>Dispatcher.InvokeAsync(()=>ProbeAll(true));
    void Power(object sender,PowerModeChangedEventArgs e){if(e.Mode==PowerModes.Resume)OnNetwork(null,e);}
    async void ProbeAll(bool changed)
    {
        if(exiting)return;
        if(changed)foreach(var s in sessions.Values){s.Remote.Invalidate();s.Sync?.Retry();}
        if(checking||operation!=null)return;
        checking=true;
        try
        {
            foreach(var pair in sessions.ToArray())
            {
                var remote=pair.Value.Remote;
                if(!remote.Running)
                {
                    if(sessions.TryGetValue(pair.Key,out var value)&&value==pair.Value)
                    {
                        value.Dispose();sessions.Remove(pair.Key);
                        Say("rclone이 종료되었습니다. 보관함을 다시 연결하세요.");
                        Side();
                    }
                    continue;
                }
                remote.Trim();
                await Task.Run(()=>remote.Probe(changed,CancellationToken.None));
            }
            Status();
            if(!exiting&&!changed&&operation==null)
                foreach(var s in sessions.Values.ToArray())
                    if(s.Busy==0&&s.Watch is {} watch&&watch.IsDue(Environment.TickCount64))
                        CheckWatchedFolder(s,watch);
        }
        catch(Exception e){Say(UserMessage.For(e));}
        finally{checking=false;}
    }
    void Say(string message){if(!exiting)Notice.Text=message;}
    void Alert(string msg){if(!exiting)Dispatcher.InvokeAsync(()=>{Say(msg);Status();});}
    bool Confirm(string text)=>MessageBox.Show(this,text,"담고와 Drive Cloud · Beta 5",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
    void BringBack()
    {
        flyout?.Close();
        Show();
        if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
        Activate();
    }
    Button Btn(string text,Action action,string style="Action")
    {
        var b=new Button{Content=text,Style=(Style)FindResource(style),FontFamily=FontFamily,Margin=new Thickness(0,0,0,7)};
        b.Click+=(_,_)=>action();
        return b;
    }
    void Side()=>DrawSidebar(store.Accounts,sessions.Keys.ToHashSet());
    void DrawSidebar(IReadOnlyCollection<Account> profiles,HashSet<Guid> connected)
    {
        Accounts.Children.Clear();
        if(profiles.Count==0)
            Accounts.Children.Add(new TextBlock{Text="등록한 NAS가 없습니다.",Style=(Style)FindResource("Hint"),Margin=new Thickness(4,4,0,0)});
        foreach(var a in profiles)
        {
            var b=Btn("",()=>Choose(a));
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var lines=new StackPanel {Width=176,Margin=new Thickness(0,4,0,4)};
            lines.Children.Add(new TextBlock{Text=a.Label,FontWeight=FontWeights.Bold,FontSize=16,TextTrimming=TextTrimming.CharacterEllipsis});
            bool on=connected.Contains(a.Id);
            lines.Children.Add(new TextBlock{Text=(on?"●  연결됨":"○  연결 해제됨")+"   ·   폴더 "+a.Folders.Length+"개",FontSize=12,
                Margin=new Thickness(0,6,0,0),Foreground=(Brush)FindResource(on?"Teal":"Muted")});
            b.Content=lines;
            if(chosen==a){b.Background=(Brush)FindResource("Selected");b.BorderBrush=(Brush)FindResource("Teal");}
            Accounts.Children.Add(b);
        }
        All.IsEnabled=profiles.Count>0;
        All.Content=connected.Count>0?"모두 연결 해제":"모두 연결";
    }
    void StartNew()
    {
        chosen=null;draft=null;Choices.Children.Clear();Pass.Clear();User.Clear();Dav.Text="https://";Ip.Clear();
        NasName.Text=store.Accounts.Count==0?"로컬 NAS":"내 NAS "+(store.Accounts.Count+1);
        ShowOnly(AddPage);Side();
        Say("먼저 WebDAV 기본 주소를 입력하세요. 로컬 IP를 비워 두면 WebDAV만 사용합니다.");
    }
    void ShowOnly(Panel page)
    {
        PageScroll.Visibility=page==PickPage?Visibility.Collapsed:Visibility.Visible;
        foreach(var p in new Panel[]{AddPage,PickPage,Details})p.Visibility=p==page?Visibility.Visible:Visibility.Collapsed;
        page.BringIntoView();
    }
    void New(object s,RoutedEventArgs e)=>StartNew();
    void Back(object s,RoutedEventArgs e){ShowOnly(AddPage);draft=null;}
    void Choose(Account a)
    {
        Pass.Clear();draft=null; chosen=a;ShowOnly(Details);
        TitleText.Text=a.Label;
        TitleText.ToolTip=a.Label;
        Location.Text=(a.Lan==null?"WebDAV HTTPS":$"자동 선택  ·  SMB {a.Lan.Ip}  /  WebDAV")+"    "+a.Dav;
        Location.ToolTip=Location.Text;
        Side();Status();
        Say(sessions.ContainsKey(a.Id)?"탐색기 자동 업로드 설정과 전송 상태를 확인하세요.":"연결하면 같은 폴더에서 파일을 다시 열 수 있어요.");
    }
    void Status()
    {
        if(chosen is not {} a)return;
        var current=sessions.GetValueOrDefault(a.Id);
        DrawDetails(a,current?.Remote.Route,current?.Busy>0,current?.Watch,current?.Remote.LastSkipped);
    }
    void DrawDetails(Account a,string? route,bool busy,FolderWatch? watch,CloudRemote.Exclusions? excluded)
    {
        bool on=route!=null;
        ToggleButton.Content=on?"연결 해제":"연결";
        Explore.IsEnabled=Update.IsEnabled=Send.IsEnabled=PlayFile.IsEnabled=WatchButton.IsEnabled=on;
        RouteText.Text=on?$"연결됨   ·   {route}"+(busy?"   ·   작업 중":""):"연결 해제됨";
        Excluded.Visibility=excluded==null?Visibility.Collapsed:Visibility.Visible;
        Excluded.Content=$"최근 제외 {excluded?.Count}건";
        WatchTitle.Text=watch==null?"새 항목 자동 갱신":$"자동 갱신  ·  {watch.Relative}";
        WatchTitle.ToolTip=WatchTitle.Text;
        WatchButton.Content=watch==null?"폴더 지정":"갱신 끄기";
        WatchDetail.Text=watch==null?"연결 중에 선택한 폴더 한 곳만 5분마다 확인합니다.":$"5분 간격  ·  {watch.Status}";
        DrawSync(on,sessions.GetValueOrDefault(a.Id)?.Sync?.Status);
        if(Shortcuts.Tag is ValueTuple<Guid,bool> last && last==(a.Id,on))return;
        Shortcuts.Tag=(a.Id,on);
        Shortcuts.Children.Clear();
        foreach(var share in a.Folders)
        {
            var b=Btn("",()=>LaunchFolder(a,share));
            b.Margin=new Thickness(4,0,4,7);
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var row=new DockPanel{LastChildFill=true};
            var icon=new TextBlock{Text="\uE8B7",FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),FontSize=17,
                Foreground=(Brush)FindResource("Teal"),Margin=new Thickness(0,0,10,0)};
            row.Children.Add(icon);
            row.Children.Add(new TextBlock{Text=share,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center});
            b.Content=row;b.IsEnabled=on;b.ToolTip=share;
            Shortcuts.Children.Add(b);
        }
    }
    async void Work(string title,Func<CancellationToken,Task> run)
    {
        if(operation!=null||exiting)return;
        flyout?.Close();
        using var c=new CancellationTokenSource();operation=c;
        Body.IsEnabled=false;CancelWork.Visibility=Visibility.Visible;Say(title);
        try{await run(c.Token);}
        catch(Exception ex)
        {
            string msg=UserMessage.For(ex);
            Say(msg);
            if(!IsVisible && tray!=null)tray.ShowBalloonTip(3000,"담고와 Drive Cloud",msg,Forms.ToolTipIcon.Warning);
        }
        finally{operation=null;Body.IsEnabled=true;CancelWork.Visibility=Visibility.Collapsed;Side();Status();}
    }
    void CancelOperation(object s,RoutedEventArgs e)=>operation?.Cancel();
    void ListShares(object s,RoutedEventArgs e)=>Work("공유 폴더를 확인하고 있어요…",async ct=>
    {
        string label=NasName.Text.Trim(),url=Account.Url(Dav.Text),ip=Ip.Text.Trim();
        if(User.Text.Contains(':'))throw new CloudError("계정 이름에 콜론을 넣을 수 없습니다.");
        if(!Node.Valid(label)||store.Accounts.Any(x=>x.Label.Equals(label,StringComparison.OrdinalIgnoreCase)))
            throw new CloudError("사용할 수 있는 다른 보관함 이름을 입력하세요.");
        var a=new Account(Guid.NewGuid(),label,url,User.Text.Trim(),Pass.Password,null,RandomNumberGenerator.GetBytes(32),[]);
        LanBinding? lan=null;
        if(ip.Length>0)
        {
            // Pair once on a private network. The resulting identity applies only to this NAS.
            lan=await LocalNas.CheckAsync(ip,"pair",null);
            ct.ThrowIfCancellationRequested();
        }
        using var rc=await Task.Run(()=>CloudRemote.Start(a,ct),ct);
        var top=await rc.Folders(ct);
        if(top.Count==0)throw new CloudError("공유 폴더가 없습니다. 개별 폴더 대신 WebDAV 기본 주소를 확인하세요.");
        var local=new HashSet<string>(StringComparer.Ordinal);
        if(lan!=null)
        {
            using var smb=await Task.Run(()=>CloudRemote.Start(a with{Lan=lan},ct),ct);
            var shares=await smb.Folders(ct);
            if(smb.Route.StartsWith("SMB"))foreach(var sh in shares)local.Add(sh.Name);
            if(!top.Any(t=>local.Contains(t.Name)))throw new CloudError("SMB와 이름이 일치하는 공유가 없어요. 계정과 로컬 주소를 확인하거나 IP를 비우세요.");
        }
        PresentShares(a with{Lan=lan},top.Select(n=>n.Name).ToArray(),local);
    });
    async Task Change(Account a,bool connect,CancellationToken ct)
    {
        if(connect)
        {
            if(sessions.ContainsKey(a.Id))return;
            var session=await Task.Run(()=>CloudSession.Connect(a,Alert,ct),ct);
            if(exiting||ct.IsCancellationRequested){session.Dispose();ct.ThrowIfCancellationRequested();return;}
            session.Remote.ExclusionsChanged+=()=>Dispatcher.InvokeAsync(()=>
            {
                if(!exiting&&chosen?.Id==a.Id&&sessions.GetValueOrDefault(a.Id)==session)Status();
            });
            session.SyncChanged+=()=>Dispatcher.InvokeAsync(()=>
            {
                if(!exiting&&chosen?.Id==a.Id&&sessions.GetValueOrDefault(a.Id)==session)
                    DrawSync(true,session.Sync?.Status);
            });
            sessions.Add(a.Id,session);
            Say($"{a.Label} 연결됨   ·   {session.Remote.Route}   ·   탐색기에서 폴더를 열어 보세요.");
        }
        else if(sessions.TryGetValue(a.Id,out var session))
        {
            if(playing==session)throw new CloudError("미디어 재생 창을 닫은 뒤 연결을 해제하세요.");
            if(session.Busy!=0)throw new CloudError("파일 전송이나 폴더 갱신이 끝난 뒤 다시 시도하세요.");
            session.Dispose();sessions.Remove(a.Id);
            Say("연결을 해제했습니다. 이미 내려받은 파일은 PC에 남아 있습니다.");
        }
    }
    void ToggleOne(Account a)=>Work("연결 상태를 바꾸고 있어요…",ct=>Change(a,!sessions.ContainsKey(a.Id),ct));
    void Toggle(object s,RoutedEventArgs e){if(chosen!=null)ToggleOne(chosen);}
    void Batch(object? s,RoutedEventArgs? e)=>Work("보관함을 확인하고 있어요…",async ct=>
    {
        bool connect=sessions.Count==0;
        int failed=0;
        foreach(var a in store.Accounts)
        {
            ct.ThrowIfCancellationRequested();
            try{await Change(a,connect,ct);}
            catch(Exception) when(!ct.IsCancellationRequested){failed++;}
        }
        Say($"{store.Accounts.Count}개 중 {sessions.Count}개 연결됨"+(failed>0?$"   ·   {failed}개 보류. 개별 연결에서 원인을 확인하세요.":""));
    });
    void LaunchFolder(Account a,string? child=null)
    {
        try
        {
            var path=sessions[a.Id].Root;
            if(child!=null)path=Path.Combine(path,child);
            Process.Start(new ProcessStartInfo("explorer.exe"){UseShellExecute=false,ArgumentList={path}});
        }
        catch{Say("연결 상태를 확인한 다음 다시 시도하세요.");}
    }
    void Open(object s,RoutedEventArgs e){if(chosen!=null)LaunchFolder(chosen);}
    string? Folder(CloudSession session,string title)
    {
        var pick=new OpenFolderDialog{Title=title,InitialDirectory=session.Root,Multiselect=false};
        return pick.ShowDialog(this)==true?pick.FolderName:null;
    }
    void Refresh(object s,RoutedEventArgs e)=>Work("이 폴더의 새 항목을 확인합니다…",async ct=>
    {
        var session=sessions[chosen!.Id];var path=Folder(session,"새 항목을 확인할 공유 폴더 또는 하위 폴더 선택");
        if(path==null){Say("취소했습니다.");return;}
        int n=await Task.Run(()=>session.Discover(path,ct),ct);
        Say($"새 항목 {n}개를 추가했습니다. 기존 파일의 변경·삭제는 자동 반영하지 않습니다.");
    });
    void Remove(object s,RoutedEventArgs e)
    {
        if(chosen is not {} a)return;
        if(sessions.ContainsKey(a.Id)){Say("먼저 연결을 해제하세요.");return;}
        if(!Confirm("등록과 저장 계정, 전송 대기 기록을 지울까요? PC에만 있는 파일을 먼저 백업하세요.\n\n 온라인 전용 항목은 사라질 수 있고 내려받은 사본은 남을 수 있습니다. NAS 원본은 삭제되지 않습니다."))return;
        Work("등록을 해제합니다…",ct=>
        {
            string path=CloudStore.PathFor(a);
            if(Directory.Exists(path)&&Cf.Owns(path,a.Id))Cf.Unregister(path,a.Id);
            store.Save(store.Accounts.Where(x=>x.Id!=a.Id).ToList());
            ExplorerSync.Forget(a);
            if(store.Accounts.Count>0)Choose(store.Accounts[0]);else StartNew();
            Say("등록을 해제했습니다. PC에 남은 사본은 직접 확인하세요.");
            return Task.CompletedTask;
        });
    }
    void ShowQuick()
    {
        if(flyout!=null){flyout.Close();return;}
        var panel=new StackPanel();
        var w=new Window{WindowStyle=WindowStyle.None,ShowInTaskbar=false,Topmost=true,ResizeMode=ResizeMode.NoResize,
            Width=338,SizeToContent=SizeToContent.Height,FontFamily=FontFamily,Background=(Brush)FindResource("Panel"),
            AllowsTransparency=true,Content=new Border{Child=panel,Background=(Brush)FindResource("Panel"),
            BorderBrush=(Brush)FindResource("Edge"),BorderThickness=new Thickness(1),Padding=new Thickness(14),CornerRadius=new CornerRadius(15)}};
        w.Background=Brushes.Transparent;
        w.UseLayoutRounding=true;
        TextOptions.SetTextFormattingMode(w,TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(w,TextRenderingMode.Grayscale);
        TextOptions.SetTextHintingMode(w,TextHintingMode.Fixed);
        flyout=w;
        var title=new DockPanel{Margin=new Thickness(2,0,0,8)};
        var manage=Btn("앱 열기",BringBack,"SmallAction");DockPanel.SetDock(manage,Dock.Right);title.Children.Add(manage);
        title.Children.Add(new TextBlock{Text="담고와 Drive Cloud",Foreground=(Brush)FindResource("Ink"),FontSize=18,FontWeight=FontWeights.Bold,VerticalAlignment=VerticalAlignment.Center});
        panel.Children.Add(title);
        var rows=new StackPanel();
        foreach(var a in store.Accounts)
        {
            var current=sessions.GetValueOrDefault(a.Id);
            var btn=Btn(a.Label+(current==null?"   ·   연결":"   ·   연결 해제"),()=>{w.Close();ToggleOne(a);});
            btn.IsEnabled=operation==null;
            btn.Content=new TextBlock{Text=(string)btn.Content,MaxWidth=256,TextTrimming=TextTrimming.CharacterEllipsis};
            rows.Children.Add(btn);
            if(current==null)continue;
            foreach(string share in a.Folders)
            {
                var go=Btn(share,()=>{w.Close();LaunchFolder(a,share);},"SmallAction");
                go.Content=new TextBlock{Text="↗   "+share,Foreground=(Brush)FindResource("Teal"),MaxWidth=252,TextTrimming=TextTrimming.CharacterEllipsis};
                go.HorizontalContentAlignment=HorizontalAlignment.Left;
                rows.Children.Add(go);
            }
        }
        panel.Children.Add(new ScrollViewer{MaxHeight=260,Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var batch=Btn(store.Accounts.Count==0?"첫 보관함 추가":(string)All.Content,()=>{w.Close();if(store.Accounts.Count==0)BringBack();else Batch(null,null);},"Primary");
        batch.IsEnabled=operation==null;panel.Children.Add(batch);
        w.Loaded+=(_,_)=>{
            var area=Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
            var dpi=VisualTreeHelper.GetDpi(w);
            w.Left=area.Right/dpi.DpiScaleX-w.ActualWidth-12;w.Top=area.Bottom/dpi.DpiScaleY-w.ActualHeight-10;
            w.Activate();
        };
        w.Deactivated+=(_,_)=>{if(w.IsVisible && !w.IsActive && flyout==w)Dispatcher.InvokeAsync(()=>{if(flyout==w&&!w.IsActive)w.Close();});};
        w.Closed+=(_,_)=>flyout=null;
        w.Show();
    }
    void Stop(bool force)
    {
        if(exiting)return;
        if(!force&&(operation!=null||sessions.Values.Any(s=>s.Busy>0))){Say("진행 중인 작업을 마치거나 취소한 뒤 종료하세요.");return;}
        exiting=true;tick.Stop();flyout?.Close();player?.Close();operation?.Cancel();
        NetworkChange.NetworkAddressChanged-=OnNetwork;SystemEvents.PowerModeChanged-=Power;
        foreach(var session in sessions.Values){try{session.Dispose();}catch{}}
        sessions.Clear();tray?.Dispose();
        Application.Current.Shutdown();
    }
    void Quit(object s,RoutedEventArgs e)=>Stop(false);
    void Force(object s,RoutedEventArgs e)
    {
        if(Confirm("진행 중인 파일 읽기와 업로드가 중단됩니다. 베타 앱만 강제로 종료할까요?"))
        {tray?.Dispose();Environment.Exit(0);}
    }
    void Help(object s,RoutedEventArgs e)=>MessageBox.Show(this,
        "① NAS의 HTTPS WebDAV 기본 주소와 계정을 입력하세요.\n② 로컬 네트워크에서 NAS의 IP를 함께 등록하면 같은 이름의 SMB 공유를 우선합니다.\n③ ‘파일 업로드’로 PC 파일을 새 이름으로 올리거나 ‘미디어 재생’으로 영상과 음악을 감상하세요.\n④ ‘목록 새로고침’은 고른 폴더에 새로 생긴 항목만 추가합니다. ‘폴더 지정’은 연결 중 5분 간격으로 이를 반복합니다. 하위 폴더 안은 확인하지 않습니다.\n\n⑤ 자동 업로드를 켜면 등록한 공유 안의 기존 NAS 폴더에 파일을 추가하거나 저장할 때 HTTPS WebDAV로 전송합니다. 연결이 끊기면 다시 연결할 때 재시도합니다.\n⑥ 양쪽이 달라지면 NAS 원본을 보존하고 PC 사본을 별도로 올립니다. 파일 삭제와 폴더 생성은 전파하지 않습니다. 받은 파일은 PC에 남습니다.\n\n보관함 위치\n"+Path.Combine(CloudStore.Base,"Folders"),
        "연결 가이드 · ARM64",MessageBoxButton.OK,MessageBoxImage.Information);
}
