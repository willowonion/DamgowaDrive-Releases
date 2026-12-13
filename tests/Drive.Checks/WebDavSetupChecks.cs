using Drive.Core;
using System.Runtime.InteropServices;

internal static class WebDavSetupChecks
{
    public static void Run(Action<bool,string> check)
    {
        var missing=WebDavSupport.Problem(true,null,"");
        check(missing=="MissingWinFsp","missing WinFsp is distinct from a missing engine");
        check(WebDavSupport.Offer(ConnectionMode.WebDav,missing),"WebDAV editor offers installation");
        check(WebDavSupport.Offer(ConnectionMode.Automatic,missing),"automatic selection offers installation");
        check(!WebDavSupport.Offer(ConnectionMode.Smb,missing),"SMB-only setup needs no driver prompt");
        var installed=WebDavSupport.Problem(true,null,"2.2");
        check(installed==null && Enum.GetValues<ConnectionMode>().All(m=>!WebDavSupport.Offer(m,installed)),
            "installed driver hides setup across all modes");
        check(WebDavSupport.Problem(false,null,"2.2")=="MissingRclone","missing rclone gets its own fix");
        check(WebDavSupport.Problem(false,"WrongRclone","")=="WrongRclone" &&
            !WebDavSupport.Offer(ConnectionMode.WebDav,"WrongRclone"),"wrong rclone architecture keeps the original message");
        check(WebDavSupport.Problem(false,"Integrity","")=="Integrity","integrity warnings take priority");
        check(!RecoveryPolicy.Transient(missing),"missing driver is not retried on a timer");
        check(WebDavSupport.Page=="https://winfsp.dev/rel/","installation link is the fixed public WinFsp page");
        check(WebDavSupport.FindPair([],Architecture.Arm64)==null,"empty installation list is handled");
        check(WebDavSupport.FindPair(["relative"],Architecture.X64)==null,"ignore relative installation paths");
    }

    // Use package PE files as CPU-specific header fixtures only. No system driver is installed or loaded.
    public static void CheckPair(string exe,Architecture arch,Action<bool,string> check)
    {
        var dir=Directory.CreateTempSubdirectory("dg-fsp-");
        try
        {
            string bin=dir.CreateSubdirectory("bin").FullName;
            string stem=Path.Combine(bin,arch==Architecture.Arm64 ? "winfsp-a64" : "winfsp-x64");
            string dll=stem+".dll", driver=stem+".sys";
            string? Find()=>WebDavSupport.FindPair([dir.FullName],arch);
            File.Copy(exe,dll);
            check(Find()==null,$"{arch} missing driver rejected");
            File.WriteAllText(driver,"incomplete");
            check(Find()==null,$"{arch} incomplete driver rejected");
            File.Copy(exe,driver,true);
            check(Find()==dll,$"{arch} recheck sees a newly completed pair");
            var other=arch==Architecture.X64 ? Architecture.Arm64 : Architecture.X64;
            string alt=Path.Combine(bin,other==Architecture.Arm64 ? "winfsp-a64" : "winfsp-x64");
            File.Copy(dll,alt+".dll");
            File.Copy(driver,alt+".sys");
            check(WebDavSupport.FindPair([dir.FullName],other)==null,$"{arch} wrong CPU rejected despite matching names");
            File.Delete(dll);
            check(Find()==null,$"{arch} missing library rejected");
            var second=dir.CreateSubdirectory("another");
            string another=Path.Combine(second.CreateSubdirectory("bin").FullName,Path.GetFileName(dll));
            File.Copy(exe,another);
            check(WebDavSupport.FindPair([dir.FullName,second.FullName],arch)==null,$"{arch} cannot combine partial installations");
            File.Copy(exe,Path.ChangeExtension(another,"sys"));
            check(WebDavSupport.FindPair([dir.FullName,second.FullName],arch)==another,$"{arch} falls through to complete installation");
        }
        finally { dir.Delete(true); }
    }
}
