using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

// One click, one pass. No services, drivers, page-list commands or privilege changes.
sealed class Boost : IDisposable
{
    const int QueryLimitedInformation = 0x1000, SetQuota = 0x100;
    const long MiB = 1024*1024;
    const int Cap = 12;
    // Only ordinary desktop applications in this session. Exclude every
    // process in the foreground app family and skip recently busy processes.
    static readonly HashSet<string> Allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "chrome","msedge","firefox","brave","opera","vivaldi","thunderbird",
        "Code","WINWORD","EXCEL","POWERPNT","AcroRd32","Slack","Discord",
        "WhatsApp.Root","WhatsApp","ChatGPT","claude","Spotify","Telegram"
    };

    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out int pid);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern SafeProcessHandle OpenProcess(int rights,bool inherit,int pid);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool GetProcessTimes(SafeProcessHandle process,
        out long created,out long exit,out long kernel,out long user);
    [DllImport("advapi32.dll")] static extern bool OpenProcessToken(SafeProcessHandle process,int rights,out SafeAccessTokenHandle token);
    [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(SafeProcessHandle process);
    [DllImport("psapi.dll",EntryPoint="EmptyWorkingSet")] static extern bool TrimSelf(IntPtr process);

    sealed class Candidate {
        public string Name;
        public long Cpu, Size;
        public SafeProcessHandle Handle;
    }
    readonly List<Candidate> candidates=new List<Candidate>();
    readonly Dictionary<int,string> names=new Dictionary<int,string>();
    readonly HashSet<string> done=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public int Apps {get{return done.Count;}}
    public int Processes;
    public bool Self;

    readonly HashSet<string> excluded=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public int Candidates { get {return candidates.Count;} }
    public static int ForegroundPid()
    {
        int pid;
        GetWindowThreadProcessId(Native.GetForegroundWindow(),out pid);
        return pid;
    }
    void Exclude(int pid)
    {
        string name;
        if(names.TryGetValue(pid,out name)) excluded.Add(name);
    }
    static long CpuTime(SafeProcessHandle h)
    {
        long created,exit,kernel,user;
        return GetProcessTimes(h,out created,out exit,out kernel,out user)?kernel+user:-1;
    }
    static bool SameOwner(SafeProcessHandle h,SecurityIdentifier owner)
    {
        SafeAccessTokenHandle token;
        if(!OpenProcessToken(h,8,out token)) return false; // TOKEN_QUERY only
        using(token)
        using(var identity=new WindowsIdentity(token.DangerousGetHandle()))
            return owner.Equals(identity.User);
    }

    public void Begin(int previousForeground)
    {
        int session;
        using(var self=Process.GetCurrentProcess()) session=self.SessionId;
        var sizes=new Dictionary<int,long>();
        foreach(var p in Process.GetProcesses())
        using(p)
        {
            try {
                if(p.SessionId!=session || !Allowed.Contains(p.ProcessName)) continue;
                names[p.Id]=p.ProcessName;
                sizes[p.Id]=p.WorkingSet64;
            } catch(InvalidOperationException) {} catch(System.ComponentModel.Win32Exception) {}
        }
        Exclude(previousForeground);
        Exclude(ForegroundPid());
        using(var me=WindowsIdentity.GetCurrent())
        foreach(var item in names)
        {
            if(excluded.Contains(item.Value) || sizes[item.Key]<64*MiB) continue;
            SafeProcessHandle handle=OpenProcess(QueryLimitedInformation|SetQuota,false,item.Key);
            try {
                if(handle.IsInvalid || !SameOwner(handle,me.User)) continue;
                long cpu=CpuTime(handle);
                if(cpu<0) continue;
                candidates.Add(new Candidate {Name=item.Value,Cpu=cpu,Handle=handle,Size=sizes[item.Key]});
                handle=null; // kept open until the second observation to prevent PID reuse
            }
            catch(System.Security.SecurityException) {}
            catch(ArgumentException) {}
            finally {if(handle!=null) handle.Dispose();}
        }
        candidates.Sort(delegate(Candidate a,Candidate b){return b.Size.CompareTo(a.Size);});
    }
    public void Apply()
    {
        Exclude(ForegroundPid());
        foreach(var c in candidates)
        {
            if(Processes>=Cap) break;
            if(excluded.Contains(c.Name)) continue;
            long cpu=CpuTime(c.Handle);
            if(cpu<c.Cpu || cpu-c.Cpu>TimeSpan.TicksPerMillisecond*16) continue;
            if(EmptyWorkingSet(c.Handle)) {Processes++;done.Add(c.Name);}
        }
        Self=TrimSelf(GetCurrentProcess());
    }
    public void Dispose()
    {
        foreach(var c in candidates) c.Handle.Dispose();
        candidates.Clear();
    }
}

