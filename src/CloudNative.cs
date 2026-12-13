global using System;
global using System.Collections.Generic;
global using System.Diagnostics;
global using System.IO;
global using System.Linq;
global using System.Threading;
global using System.Threading.Tasks;
global using System.Runtime.InteropServices;
global using System.Security.Cryptography;
global using System.Text;
global using System.Text.Json;
global using Drive.Core;
global using Drive.App.Services;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace Drive.Cloud;

// 64-bit ABI from Microsoft's cfapi.h. CldApi and the filter ship with Windows.
internal static unsafe partial class Cf
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Registration
    {
        internal int Size;
        internal char* Name, Version;
        internal byte* Root;
        internal int RootLength;
        internal byte* File;
        internal int FileLength;
        internal Guid Provider;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Policy { internal int Size; internal ushort Hydration, HydrationFlags, Population, PopulationFlags; internal int Sync, HardLinks, Management; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct CallbackEntry { internal int Type; internal delegate* unmanaged[Stdcall]<Info*, Params*, void> Handler; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Info
    {
        internal int Size;
        internal long Connection;
        internal nint Context, Volume, Dos;
        internal int Serial;
        internal long RootId;
        internal nint Root;
        internal int RootLength;
        internal long Id, FileSize;
        internal byte* Identity;
        internal int Length;
        internal nint Path;
        internal long Transfer;
        internal byte Priority;
        internal nint Correlation, Process;
        internal long Request;
    }
    [StructLayout(LayoutKind.Explicit)]
    internal struct Params
    {
        [FieldOffset(0)] internal uint Size;
        [FieldOffset(16)] internal long Offset;
        [FieldOffset(24)] internal long Length;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Op
    {
        internal int Size, Type;
        internal long Connection, Transfer;
        internal nint Correlation, Status;
        internal long Request;
    }
    [StructLayout(LayoutKind.Explicit, Size=48)]
    internal struct Args
    {
        [FieldOffset(0)] internal int Size;
        [FieldOffset(8)] internal int Flags;
        [FieldOffset(12)] internal int Status;
        [FieldOffset(16)] internal byte* Buffer;
        [FieldOffset(24)] internal long Offset;
        [FieldOffset(32)] internal long Length;
        [FieldOffset(16)] internal long Total;
        [FieldOffset(24)] internal Entry* Items;
        [FieldOffset(32)] internal int Count;
        [FieldOffset(36)] internal int Done;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Entry
    {
        internal nint Name;
        internal long Created, Access, Write, Change;
        internal int Attributes;
        internal long FileSize;
        internal nint Identity;
        internal int IdentitySize, Flags, Result;
        internal long Usn;
    }
    [DllImport("cldapi.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    static extern int CfRegisterSyncRoot(string path, in Registration reg, in Policy rules, int flags);
    [DllImport("cldapi.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    static extern int CfGetSyncRootInfoByPath(string path,int kind, byte* data, int count, out int actual);
    [DllImport("cldapi.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    static extern int CfConnectSyncRoot(string path,CallbackEntry* table,nint context,int flags,out long key);
    [DllImport("cldapi.dll",ExactSpelling=true)]
    static extern int CfDisconnectSyncRoot(long key);
    [DllImport("cldapi.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    static extern int CfUnregisterSyncRoot(string path);
    [DllImport("cldapi.dll",ExactSpelling=true)]
    static extern int CfExecute(in Op op, ref Args args);
    [DllImport("cldapi.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    static extern int CfCreatePlaceholders(string path,Entry* items,int count,int flags,out int done);
    [DllImport("kernel32.dll",ExactSpelling=true,CharSet=CharSet.Unicode,SetLastError=true)]
    static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string path,uint access,int share,nint sec,int disposition,int flags,nint template);
    [DllImport("cldapi.dll",ExactSpelling=true)]
    static extern int CfGetPlaceholderInfo(Microsoft.Win32.SafeHandles.SafeFileHandle handle,int kind,byte* buf,int len,out int actual);
    internal static bool MatchesEntry(string path,string relative,byte[] secret,bool directory)
    {
        using var handle=CreateFileW(path,0x80,7,0,3,0x02200000,0);
        if(handle.IsInvalid)return false;
        byte* buf=stackalloc byte[4200];
        if(CfGetPlaceholderInfo(handle,0,buf,4200,out int size)<0||size<28)return false;
        int len=*(int*)(buf+24);
        if(len<1||len>4096||len>size-28)return false;
        var entry=Node.Decode(new ReadOnlySpan<byte>(buf+28,len).ToArray(),secret);
        return entry.Directory==directory&&relative==entry.Relative;
    }
    internal static bool MatchesDirectory(string path,string relative,byte[] secret)=>MatchesEntry(path,relative,secret,true);
    static void Check(int hr,string operation)
    {
        if(hr<0) throw new CloudError($"{operation} (0x{hr:X8})");
    }
    internal static void Layout()
    {
        if (sizeof(nint)!=8 || sizeof(Entry)!=88 || sizeof(Registration)!=72 || sizeof(Policy)!=24 ||
            sizeof(Info)!=152 || sizeof(Op)!=48 || sizeof(CallbackEntry)!=16 ||
            Marshal.OffsetOf<Info>(nameof(Info.Transfer)).ToInt32()!=112 ||
            Marshal.OffsetOf<Entry>(nameof(Entry.FileSize)).ToInt32()!=48)
            throw new CloudError("Windows 64비트 Cloud Files 구조체를 확인할 수 없습니다.");
    }

    internal static bool Owns(string path,Guid id)
    {
        byte* data=stackalloc byte[8192];
        int hr=CfGetSyncRootInfoByPath(path,1,data,8192,out int count);
        // CF_SYNC_ROOT_STANDARD_INFO ends with two WCHAR[256] fields and a counted identity.
        return hr>=0 && count>=1072 && *(uint*)(data+1052)==16 && new Guid(new ReadOnlySpan<byte>(data+1056,16))==id;
    }
    internal static void Register(string path,Guid id)
    {
        Layout();
        if(Owns(path,id))return;
        if(Directory.EnumerateFileSystemEntries(path).Any())throw new CloudError("기존 폴더와 겹칩니다. 새 연결을 만들어 주세요.");
        fixed(char* name="Damgowa Drive Cloud", version="1.0.0.5")
        {
            var reg=new Registration{Size=sizeof(Registration),Name=name,Version=version,Root=(byte*)&id,RootLength=16,
                Provider=new Guid("09c814c6-3f2e-4559-a5c9-68da160625f2")};
            // Progressive hydration, FULL enumeration of each opened directory, root supplied explicitly.
            var policy=new Policy {Size=sizeof(Policy), Hydration=1, Population=2};
            Check(CfRegisterSyncRoot(path,in reg,in policy,2|4),"클라우드 폴더 등록 실패");
        }
    }
    internal static void Unregister(string path,Guid id)
    {
        if(!Owns(path,id))throw new CloudError("이 앱이 등록한 폴더인지 확인할 수 없습니다.");
        Check(CfUnregisterSyncRoot(path),"폴더 등록 해제 실패");
    }
    internal static long Connect(string path,nint context)
    {
        CallbackEntry* table=stackalloc CallbackEntry[5];
        table[0]=new(){Type=0, Handler=&Fetch};
        table[1]=new(){Type=2, Handler=&CancelData};
        table[2]=new(){Type=3, Handler=&Enumerate};
        table[3]=new(){Type=4, Handler=&Cancel};
        table[4]=new(){Type=-1};
        Check(CfConnectSyncRoot(path,table,context,4,out long key),"클라우드 폴더 연결 실패");
        return key;
    }
    internal static void Disconnect(long key)=>Check(CfDisconnectSyncRoot(key),"클라우드 연결 해제 실패");
    [UnmanagedCallersOnly(CallConvs=new[]{typeof(CallConvStdcall)})]
    static void Fetch(Info* i,Params* p)=>Submit(i,p,false);
    [UnmanagedCallersOnly(CallConvs=new[]{typeof(CallConvStdcall)})]
    static void Enumerate(Info* i,Params* p)=>Submit(i,p,true);
    [UnmanagedCallersOnly(CallConvs=new[]{typeof(CallConvStdcall)})]
    static void CancelData(Info* i,Params* p)
    {
        try { ((CloudRoot)GCHandle.FromIntPtr(i->Context).Target!).Cancel(i->Transfer,i->Request,p->Offset,p->Length); }catch{}
    }
    [UnmanagedCallersOnly(CallConvs=new[]{typeof(CallConvStdcall)})]
    static void Cancel(Info* i,Params* p)
    {
        try { ((CloudRoot)GCHandle.FromIntPtr(i->Context).Target!).Cancel(i->Transfer,i->Request); }catch{}
    }
    static void Submit(Info* i,Params* p,bool directory)
    {
        var op=new Op {Size=sizeof(Op),Type=directory?4:0,Connection=i->Connection,Transfer=i->Transfer,Request=i->Request};
        long offset=directory?0:p->Offset,length=directory?0:p->Length;
        try
        {
            if(i->Size<sizeof(Info)||i->Length is <1 or >4096||i->Identity==null)throw new InvalidDataException();
            var root=(CloudRoot)GCHandle.FromIntPtr(i->Context).Target!;
            // Copy all callback data before returning. Never retain the kernel's buffers.
            root.Start(op,new ReadOnlySpan<byte>(i->Identity,i->Length).ToArray(),i->FileSize,offset,length);
        }
        catch { Fail(op,offset,length); }
    }
    internal static void Fail(Op op,long offset,long count)
    {
        try
        {
            var args=new Args{Size=40,Status=unchecked((int)0xC000CF12)}; // STATUS_CLOUD_FILE_UNSUCCESSFUL
            if(op.Type==0){args.Offset=offset;args.Length=count;}
            CfExecute(in op,ref args);
        }catch{}
    }
    internal static void Write(Op op,long offset,byte[] bytes,int count)
    {
        fixed(byte* ptr=bytes)
        {
            var a=new Args{Size=40,Offset=offset,Length=count,Buffer=ptr};
            Check(CfExecute(in op,ref a),"Windows 데이터 전달 실패");
        }
    }
    internal static void Populate(string? path,Op op,IReadOnlyList<Node> list,byte[] secret,bool writable=false)
    {
        const int block=128;
        for(int start=0;;start+=block)
        {
            int n=Math.Min(block,list.Count-start);
            var entries=new Entry[n];
            try
            {
                for(int j=0;j<n;j++)
                {
                    var item=list[start+j];
                    var identity=item.Encode(secret);
                    ref Entry e=ref entries[j];
                    e.Name=Marshal.StringToCoTaskMemUni(item.Name);
                    e.Identity=Marshal.AllocCoTaskMem(identity.Length);
                    Marshal.Copy(identity,0,e.Identity,identity.Length);
                    e.IdentitySize=identity.Length;
                    e.Created=e.Change=e.Access=e.Write=item.Time>0?DateTimeOffset.FromUnixTimeSeconds(item.Time).ToFileTime():DateTime.UtcNow.ToFileTimeUtc();
                    e.Attributes=item.Directory?0x10:writable?0x80:1;
                    e.FileSize=item.Directory?0:item.Size;
                    e.Flags=2; // MARK_IN_SYNC, never SUPERSEDE
                }
                fixed(Entry* ptr=entries)
                {
                    if (path!=null)
                    {
                        if(n>0)Check(CfCreatePlaceholders(path,ptr,n,1,out _),"목록 생성 실패");
                    }
                    else
                    {
                        var a=new Args{Size=40,Total=list.Count,Count=n,Items=ptr,Flags=start+n==list.Count?2:0};
                        Check(CfExecute(in op,ref a),"폴더 목록 전달 실패");
                    }
                }
                foreach(var e in entries) if(e.Result!=unchecked((int)0x80070050)&&e.Result!=unchecked((int)0x800700B7))
                    Check(e.Result,"항목 생성 실패");
            }
            finally
            {
                foreach(var e in entries){Marshal.FreeCoTaskMem(e.Name);Marshal.FreeCoTaskMem(e.Identity);}
            }
            if(start+n>=list.Count)break;
        }
    }
}

internal sealed class CloudRoot : IDisposable
{
    readonly ISource provider;
    readonly byte[] secret;
    readonly GCHandle handle;
    readonly long key;
    // A transfer key identifies a file, not an individual range. The platform can
    // schedule several concurrent or overlapping reads with the same request key.
    sealed record Pending(long Transfer,long Request,long Start,long Length,CancellationTokenSource Source);
    long serial;
    readonly ConcurrentDictionary<long,Pending> active=new();
    internal Action<string>? Trace;
    readonly SemaphoreSlim slots=new(3);
    readonly CancellationTokenSource stop=new();
    bool closed;
    internal int Busy=>active.Count;
    internal volatile bool Writable;
    internal volatile Func<Node,CancellationToken,Task>? BeforeRead;
    public event Action<Exception>? Problem;
    internal CloudRoot(string path,Guid id,byte[] secret,ISource provider)
    {
        this.secret=secret; this.provider=provider;
        Cf.Register(path,id);
        handle=GCHandle.Alloc(this);
        try { key=Cf.Connect(path,GCHandle.ToIntPtr(handle)); }
        catch { handle.Free();throw; }
    }
    internal void Add(string path,IReadOnlyList<Node> items)=>Cf.Populate(path,default,items,secret,Writable);
    internal void Cancel(long transfer,long request,long offset=0,long length=0)
    {
        foreach(var work in active.Values)
        {
            if(work.Transfer!=transfer||work.Request!=request)continue;
            if(work.Length>0 && (offset>work.Start || length<work.Length || work.Start-offset>length-work.Length))continue;
            try {work.Source.Cancel();} catch(ObjectDisposedException){}
        }
    }
    internal void Start(Cf.Op op,byte[] identity,long fileSize,long offset,long length)
    {
        long last=op.Type==4?0:ReadPlan.End(offset,length,fileSize);
        var token=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        long uid=Interlocked.Increment(ref serial);
        active[uid]=new(op.Transfer,op.Request,offset,length,token);
        Trace?.Invoke($"request {uid} type {op.Type} key {op.Request} offset {offset} length {length}");
        _=Task.Run(async ()=>
        {
            try
            {
                var item=Node.Decode(identity,secret);
                if(item.Directory!=(op.Type==4) || (!item.Directory&&fileSize!=item.Size)) throw new InvalidDataException();
                using var queued=CancellationTokenSource.CreateLinkedTokenSource(token.Token);
                queued.CancelAfter(TimeSpan.FromSeconds(25));
                await slots.WaitAsync(queued.Token);
                try
                {
                    if(item.Directory)
                    {
                        var children=await provider.List(item.Relative,token.Token);
                        token.Token.ThrowIfCancellationRequested();
                        Cf.Populate(null,op,children,secret,Writable);
                    }
                    else
                    {
                        long end=ReadPlan.End(offset,length,fileSize);
                        if(end<=offset)throw new InvalidDataException();
                        if(BeforeRead is {} capture)await capture(item,token.Token);
                        await provider.Read(item,offset,end,(buffer,n)=>
                        {
                            token.Token.ThrowIfCancellationRequested();
                            if(n<=0||n>buffer.Length||n>end-offset || (n%4096!=0&&offset+n!=fileSize))throw new InvalidDataException();
                            Cf.Write(op,offset,buffer,n); offset+=n;
                        },token.Token);
                        if(offset!=end)throw new EndOfStreamException();
                    }
                }
                finally { slots.Release(); }
            }
            catch(Exception e)
            {
                if(!token.IsCancellationRequested)
                {
                    Cf.Fail(op,offset,op.Type==4?0:Math.Max(0,last-offset));
                    try{ Problem?.Invoke(e); }catch{}
                }
            }
            finally{active.TryRemove(uid,out _);token.Dispose();}
        });
    }
    public void Dispose()
    {
        if(closed)return;
        stop.Cancel();
        Cf.Disconnect(key);
        handle.Free();
        closed=true;
    }
}
