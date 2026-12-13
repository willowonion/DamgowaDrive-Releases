using Drive.Core;
using System.Diagnostics;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;

internal static class TrayChecks
{
    public static void Run(Action<bool,string> check)
    {
        check(TrayClick.Decide(true,true,false,false)==TrayCommand.Open,
            "left click opens hidden overlay without a click-count requirement");
        check(TrayClick.Decide(true,true,true,false)==TrayCommand.Close,
            "a second click closes an open overlay");
        check(TrayClick.Decide(false,true,false,false)==TrayCommand.None,
            "right click is reserved for the tray menu");
        check(TrayClick.Decide(true,false,false,false)==TrayCommand.None,
            "no new quick window during shutdown or a modal dialog");
        check(TrayClick.Decide(true,true,false,TrayClick.SameDismissal(80,1,2))==TrayCommand.None,
            "shell focus loss before mouse-up cannot reopen the dismissed overlay");
        check(!TrayClick.SameDismissal(35,20,16) && !TrayClick.SameDismissal(360,0,0),
            "dismissing elsewhere or previously does not block the next tray click");

        var app=new ProcessRam(11,120,70);
        var first=new ProcessRam(12,80,20);
        var second=new ProcessRam(13,90,25);
        var alone=RamSnapshot.Sum(app,[]);
        check(alone.PrivateOnly && alone.Total==70 && alone.Workers==0 && alone.WebDav==0,
            "SMB-only snapshot does not invent WebDAV workers");
        var full=RamSnapshot.Sum(app,[first,second,first,app]);
        check(full.PrivateOnly && full.Total==115 && full.WebDav==45 && full.Workers==2,
            "private RAM totals include each owned process once");
        var mixed=RamSnapshot.Sum(app,[first,second with { PrivateWorkingSet=null }]);
        check(!mixed.PrivateOnly && mixed.Total==290 && mixed.WebDav==170,
            "all rows use the same working-set metric on fallback");
        var big=RamSnapshot.Sum(new ProcessRam(1,4000000000,null),[new(2,3000000000,null)]);
        check(big.Total==7000000000,"RAM totals are 64-bit");
        using var process=Process.GetCurrentProcess();
        var live=ProcessRam.Read(process);
        check(live.Pid==Environment.ProcessId && live.WorkingSet>0,"current process sampled on demand");
        var type=typeof(ProcessRam).GetNestedType("Counters",System.Reflection.BindingFlags.NonPublic)!;
        check(IntPtr.Size!=8 || (Marshal.SizeOf(type)==96 && Marshal.OffsetOf(type,"PrivateWorkingSetSize").ToInt32()==80),
            "64-bit EX2 working set field offsets");
    }

    public static void Inspect(string dir,Action<bool,string> check)
    {
        using var stream=File.OpenRead(Path.Combine(dir,"DamgowaDrive.dll"));
        using var pe=new PEReader(stream);
        var reader=pe.GetMetadataReader();
        var types=reader.TypeDefinitions.Select(h=>reader.GetString(reader.GetTypeDefinition(h).Name)).ToHashSet();
        var methods=reader.MethodDefinitions.Select(h=>reader.GetString(reader.GetMethodDefinition(h).Name)).ToHashSet();
        var members=reader.MemberReferences.Select(h=>reader.GetString(reader.GetMemberReference(h).Name)).ToHashSet();
        string which=Path.GetFileName(dir);
        check(types.Contains("WebDavSetup") && methods.Contains("ShowFor") && methods.Contains("OpenDialog")
            && methods.Contains("RefreshWinFsp") && methods.Contains("ClearSetupError"),which+" optional WebDAV setup included");
        check(types.Contains("TrayHost") && types.Contains("SurfaceEvents") && types.Contains("QuickInbox") &&
            methods.Contains("ReleaseHidden") && methods.Contains("MainClosed"),which+" tray lifetime is independent of windows");
        check(!members.Contains("EmptyWorkingSet") && !members.Contains("SetProcessWorkingSetSize"),
            which+" no forced process working set trim");
        check(members.Contains("add_MouseClick") && members.Contains("get_Button") && !members.Contains("get_Clicks"),
            which+" compiled tray listens for the button and does not read Clicks");
        check(methods.Contains("OnTrayClick") && methods.Contains("QueueQuick") && methods.Contains("Pop") &&
            methods.Contains("AddMemoryReading"),which+" includes quick dispatch and RAM menu");
    }
}
