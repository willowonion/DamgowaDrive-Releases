using Microsoft.Win32;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace Drive.Cloud;

public partial class CloudWindow
{
    CloudSession? playing;
    CloudPlayer? player;
    void PlayMedia(object sender,RoutedEventArgs e)=>Work("재생할 영상이나 음악을 선택하세요.",async ct=>
    {
        var session=sessions[chosen!.Id];
        var pick=new OpenFileDialog{Title="보관함에서 재생할 파일 선택",InitialDirectory=session.Root,
            Filter=CloudPlayer.Filter,CheckFileExists=true,Multiselect=false,AddToRecent=false};
        if(pick.ShowDialog(this)!=true){Say("취소했습니다.");return;}
        string file=Path.GetFullPath(pick.FileName);
        Say("보관함에서 파일을 확인하고 있어요…");
        await Task.Run(()=>
        {
            var dir=session.RelativeDirectory(Path.GetDirectoryName(file)!);
            string name=Path.GetFileName(file);
            if(!CloudPlayer.Supports(name)||!Node.Valid(name)||new FileInfo(file).LinkTarget!=null||
                !Cf.MatchesEntry(file,Node.Child(dir,name),session.Account.Key,false))
                throw new CloudError("연결된 공유 폴더에서 지원하는 영상이나 음악 파일을 선택하세요.");
        },ct);
        ct.ThrowIfCancellationRequested();
        if(exiting)return;
        player?.Close();
        var viewer=new CloudPlayer(file,session);
        viewer.Closed+=(_,_)=>{if(player==viewer){playing=null;player=null;}};
        viewer.Show();
        player=viewer;playing=session;
        Say("미디어 재생 창을 열었습니다. Windows가 파일 전체를 PC에 저장할 수 있습니다.");
    });
}

public partial class CloudPlayer : Window
{
    static readonly string[] Extensions=[".mp4",".m4v",".mov",".mkv",".avi",".wmv",".mp3",".m4a",".wav",".wma",".flac",".aac"];
    internal static string Filter=>"영상 및 음악|"+string.Join(';',Extensions.Select(x=>"*"+x));
    internal static bool Supports(string file)=>Extensions.Contains(Path.GetExtension(file),StringComparer.OrdinalIgnoreCase);
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(350)};
    bool updating,paused,ended;
    internal static string Clock(TimeSpan t)=>$"{(int)t.TotalHours:D2}:{t.Minutes:D2}:{t.Seconds:D2}";
    readonly string file;
    readonly CloudSession? session;
    internal CloudPlayer(string file,CloudSession? session=null)
    {
        InitializeComponent();
        this.file=file;this.session=session;
        FileTitle.Text=Path.GetFileName(file);
        FileTitle.ToolTip=FileTitle.Text;
        timer.Tick+=(_,_)=>PositionChanged();
        Seek.ValueChanged+=(_,_)=>{
            if(updating||!Seek.IsEnabled||!Play.IsEnabled)return;
            Media.Position=TimeSpan.FromSeconds(Seek.Value);
            ended=false;
        };
        var loading=new DispatcherTimer{Interval=TimeSpan.FromSeconds(10)};
        loading.Tick+=(_,_)=>
        {
            loading.Stop();
            if(!Play.IsEnabled&&IsVisible)
            {
                Overlay.Text="불러오는 중입니다. 시간이 걸리면 Windows 기본 앱에서 열어 보세요.";
                External.Visibility=Visibility.Visible;
            }
        };
        Media.MediaOpened+=(_,_)=>
        {
            loading.Stop();External.Visibility=Visibility.Collapsed;
            Overlay.Text=Media.NaturalVideoWidth==0?"음악 재생":"";
            Seek.IsEnabled=Media.NaturalDuration.HasTimeSpan&&Media.NaturalDuration.TimeSpan.TotalSeconds>0;
            if(Seek.IsEnabled)Seek.Maximum=Media.NaturalDuration.TimeSpan.TotalSeconds;
            Play.IsEnabled=true;Play.Content="일시 정지";
            timer.Start();PositionChanged();
        };
        Media.MediaEnded+=(_,_)=>
        {
            timer.Stop();PositionChanged();
            ended=paused=true;Play.Content="다시 재생";
        };
        Media.MediaFailed+=(_,e)=>{loading.Stop();Failure(e.ErrorException);};
        Loaded+=(_,_)=>
        {
            loading.Start();
            try{Media.Source=new Uri(new Uri(file,UriKind.Absolute).AbsoluteUri);Media.Play();}
            catch(Exception ex){loading.Stop();Failure(ex);}
        };
        Closed+=(_,_)=>{loading.Stop();timer.Stop();Media.Close();};
        PreviewKeyDown+=(_,e)=>
        {
            if(e.Key==Key.Escape){Close();e.Handled=true;}
            else if(e.Key==Key.Space&&!e.IsRepeat&&Play.IsEnabled){Toggle();e.Handled=true;}
        };
    }
    void Failure(Exception? error)
    {
        timer.Stop();Play.IsEnabled=Seek.IsEnabled=false;
        Overlay.Text="앱에서 재생할 수 없습니다.\nNAS 연결과 Windows의 미디어 기능 및 코덱을 확인하세요.";
        External.Visibility=Visibility.Visible;
        Elapsed.Text=error==null?"재생 실패":$"오류 0x{error.HResult:X8}";
    }
    async void OpenDefault(object sender,RoutedEventArgs e)
    {
        if(session==null)return;
        External.IsEnabled=false;
        try
        {
            bool valid=await Task.Run(()=>
            {
                string dir=session.RelativeDirectory(Path.GetDirectoryName(file)!);
                return Supports(file)&&new FileInfo(file).LinkTarget==null&&
                    Cf.MatchesEntry(file,Node.Child(dir,Path.GetFileName(file)),session.Account.Key,false);
            });
            if(!IsVisible)return;
            if(!valid)throw new InvalidDataException();
            Process.Start(new ProcessStartInfo(file){UseShellExecute=true,Verb="open"})?.Dispose();
            Close();
        }
        catch
        {
            External.IsEnabled=true;
            Overlay.Text="기본 앱을 열 수 없습니다. 파일 위치와 연결 프로그램을 확인하세요.";
        }
    }
    void PositionChanged()
    {
        if(Seek.IsMouseCaptureWithin)return;
        var pos=Media.Position;
        updating=true;
        try{if(Seek.IsEnabled)Seek.Value=pos.TotalSeconds;}
        finally{updating=false;}
        Elapsed.Text=Clock(pos)+(Seek.IsEnabled?"  /  "+Clock(Media.NaturalDuration.TimeSpan):"");
    }
    void PlayClick(object s,RoutedEventArgs e)=>Toggle();
    void Toggle()
    {
        if(paused)
        {
            if(ended)Media.Position=TimeSpan.Zero;
            Media.Play();timer.Start();Play.Content="일시 정지";
            ended=false;
        }
        else {Media.Pause();timer.Stop();Play.Content="재생";}
        paused=!paused;
    }
}
