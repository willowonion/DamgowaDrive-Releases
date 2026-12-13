using System.Security.AccessControl;
using System.Security.Principal;

namespace Drive.Cloud;

internal sealed class CloudStore:IDisposable
{
    internal static string Base=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WillowOnion","DamgowaDrive.CloudBeta");
    readonly string FileName;
    static readonly byte[] purpose="WillowOnion.DamgowaDrive.CloudBeta.v2"u8.ToArray();
    readonly FileStream gate;
    internal List<Account> Accounts {get;private set;}=[];
    internal static string PathFor(Account a)=>Path.Combine(Base,"Folders",a.Label+" · "+a.Id.ToString("N")[..8]);
    internal CloudStore(string? testDirectory=null)
    {
        string root=testDirectory??Base;
        FileName=Path.Combine(root,"accounts.dpapi");
        Prepare(root);
        try {gate=File.Open(Path.Combine(root,"instance.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
        catch(IOException){throw new CloudError("이미 실행 중입니다. 작업 표시줄의 담고와 Drive Cloud 아이콘을 클릭하세요.");}
        if(File.Exists(FileName))
        {
            var data=ProtectedData.Unprotect(File.ReadAllBytes(FileName),purpose,DataProtectionScope.CurrentUser);
            try
            {
                Accounts=JsonSerializer.Deserialize<List<Account>>(data)??throw new InvalidDataException();
                foreach(var a in Accounts)Check(a);
            }
            finally {CryptographicOperations.ZeroMemory(data);}
        }
    }
    internal static void Prepare(string path)
    {
        var di=Directory.CreateDirectory(path);
        if(di.LinkTarget!=null)throw new CloudError("다른 폴더로 연결된 경로는 사용할 수 없습니다.");
        if(!new DriveInfo(Path.GetPathRoot(path)!).DriveFormat.Equals("NTFS",StringComparison.OrdinalIgnoreCase))
            throw new CloudError("사용자 프로필이 NTFS 드라이브에 있어야 합니다.");
        var acl=new DirectorySecurity();
        acl.SetAccessRuleProtection(true,false);
        using var user=WindowsIdentity.GetCurrent();
        foreach(var sid in new[]{user.User!,new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null)})
            acl.AddAccessRule(new FileSystemAccessRule(sid,FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
        di.SetAccessControl(acl);
    }
    static void Check(Account a)
    {
        if(!Node.Valid(a.Label) || a.Label.Length>40 || a.Id==Guid.Empty||a.Key.Length!=32||
           a.Folders.Length==0 || a.Folders.Any(x=>!Node.Valid(x)) ||
           a.Folders.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=a.Folders.Length)
            throw new CloudError("보관함 이름 또는 폴더 선택을 확인하세요.");
        Account.Url(a.Dav);
        a.Lan?.Validate();
    }
    internal void Save(List<Account> items)
    {
        foreach(var a in items)Check(a);
        byte[] data=JsonSerializer.SerializeToUtf8Bytes(items);
        try
        {
            var encrypted=ProtectedData.Protect(data,purpose,DataProtectionScope.CurrentUser);
            using(var f=File.Create(FileName+".tmp")){f.Write(encrypted);f.Flush(true);}
            File.Move(FileName+".tmp",FileName,true);
            Accounts=items;
        }
        finally{CryptographicOperations.ZeroMemory(data);}
    }
    public void Dispose()=>gate.Dispose();
}

internal sealed class CloudSession:IDisposable
{
    internal Account Account {get;}
    internal string Root=>CloudStore.PathFor(Account);
    internal CloudRemote Remote {get;}
    internal CloudRoot Provider {get;}
    readonly SemaphoreSlim listing=new(1,1);
    internal int Busy=>Provider.Busy+(1-listing.CurrentCount)+(Sync?.Sending==true?1:0);
    internal ExplorerSync? Sync {get;private set;}
    internal event Action? SyncChanged;
    internal void EnableSync()=>Sync??=new ExplorerSync(Account,Root,Provider,RelativeDirectory,
        ()=>SyncChanged?.Invoke());
    internal void DisableSync(){Sync?.Disable();Sync=null;}
    internal FolderWatch? Watch {get;set;}
    CloudSession(Account account,CloudRemote remote,CloudRoot provider)
        =>(Account,Remote,Provider)=(account,remote,provider);

    internal static async Task<CloudSession> Connect(Account a,Action<string> alert,CancellationToken ct)
    {
        var remote=await CloudRemote.Start(a,ct);
        CloudRoot? provider=null;
        try
        {
            remote.Message+=alert;
            var top=await remote.Folders(ct);
            var match=top.Where(f=>a.Folders.Contains(f.Name,StringComparer.Ordinal)).ToList();
            if(match.Count!=a.Folders.Length&&remote.Route.StartsWith("SMB"))
            {
                remote.PreferWeb();
                top=await remote.Folders(ct);
                match=top.Where(f=>a.Folders.Contains(f.Name,StringComparer.Ordinal)).ToList();
            }
            if(match.Count!=a.Folders.Length)throw new CloudError("선택한 폴더 일부를 찾지 못했어요. NAS 권한과 폴더명을 확인하세요.");
            string root=CloudStore.PathFor(a);
            CloudStore.Prepare(Path.GetDirectoryName(root)!);
            if(!Directory.Exists(root))CloudStore.Prepare(root);
            if(new DirectoryInfo(root).LinkTarget!=null)throw new CloudError("연결된 경로는 사용할 수 없습니다.");
            provider=new CloudRoot(root,a.Id,a.Key,remote);
            provider.Problem+=e=>alert(UserMessage.For(e));
            var existing=Directory.GetFileSystemEntries(root).Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            provider.Add(root,match.Where(x=>!existing.Contains(x.Name)).ToList());
            var session=new CloudSession(a,remote,provider);
            if(ExplorerSync.Enabled(a))session.EnableSync();
            return session;
        }
        catch{provider?.Dispose(); remote.Dispose();throw;}
    }

    // Resolve every component against the registered root. A renamed, replaced or foreign
    // directory must never redirect an explicit upload to another NAS path.
    internal string RelativeDirectory(string path)
    {
        string relative=Path.GetRelativePath(Root,path).Replace('\\','/');
        if(relative=="." || !Account.Folders.Contains(relative.Split('/')[0],StringComparer.Ordinal))
            throw new CloudError("연결된 공유 폴더 안에서 선택하세요.");
        string check=Root,route="";
        foreach(var part in relative.Split('/'))
        {
            if(!Node.Valid(part))throw new CloudError("올바른 폴더를 선택하세요.");
            check=Path.Combine(check,part);
            route=Node.Child(route,part);
            if(new DirectoryInfo(check).LinkTarget!=null || !Cf.MatchesDirectory(check,route,Account.Key))
                throw new CloudError("이 보관함의 원본 클라우드 폴더에서 선택하세요.");
        }
        return relative;
    }
    internal async Task<int> Discover(string path,CancellationToken ct)
    {
        await listing.WaitAsync(ct);
        try {return await FolderWatch.AddNew(path,RelativeDirectory,Remote,Provider,ct);}
        finally {listing.Release();}
    }
    internal Task<string> UploadNew(string path,string file,Action<int> progress,CancellationToken ct)=>
        CloudUpload.Put(Account,RelativeDirectory(path),file,progress,ct);

    public void Dispose(){Sync?.Dispose();Watch?.Cancel();Provider.Dispose();Remote.Dispose();}
}
