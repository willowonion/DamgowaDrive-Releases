using Microsoft.Win32.SafeHandles;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Drive.Core;

// Read only the WPF app and the verified Control instances already in the dashboard.
public readonly record struct ProcessRam(int Pid,long WorkingSet,long? PrivateWorkingSet)
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Counters
    {
        public uint cb, PageFaultCount;
        public nuint PeakWorkingSetSize, WorkingSetSize;
        public nuint QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage;
        public nuint QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage;
        public nuint PagefileUsage, PeakPagefileUsage, PrivateUsage, PrivateWorkingSetSize;
        public ulong SharedCommitUsage;
    }
    [DllImport("kernel32.dll", EntryPoint="K32GetProcessMemoryInfo", SetLastError=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Query(SafeProcessHandle process,ref Counters counters,uint size);

    public static ProcessRam Read(Process process)
    {
        if (process.HasExited) throw new InvalidOperationException();
        if (OperatingSystem.IsWindows())
        {
            var info=new Counters { cb=(uint)Marshal.SizeOf<Counters>() };
            if (Query(process.SafeHandle,ref info,info.cb) && info.WorkingSetSize>0)
            {
                long? privateBytes = info.PrivateWorkingSetSize>0 && info.PrivateWorkingSetSize<=info.WorkingSetSize
                    ? checked((long)info.PrivateWorkingSetSize) : null;
                return new ProcessRam(process.Id,checked((long)info.WorkingSetSize),privateBytes);
            }
        }
        process.Refresh();
        long rss=process.WorkingSet64;
        if (rss<=0 || process.HasExited) throw new InvalidOperationException();
        return new ProcessRam(process.Id,rss,null);
    }
}

public readonly record struct RamSnapshot(long App,long WebDav,int Workers,bool PrivateOnly)
{
    public long Total => checked(App+WebDav);
    public static RamSnapshot Sum(ProcessRam app,IEnumerable<ProcessRam> workers)
    {
        var active=workers.Where(w=>w.Pid!=app.Pid).DistinctBy(w=>w.Pid).ToArray();
        // Do not combine private data from one process with RSS from another.
        bool usePrivate=app.PrivateWorkingSet.HasValue && active.All(w=>w.PrivateWorkingSet.HasValue);
        long Bytes(ProcessRam sample) => usePrivate ? sample.PrivateWorkingSet!.Value : sample.WorkingSet;
        return new RamSnapshot(Bytes(app),active.Sum(Bytes),active.Length,usePrivate);
    }
}
