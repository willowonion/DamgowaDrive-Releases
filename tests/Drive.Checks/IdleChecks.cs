using System.Runtime.InteropServices;
using Drive.Core;

internal static class IdleChecks
{
    public static void Run(Action<bool,string> check)
    {
        var arm=new TrayIdle(true);
        var intel=new TrayIdle(false);
        check(arm.Grace.TotalSeconds==12 && intel.Grace.TotalSeconds==25,"ARM64 popup retained for less time than x64");
        check(!arm.Collect(12000,true,false),"no collection loop on hidden startup");
        arm.ReleasedView();
        check(!arm.Collect(24000,false,false),"skip collection if another window is visible");
        check(!arm.Collect(24001,true,true),"skip collection during a connection command");
        check(arm.Collect(25000,true,false),"idle cleanup allowed after window release");
        check(!arm.Collect(180000,true,false),"an idle window cleanup cannot repeat unprompted");
        arm.ReleasedView();
        check(!arm.Collect(35000,true,false),"rapid popup use does not repeatedly compact");
        check(arm.Collect(115000,true,false),"later cleanup allowed after cooldown");
        check(Control.BufferMiB(Architecture.Arm64)==4 && Control.BufferMiB(Architecture.X64)==8,
            "ARM64 uses 4 MiB and x64 uses 8 MiB per open reader");
    }
}
