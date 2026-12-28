using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;

sealed class Sample
{
    public long Time;
    public double[] Readings = { -1, -1, -1 };
    public double Total, Available, Cache = -1;
    public string Engine = "";
    public string Percent(int i) { return Readings[i] < 0 ? "\u2014" : Math.Round(Readings[i]) + "%"; }
}

sealed class Metrics : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct Status
    {
        public uint Length, Load;
        public ulong Total, Available, TotalPage, FreePage, TotalVirtual, FreeVirtual, Extra;
    }
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Status memory);
    [DllImport("pdh.dll", CharSet=CharSet.Unicode)] static extern uint PdhOpenQuery(string source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet=CharSet.Unicode)] static extern uint PdhAddEnglishCounter(IntPtr query, string name, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);
    [DllImport("pdh.dll", CharSet=CharSet.Unicode)] static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref int size, out int count, IntPtr buffer);
    [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out Value result);
    [StructLayout(LayoutKind.Explicit)]
    struct Value
    {
        [FieldOffset(0)] public uint Status;
        [FieldOffset(8)] public long Bytes;
    }
    static readonly IntPtr Zero = IntPtr.Zero;
    IntPtr query, gpu, cache, buffer;
    int size, misses;
    ulong lastIdle, lastTotal;
    long retry;
    public readonly Stopwatch Clock = Stopwatch.StartNew();
    readonly Dictionary<string,double> groups = new Dictionary<string,double>();
    public readonly List<Sample> History = new List<Sample>(66);
    public Sample Current = new Sample();

    public void Dispose()
    {
        if (query != Zero) PdhCloseQuery(query);
        if (buffer != Zero) Marshal.FreeHGlobal(buffer);
        query = gpu = cache = buffer = Zero;
        size = misses = 0;
    }
    void ReadGpu(Sample s)
    {
        if (gpu == Zero) return;
        int count = 0;
        for (int tries=0; tries<3; tries++)
        {
            int needed = size;
            uint code = PdhGetFormattedCounterArray(gpu, 0x200, ref needed, out count, buffer);
            if (code == 0) break;
            if (code != 0x800007d2 || needed <= 0 || needed > 16777216 || tries==2) return;
            if (buffer != Zero) Marshal.FreeHGlobal(buffer);
            buffer = Zero;
            size = needed + 8192;
            buffer = Marshal.AllocHGlobal(size);
        }
        groups.Clear();
        // PDH_FMT_COUNTERVALUE_ITEM_W is 24 bytes on x64. Read only active
        // instance names, keeping adapter and engine IDs but dropping the PID.
        for (int i=0; i<count && i<size/24; i++)
        {
            IntPtr p = IntPtr.Add(buffer,24*i);
            if ((uint)Marshal.ReadInt32(p,8)>1) continue;
            if (s.Readings[2]<0) s.Readings[2]=0;
            double n = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(p,16));
            if (!(n>0)) continue;
            string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(p));
            if (name==null) continue;
            int a=name.IndexOf("luid_",StringComparison.Ordinal);
            if (a<0) continue;
            int b=name.IndexOf('#',a);
            string key = name.Substring(a,(b<0?name.Length:b)-a);
            double sum;
            groups.TryGetValue(key,out sum);
            groups[key]=sum+=n;
            if (sum>s.Readings[2])
            {
                s.Readings[2]=Math.Min(100,sum);
                int tag=key.IndexOf("engtype_",StringComparison.Ordinal);
                s.Engine=tag<0?"":key.Substring(tag+8);
            }
        }
    }
    public static double AvailableMiB()
    {
        var status=new Status { Length=64 };
        return GlobalMemoryStatusEx(ref status)?status.Available/1048576.0:Double.NaN;
    }
    public void Read()
    {
        var s = new Sample { Time=Clock.ElapsedMilliseconds };
        ulong idle, kernel, user;
        if (GetSystemTimes(out idle,out kernel,out user))
        {
            ulong total=kernel+user;
            if (lastTotal>0 && total>lastTotal && idle>=lastIdle)
                s.Readings[0]=Math.Max(0,100*(1.0-(idle-lastIdle)/(double)(total-lastTotal)));
            lastTotal=total; lastIdle=idle;
        }
        var m = new Status { Length=64 };
        if (GlobalMemoryStatusEx(ref m) && m.Total>0)
        {
            s.Total=m.Total/1073741824.0;
            s.Available=m.Available/1073741824.0;
            s.Readings[1]=100*(1-s.Available/s.Total);
        }
        if (query==Zero && s.Time>=retry)
        {
            retry=s.Time+60000;
            if (PdhOpenQuery(null,Zero,out query)==0)
            {
                if (PdhAddEnglishCounter(query,@"\GPU Engine(*)\Utilization Percentage",Zero,out gpu)!=0) gpu=Zero;
                if (PdhAddEnglishCounter(query,@"\Memory\System Cache Resident Bytes",Zero,out cache)!=0) cache=Zero;
            }
        }
        if (query!=Zero)
        {
            if (PdhCollectQueryData(query)==0)
            {
                ReadGpu(s);
                Value v;
                if (cache!=Zero && PdhGetFormattedCounterValue(cache,0x400,Zero,out v)==0 && v.Status<=1)
                    s.Cache=v.Bytes/1048576.0;
            }
            if (s.Readings[2]>=0) misses=0;
            else if (++misses>4 && s.Time>=retry) Dispose();
        }
        History.Add(s);
        while (History.Count>65 || History[0].Time+60000<s.Time) History.RemoveAt(0);
        Current=s;
    }
}

