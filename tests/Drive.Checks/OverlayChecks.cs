using Drive.Core;
using System.Text.Json;

internal static class OverlayChecks
{
    private sealed record Entry(string Name,bool Picked,bool Live,bool Busy = false);
    public static async Task Run(Settings config,Action<bool,string> check)
    {
        var old=JsonSerializer.Deserialize<Settings>("""{"Profiles":[],"Appearance":"Dark"}""")!;
        check(!old.StartInTray && old.Appearance=="Dark","older profiles retain normal window startup");
        var updated=JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(config with { StartInTray=true }))!;
        check(updated.StartInTray && updated.Expand().SequenceEqual(config.Expand()),"tray startup preserves both NAS modes and all target identities");

        var backup=new Entry("Backup",true,false);
        var drama=new Entry("Drama",false,false);
        var media=new Entry("Media",true,false);
        var video=new Entry("Video",false,true);
        var busy=new Entry("Photo",true,false,true);
        Entry[] list=[backup,drama,media,video,busy,media];
        static Entry[] Select(Entry[] source,bool picked) =>
            OverlaySelection.Targets(source,picked,x=>x.Picked,x=>!x.Live && !x.Busy);
        check(Select(list,true).SequenceEqual([backup,media]),"overlay sends only checked available folders");
        check(Select(list,false).SequenceEqual([backup,drama,media]),"overlay all skips online and busy connections");
        check(Select([busy,drama],true).Length==0,"unavailable checked folder cannot trigger connect-all");
        check(Select([],false).Length==0,"empty overlay never initiates login");
        check(OverlaySelection.SameTargets<Entry>([backup,media],[backup,media]),"unchanged confirmation allows original targets");
        check(!OverlaySelection.SameTargets<Entry>([media],[media with {}]),"replaced profile cannot use stale confirmation");
        check(!OverlaySelection.SameTargets<Entry>([backup],[backup,drama]),"no extra share joins an open switch prompt");

        var prompt=new OverlayConfirmation();
        var pending=prompt.Begin();
        check(prompt.Pending && !pending.IsCompleted,"disconnect waits for explicit confirmation");
        check(!await prompt.Begin() && !pending.IsCompleted,"second request cannot replace the displayed prompt");
        prompt.Finish(false,false);
        check(!await pending && !prompt.Pending,"clicking outside cancels disconnect");
        pending=prompt.Begin();
        prompt.Finish(true,false);
        check(!await pending,"late click cannot approve a hidden prompt");
        pending=prompt.Begin();
        prompt.Finish(false,true);
        check(!await pending,"escape cancels SMB switch");
        pending=prompt.Begin();
        prompt.Finish(true,true);
        prompt.Finish(false,false);
        check(await pending && !prompt.Pending,"visible acceptance resolves exactly once");

        int width=TrayPlacement.Width;
        check((width-TrayPlacement.Gutter*2)*1.5==477,"150 percent visible panel width matches the reference");
        check(TrayPlacement.Height(0,0)==136 && TrayPlacement.Height(1,0)==136,"empty and single-drive surfaces stay compact");
        check(TrayPlacement.Height(5,0)==336 && TrayPlacement.Height(5,0)<TrayPlacement.Height(6,0),"five drives fit without scrolling");
        check(TrayPlacement.Height(1,1)==168,"SMB return button gets its own row");
        check(TrayPlacement.Height(30,12)==TrayPlacement.MaxHeight,"long list remains bounded");
        check(TrayPlacement.Edge(0,0,0,70)==TrayEdge.Bottom && TrayPlacement.Edge(0,0,0,0)==TrayEdge.Bottom,"bottom taskbar and auto-hide");
        check(TrayPlacement.Edge(0,40,0,0)==TrayEdge.Top,"detect top taskbar");
        check(TrayPlacement.Edge(65,0,0,0)==TrayEdge.Left,"detect left taskbar");
        check(TrayPlacement.Edge(0,0,80,0)==TrayEdge.Right,"detect right taskbar");
        check(TrayPlacement.Anchor(-1920,0,1920,1040,504,504,TrayEdge.Bottom)==(-504,536),"150 percent overlay on monitor with negative origin");
        check(TrayPlacement.Anchor(0,48,1280,672,336,136,TrayEdge.Top)==(944,48),"top bar anchors at right");
        check(TrayPlacement.Anchor(0,0,1900,1080,336,136,TrayEdge.Right)==(1564,944),"right bar anchors above tray corner");
        check(TrayPlacement.Anchor(65,0,1855,1080,336,136,TrayEdge.Left)==(65,944),"left bar anchors above tray corner");
        foreach (double scale in new[]{1,1.25,1.5,1.75,2,2.5})
        {
            bool fits=true;
            foreach (var side in Enum.GetValues<TrayEdge>())
            foreach (int count in new[]{0,1,2,5,6,20})
            {
                int w=Math.Min(1280,(int)Math.Round(width*scale));
                int h=Math.Min(680,(int)Math.Round(TrayPlacement.Height(count,0)*scale));
                var pos=TrayPlacement.Anchor(1920,-480,1280,680,w,h,side);
                fits &= pos.X>=1920 && pos.Y>=-480 && pos.X+w<=3200 && pos.Y+h<=200;
            }
            check(fits,$"all edges stay within mixed-DPI work area at {scale*100:0} percent");
        }
    }
}
