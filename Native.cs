using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace WMMT;

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Perf
    {
        public uint Size;
        public long Commit, Limit, Peak, Total, Available, Cache, Kernel, Paged, Nonpaged, PageSize;
        public int Handles, Processes, Threads;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct FileInfo
    {
        public uint Size, Reserved;
        public long Pages, Used, Peak;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Io
    {
        public ulong Reads, Writes, Other, ReadBytes, WriteBytes, OtherBytes;
    }

    delegate bool FileCallback(nint context, ref FileInfo info, [MarshalAs(UnmanagedType.LPWStr)] string name);
    delegate bool WindowCallback(nint hwnd, nint context);
    [DllImport("psapi", SetLastError=true)] static extern bool GetPerformanceInfo(out Perf p, int size);
    [DllImport("psapi", SetLastError=true)] static extern bool EnumPageFilesW(FileCallback cb, nint context);
    [DllImport("psapi", SetLastError=true)] internal static extern bool EmptyWorkingSet(SafeProcessHandle h);
    [DllImport("kernel32", SetLastError=true)] internal static extern SafeProcessHandle OpenProcess(uint rights, bool inherit, int pid);
    [DllImport("kernel32")] internal static extern bool GetProcessTimes(SafeProcessHandle h, out long created, out long exited, out long kernel, out long user);
    [DllImport("kernel32")] internal static extern bool GetProcessIoCounters(SafeProcessHandle h, out Io io);
    [DllImport("kernel32")] internal static extern uint GetPriorityClass(SafeProcessHandle h);
    [DllImport("kernel32", SetLastError=true)] internal static extern bool SetPriorityClass(SafeProcessHandle h, uint value);
    [DllImport("kernel32")] internal static extern bool IsProcessCritical(SafeProcessHandle h, out bool critical);
    [DllImport("advapi32")] static extern bool OpenProcessToken(SafeProcessHandle h, int access, out SafeAccessTokenHandle token);
    [DllImport("user32")] internal static extern nint GetForegroundWindow();
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);
    [DllImport("user32")] static extern bool EnumWindows(WindowCallback cb, nint context);
    [DllImport("user32")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")] static extern bool IsIconic(nint hwnd);
    [DllImport("user32", SetLastError=true)] static extern nint SendMessageTimeoutW(nint hwnd, uint message, nint w, nint l, uint flags, uint ms, out nint result);

    internal static Perf Memory()
    {
        if (!GetPerformanceInfo(out var p, Marshal.SizeOf<Perf>())) throw new Win32Exception();
        return p;
    }

    internal static List<PageFile>? Files()
    {
        var files = new List<PageFile>();
        bool Read(nint ctx, ref FileInfo f, string path)
        {
            long size = Environment.SystemPageSize;
            files.Add(new(path.Replace(@"\??\", ""), f.Pages * size, f.Used * size, f.Peak * size));
            return true;
        }
        return EnumPageFilesW(Read, 0) ? files : null;
    }

    internal static bool OwnProcess(SafeProcessHandle h)
    {
        if (!OpenProcessToken(h, 8, out var token)) return false;
        using (token)
        using (var them = new WindowsIdentity(token.DangerousGetHandle()))
        using (var me = WindowsIdentity.GetCurrent())
            return me.User != null && them.User != null && me.User.Equals(them.User);
    }

    internal static int Pid(nint hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var id);
        return id;
    }

    // All visible top-level windows for this PID must be minimized.
    internal static Dictionary<int,bool> Windows()
    {
        var result = new Dictionary<int,bool>();
        bool Visit(nint hwnd, nint context)
        {
            if (IsWindowVisible(hwnd))
            {
                int id = Pid(hwnd);
                result[id] = IsIconic(hwnd) && result.GetValueOrDefault(id, true);
            }
            return true;
        }
        if (!EnumWindows(Visit, 0)) result.Clear();
        return result;
    }

    internal static double? Probe(nint hwnd)
    {
        if (hwnd == 0) return null;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        // WM_NULL does not read the window's title, contents, or keyboard events.
        if (SendMessageTimeoutW(hwnd, 0, 0, 0, 2, 150, out _) == 0)
            return Marshal.GetLastWin32Error() == 1460 ? 150 : null;
        return Math.Min(150, watch.Elapsed.TotalMilliseconds);
    }
}

internal sealed class Counters : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct Value { public uint Status; public double Number; }
    [DllImport("pdh")] static extern uint PdhOpenQueryW(nint source, nint data, out nint query);
    [DllImport("pdh", CharSet=CharSet.Unicode, ExactSpelling=true)] static extern uint PdhAddEnglishCounterW(nint q, string path, nint data, out nint h);
    [DllImport("pdh")] static extern uint PdhCollectQueryData(nint q);
    [DllImport("pdh")] static extern uint PdhGetFormattedCounterValue(nint h, uint format, nint type, out Value value);
    [DllImport("pdh")] static extern uint PdhCloseQuery(nint q);
    [DllImport("pdh")] static extern uint PdhGetFormattedCounterArrayW(nint h, uint format, ref uint size, out uint count, nint buffer);
    [StructLayout(LayoutKind.Sequential)]
    struct Item { public nint Name; public Value Data; }

    public Dictionary<string,double> ArrayFor(string key)
    {
        var rows = new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
        if(!handles.TryGetValue(key,out var h)) return rows;
        uint size=0;
        if(PdhGetFormattedCounterArrayW(h,0x8200,ref size,out _,0)!=0x800007D2 || size>32*1024*1024) return rows;
        var buffer=Marshal.AllocHGlobal((int)size);
        try
        {
            if(PdhGetFormattedCounterArrayW(h,0x8200,ref size,out var count,buffer)!=0) return rows;
            int stride=Marshal.SizeOf<Item>();
            for(int i=0;i<count;i++)
            {
                var item=Marshal.PtrToStructure<Item>(buffer+i*stride);
                if(item.Data.Status<=1 && Marshal.PtrToStringUni(item.Name) is string name)
                    rows[name.ToLowerInvariant()]=item.Data.Number;
            }
        }
        finally { Marshal.FreeHGlobal(buffer); }
        return rows;
    }

    readonly nint query;
    readonly Dictionary<string,nint> handles = new();
    public Counters()
    {
        if (PdhOpenQueryW(0,0,out query) != 0) return;
        void Add(string key, string path)
        {
            if (PdhAddEnglishCounterW(query,path,0,out var h)==0) handles[key]=h;
        }
        Add("in", @"\Memory\Pages Input/sec");
        Add("out", @"\Memory\Pages Output/sec");
        Add("cpu", @"\Processor(_Total)\% Processor Time");
        Add("disk", @"\PhysicalDisk(_Total)\Avg. Disk sec/Transfer");
        Add("dpc", @"\Processor(_Total)\% DPC Time");
        Add("standby", @"\Memory\Standby Cache Normal Priority Bytes");
        Add("core", @"\Memory\Standby Cache Core Bytes");
        Add("reserve", @"\Memory\Standby Cache Reserve Bytes");
        Add("dedicated", @"\GPU Adapter Memory(*)\Dedicated Usage");
        Add("shared", @"\GPU Adapter Memory(*)\Shared Usage");
        Add("engines", @"\GPU Engine(*)\Utilization Percentage");
        Add("local", @"\GPU Process Memory(*)\Local Usage");
        Add("processDedicated", @"\GPU Process Memory(*)\Dedicated Usage");
        Add("processCommit", @"\GPU Process Memory(*)\Total Committed");
        Add("nonlocal", @"\GPU Process Memory(*)\Shared Usage");
        Collect();
    }
    public bool Collect() => query!=0 && PdhCollectQueryData(query)==0;
    public double? Read(string key) =>
        handles.TryGetValue(key,out var h) && PdhGetFormattedCounterValue(h,0x200,0,out var v)==0 && v.Status<=1
            ? v.Number : null;
    public void Dispose() { if(query!=0) PdhCloseQuery(query); }
}
