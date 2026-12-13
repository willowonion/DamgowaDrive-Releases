using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Drive.Cloud;

public partial class CloudWindow
{
    // Only --app-test uses this isolated account vault and a synthetic connect
    // callback. All selection events and the encrypted Save are the live UI path.
    internal static void TestPicker()
    {
        string temp=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Damgowa-Picker-Test-"+Guid.NewGuid().ToString("N"));
        int requests=0;
        Account? sent=null;
        try
        {
            using(var vault=new CloudStore(temp))
            {
                var w=new CloudWindow(vault,(a,_)=>{requests++;sent=a;return Task.CompletedTask;});
                w.Show();w.UpdateLayout();
                if(w.AddPage.ActualWidth<120||w.Dav.ActualWidth<80||w.FindResource("DriveLogo")==null)
                    throw new InvalidDataException("start page");
                w.RenderReview("Setup");
                w.CheckPicker();
                if(requests!=1||sent==null||!sent.Folders.SequenceEqual(["Backup"])||sent.Lan?.Share!="Backup"||
                    w.Shortcuts.Children.Count!=1||w.Details.Visibility!=Visibility.Visible)
                    throw new InvalidDataException("single folder save: "+w.Notice.Text);
                w.StartNew();
                var second=TestAccount(false);
                w.PresentShares(second,["Documents","가족 사진","Videos"],new(StringComparer.Ordinal));
                w.UpdateLayout();
                Click(w.CheckNone);
                Toggle(w.BoxAt(0));
                Toggle(w.BoxAt(1));
                Click(w.SaveSelection);
                w.UpdateLayout();
                if(requests!=2||sent.Lan!=null||!sent.Folders.SequenceEqual(["Documents","가족 사진"])||
                    w.Shortcuts.Children.Count!=2||w.Details.ActualWidth<120)
                    throw new InvalidDataException("WebDAV multi-save: "+w.Notice.Text);
                w.ShowQuick();
                if(w.flyout==null||w.flyout.ActualWidth<200)throw new InvalidDataException("tray popup");
                w.flyout.Close();
                w.CheckActions();
                w.Hide();
            }
            using var reopened=new CloudStore(temp);
            if(reopened.Accounts.Count!=2||!reopened.Accounts[0].Folders.SequenceEqual(["Backup"])||
                !reopened.Accounts[1].Folders.SequenceEqual(["Documents","가족 사진"]))
                throw new InvalidDataException("encrypted settings did not round-trip");
        }
        finally
        {
            if(Directory.Exists(temp))
            {
                foreach(var file in new[]{"instance.lock","accounts.dpapi","accounts.dpapi.tmp"})File.Delete(Path.Combine(temp,file));
                Directory.Delete(temp);
            }
        }
    }
    static Account TestAccount(bool lan)=>new(Guid.NewGuid(),lan?"로컬 NAS":"테스트 NAS","https://nas.example.com/","test","",
        lan?new LanBinding("192.168.0.10",Guid.NewGuid(),"020000000001","pair"):null,RandomNumberGenerator.GetBytes(32),[]);
    CheckBox BoxAt(int i)=>(CheckBox)Choices.Children[i];
    static void Toggle(CheckBox box)
    {
        if(!box.IsVisible||!box.IsEnabled||box.ActualHeight<20)
            throw new InvalidDataException("folder row is not interactive: "+box.Content);
        ((IToggleProvider)new CheckBoxAutomationPeer(box)).Toggle();
    }
    static void Click(Button b)
    {
        if(!b.IsEnabled)throw new InvalidDataException("unexpected disabled button: "+b.Name);
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    static void FontCheck(FontFamily font,FontWeight weight)
    {
        string variant=weight==FontWeights.ExtraBold?"dEb":weight==FontWeights.Bold?"cBd":"bRg";
        var face=new Typeface(font,FontStyles.Normal,weight,FontStretches.Normal);
        if(!face.TryGetGlyphTypeface(out var glyph) ||
           !glyph.FontUri.ToString().Contains($"NanumSquareNeo-{variant}.ttf",StringComparison.OrdinalIgnoreCase) ||
           !glyph.CharacterToGlyphMap.ContainsKey('한')||!glyph.CharacterToGlyphMap.ContainsKey('B'))
            throw new InvalidDataException("NanumSquare Neo ("+variant+") was not resolved: "+font.Source+" "+glyph?.FontUri);
    }
    void CheckPickerLayout()
    {
        UpdateLayout();
        var top=SaveSelection.TranslatePoint(new Point(),PickPage);
        var bottom=top.Y+SaveSelection.ActualHeight;
        if(!SaveSelection.IsVisible||SaveSelection.ActualHeight<38||bottom>PickPage.ActualHeight+1||
            top.X+SaveSelection.ActualWidth>PickPage.ActualWidth+1||PickerScroll.ActualHeight<36||
            PickerScroll.TranslatePoint(new Point(),PickPage).Y+PickerScroll.ActualHeight>top.Y)
            throw new InvalidDataException($"folder picker bounds at {Width} x {Height}: button bottom {bottom}, available {PickPage.ActualHeight}, list {PickerScroll.ActualHeight}");
    }
    void CheckPicker()
    {
        FontCheck(FontFamily,FontWeights.Regular);
        FontCheck(Dav.FontFamily,Dav.FontWeight);
        FontCheck(SaveSelection.FontFamily,SaveSelection.FontWeight);
        FontCheck(FontFamily,FontWeights.Bold);
        if(TextOptions.GetTextFormattingMode(this)!=TextFormattingMode.Ideal||
            TextOptions.GetTextRenderingMode(this)!=TextRenderingMode.ClearType)
            throw new InvalidDataException("text rendering settings");
        string[] names=["Archive","Backup","Camera","Documents","Downloads","Music","Photos","Projects","Scans","Videos","가족 사진","문서","테스트"];
        var all=new HashSet<string>(names,StringComparer.Ordinal);
        Account sample=TestAccount(true);
        PresentShares(sample,names,all);
        // The initially collapsed ScrollViewer needs a layout pass to attach
        // its content to the visual tree, just as before a real user click.
        UpdateLayout();
        Click(CheckNone);
        if(SaveSelection.IsEnabled||SelectedFolders().Length!=0)throw new InvalidDataException("empty selection");
        Click(CheckEvery);
        if(!SelectedFolders().SequenceEqual(names))throw new InvalidDataException("select all");
        all.Remove("Videos");
        PresentShares(sample,names,all);
        UpdateLayout();
        Click(CheckNone);Click(CheckEvery);
        if(BoxAt(9).IsEnabled||SelectedFolders().Length!=12||SelectedFolders().Contains("Videos"))
            throw new InvalidDataException("unavailable selection");
        all.Add("Videos");
        Body.IsEnabled=false;
        PresentShares(sample,names,all);
        Body.IsEnabled=true;
        UpdateLayout();
        Click(CheckNone);
        var box=BoxAt(1);
        FontCheck(box.FontFamily,box.FontWeight);
        Toggle(box);
        if(!PickCount.Text.Contains("13개 중 1개")||!SaveSelection.IsEnabled||Notice.Text.Contains("하나 이상"))
            throw new InvalidDataException("selection feedback");
        Body.IsEnabled=false;
        if(box.IsEnabled)
            throw new InvalidDataException($"disabled parent did not reach row: {Choices.IsEnabled} / {PickerScroll.IsEnabled}");
        if(!SelectedFolders().SequenceEqual(["Backup"]))
            throw new InvalidDataException("selection under busy state: "+string.Join(", ",SelectedFolders()));
        Body.IsEnabled=true;
        var originalSize=new Size(Width,Height);
        Width=MinWidth;
        Height=MinHeight;
        CheckPickerLayout();
        Width=originalSize.Width;
        Height=originalSize.Height;
        CheckPickerLayout();
        RenderReview("Picker");
        Click(SaveSelection);
        UpdateLayout();
    }
    void CheckActions()
    {
        var profile=TestAccount(true) with{Folders=["Backup","Documents","Media","가족 사진","Video"]};
        Choose(profile);
        if(PlayFile.IsEnabled||Send.IsEnabled||WatchButton.IsEnabled||Excluded.IsVisible)
            throw new InvalidDataException("offline actions");
        DrawSidebar([profile],[profile.Id]);
        DrawDetails(profile,"SMB · 로컬 네트워크",false,null,new CloudRemote.Exclusions(1,"desktop.ini"));
        DrawSync(true,"변경 사항 확인 완료  ·  삭제는 반영하지 않습니다.");
        if(!SyncButton.IsEnabled||(string)SyncButton.Content!="끄기")throw new InvalidDataException("sync control");
        Say("탐색기에서 파일을 추가하거나 저장하면 NAS로 자동 전송합니다.");
        UpdateLayout();
        if(!PlayFile.IsEnabled||!Send.IsEnabled||!WatchButton.IsEnabled||!Excluded.IsVisible||
            Shortcuts.Children.Count!=5||Shortcuts.ActualHeight<100)
            throw new InvalidDataException("connected media, upload, diagnostics or refresh controls");
        FontCheck(TitleText.FontFamily,TitleText.FontWeight);
        FontCheck(Location.FontFamily,Location.FontWeight);
        FontCheck(Send.FontFamily,Send.FontWeight);
        if(TitleText.FontWeight!=FontWeights.ExtraBold||Send.FontWeight!=FontWeights.Bold)
            throw new InvalidDataException("font hierarchy");
        RenderReview("Actions");
        var watch=new FolderWatch("Media","Media");
        DrawDetails(profile,"WebDAV · HTTPS",false,watch,null);
        if(Excluded.Visibility!=Visibility.Collapsed||!WatchTitle.Text.Contains("Media")||
            (string)WatchButton.Content!="갱신 끄기")throw new InvalidDataException("folder watch presentation");
        watch.Cancel();
    }
    void RenderReview(string prefix)
    {
        if(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DG_PICKER_RENDER")))
        {
            var path=Environment.GetEnvironmentVariable("DG_PICKER_RENDER")!;
            Directory.CreateDirectory(path);
            // Entirely synthetic data from this method, never a signed-in account or a desktop capture.
            foreach(var scale in new[]{1.0,1.5,2.0})
            {
                var surface=(FrameworkElement)Content;
                int width=(int)Math.Ceiling(surface.ActualWidth*scale),height=(int)Math.Ceiling(surface.ActualHeight*scale);
                var bmp=new RenderTargetBitmap(width,height,96*scale,96*scale,PixelFormats.Pbgra32);
                bmp.Render(surface);
                var png=new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bmp));
                using var file=File.Create(Path.Combine(path,prefix+"-"+(int)(scale*100)+".png"));
                png.Save(file);
            }
        }
    }
}
