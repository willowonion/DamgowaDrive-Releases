using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Drive.Cloud;

public partial class CloudWindow
{
    void DrawSync(bool connected,string? status)
    {
        SyncButton.IsEnabled=connected;
        SyncButton.Content=status==null?"켜기":"끄기";
        SyncTitle.Text="탐색기 자동 업로드"+(status==null?"":"  ·  켜짐");
        SyncDetail.Text=connected?(status??"등록한 공유 폴더에 추가하거나 수정한 파일을 NAS로 보냅니다."):"연결하면 설정과 전송 상태를 확인할 수 있어요.";
        SyncDetail.ToolTip=SyncDetail.Text;
    }
    void ToggleSync(object sender,RoutedEventArgs e)
    {
        if(chosen==null||!sessions.TryGetValue(chosen.Id,out var session))return;
        if(session.Sync==null)
        {
            if(!Confirm($"‘{chosen.Label}’의 모든 등록 공유에 자동 업로드를 켤까요?\n\n기존 NAS 폴더에 있는 PC 전용 파일도 포함합니다. 새 파일과 변경한 문서를 HTTPS WebDAV로 보내며 같은 파일의 이전 버전은 교체됩니다. NAS 원본이 달라졌거나 확인할 수 없으면 별도 사본으로 보관합니다.\n\n삭제 및 새 폴더 생성은 반영하지 않습니다. 설정은 다음 연결에도 유지됩니다."))return;
            try{session.EnableSync();Say("자동 업로드를 켰습니다. 공유 폴더의 전송 상태를 확인하세요.");}
            catch(Exception ex){Say(UserMessage.For(ex));}
        }
        else
        {
            if(session.Sync.Sending){Say("진행 중인 업로드가 끝난 뒤 다시 시도하세요.");return;}
            if(!Confirm("자동 업로드를 멈출까요? 대기 중인 변경은 다시 켤 때 확인합니다. 이미 쓰기가 가능한 PC 파일은 편집할 수 있습니다."))return;
            try{session.DisableSync();Say("자동 업로드를 껐습니다. PC 변경은 다시 켜기 전까지 전송되지 않습니다.");}
            catch(Exception ex){Say(UserMessage.For(ex));}
        }
        Status();
    }

    void ShowExcluded(object sender,RoutedEventArgs e)
    {
        if(chosen==null||sessions.GetValueOrDefault(chosen.Id)?.Remote.LastSkipped is not {} items)return;
        var box=new DockPanel{Margin=new Thickness(22)};
        var header=new TextBlock{Text=$"최근 제외한 항목 {items.Count}개",FontWeight=FontWeights.Bold,FontSize=19,Margin=new Thickness(0,0,0,10)};
        var hint=new TextBlock{Text="마지막으로 제외 항목이 있었던 폴더의 기록입니다. NAS 원본은 그대로 있습니다.",
            Style=(Style)FindResource("Hint"),Margin=new Thickness(0,0,0,15)};
        DockPanel.SetDock(header,Dock.Top);DockPanel.SetDock(hint,Dock.Top);
        box.Children.Add(header);box.Children.Add(hint);
        var dialog=new Window{Title="담고와 Drive Cloud · 제외 내역",Width=545,Height=350,MinWidth=380,MinHeight=250,Owner=this,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Brushes.White,Content=box,
            FontFamily=FontFamily,Foreground=Foreground,FontSize=14,ShowInTaskbar=false,UseLayoutRounding=true};
        var close=Btn("닫기",dialog.Close,"Primary");
        close.HorizontalAlignment=HorizontalAlignment.Right;
        close.Margin=new Thickness(0,12,0,0);close.IsCancel=true;
        DockPanel.SetDock(close,Dock.Bottom);box.Children.Add(close);
        box.Children.Add(new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            Content=new TextBlock{Text=items.Details,TextWrapping=TextWrapping.Wrap,LineHeight=23}});
        dialog.ShowDialog();
    }

    async void CheckWatchedFolder(CloudSession session,FolderWatch watch)
    {
        await watch.Check(session.Discover);
        if(!exiting&&chosen==session.Account&&session.Watch==watch)Status();
    }

    void SetWatch(object sender,RoutedEventArgs e)
    {
        if(chosen==null||!sessions.TryGetValue(chosen.Id,out var session))return;
        if(session.Watch is {} previous)
        {
            previous.Cancel();session.Watch=null;Status();
            Say("자동 갱신을 껐습니다. 추가된 파일은 그대로 유지됩니다.");
            return;
        }
        Work("자동으로 확인할 폴더를 선택하세요.",async ct=>
        {
            var path=Folder(session,"5분마다 새 항목을 확인할 폴더 한 곳 선택");
            if(path==null){Say("취소했습니다.");return;}
            var relative=await Task.Run(()=>session.RelativeDirectory(path),ct);
            if(!Confirm($"‘{relative}’ 바로 아래에 추가된 항목을 지금부터 5분마다 확인할까요?\n\n목록만 갱신합니다. 하위 폴더 안의 변경, 파일 수정과 삭제는 반영하지 않습니다. 연결을 해제하면 꺼집니다."))
            {Say("취소했습니다.");return;}
            var watch=new FolderWatch(path,relative);
            Say("새 항목을 확인하고 있어요…");
            using var cancellation=ct.Register(watch.Cancel);
            await watch.Check(session.Discover);
            ct.ThrowIfCancellationRequested();
            session.Watch=watch;
            Say($"자동 갱신을 켰습니다.  ·  {watch.Status}");
        });
    }

    void Upload(object sender,RoutedEventArgs e)=>Work("NAS에 올릴 PC 파일을 선택하세요.",async ct=>
    {
        var session=sessions[chosen!.Id];
        var dialog=new OpenFileDialog{Title="NAS에 올릴 PC 파일 선택",CheckFileExists=true,Multiselect=true};
        if(dialog.ShowDialog(this)!=true){Say("취소했습니다.");return;}
        string[] files=dialog.FileNames;
        var path=Folder(session,"파일을 올릴 공유 폴더 또는 하위 폴더 선택");
        if(path==null){Say("취소했습니다.");return;}
        string parent=await Task.Run(()=>session.RelativeDirectory(path),ct);
        string sample=string.Join("\n",files.Take(4).Select(f=>"•  "+CloudRemote.DisplayName(Path.GetFileName(f))));
        if(files.Length>4)sample+=$"\n외 {files.Length-4}개";
        if(!Confirm($"{session.Account.Label} / {parent}에 파일 {files.Length}개를 올릴까요?\n\n{sample}\n\nHTTPS WebDAV로 전송합니다. 각 파일명에 (Drive 식별번호)를 붙여 새 사본을 만듭니다. 취소하면 일부 파일이 NAS에 남을 수 있습니다."))
        {Say("취소했습니다.");return;}
        int done=0;string last="";
        foreach(string file in files)
        {
            int index=done+1;
            string label=CloudRemote.DisplayName(Path.GetFileName(file));
            if(label.Length>44)label=label[..40]+"…";
            string prefix=$"업로드 {index}/{files.Length}  ·  {label}";
            Say(prefix+"  ·  0%");
            try
            {
                ct.ThrowIfCancellationRequested();
                void Report(int percent)=>Dispatcher.InvokeAsync(()=>
                {
                    if(operation?.Token==ct&&!ct.IsCancellationRequested&&done<index)
                        Say(prefix+(percent==100?"  ·  NAS 응답 대기 중":$"  ·  {percent}%"));
                });
                last=await Task.Run(()=>session.UploadNew(path,file,Report,ct),ct);
                done++;
            }
            catch(Exception ex)
            {
                string why=ct.IsCancellationRequested?"업로드를 취소했습니다.":UserMessage.For(ex);
                throw new CloudError($"{why} 완료 {done}/{files.Length}개. ‘{label}’의 일부가 NAS에 남을 수 있습니다. 목록을 새로고침하세요.");
            }
        }
        string message=files.Length==1?$"업로드 완료  ·  {last}":$"파일 {done}개 업로드 완료";
        try{await Task.Run(()=>session.Discover(path,ct),ct);}
        catch{Say(message+"  ·  ‘목록 새로고침’으로 다시 확인하세요.");return;}
        Say(message);
    });
}
