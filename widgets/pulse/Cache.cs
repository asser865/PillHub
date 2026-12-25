using System;
using System.Runtime.InteropServices;
using System.Security.Principal;

// Runs once in a separate UAC-approved instance. Does not open other apps,
// enumerate processes, change cache limits, or touch anything on disk.
static class FileCache
{
    [StructLayout(LayoutKind.Sequential)]
    struct Privileges { public uint Count, Low; public int High; public uint Attributes; }
    [DllImport("advapi32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool LookupPrivilegeValue(string machine,string name,out long luid);
    [DllImport("advapi32.dll", SetLastError=true)]
    static extern bool AdjustTokenPrivileges(IntPtr token,bool disableAll,ref Privileges privileges,int length,IntPtr previous,IntPtr returned);
    [DllImport("kernel32.dll", SetLastError=true)]
    static extern bool SetSystemFileCacheSize(IntPtr min,IntPtr max,uint flags);
    public static int Flush()
    {
        using (WindowsIdentity identity=WindowsIdentity.GetCurrent(TokenAccessLevels.AdjustPrivileges | TokenAccessLevels.Query))
        {
            long id;
            if (!LookupPrivilegeValue(null,"SeIncreaseQuotaPrivilege",out id)) return Marshal.GetLastWin32Error();
            var p = new Privileges {Count=1, Low=(uint)id, High=(int)(id>>32),Attributes=2};
            bool ok=AdjustTokenPrivileges(identity.Token,false,ref p,0,IntPtr.Zero,IntPtr.Zero);
            int error=Marshal.GetLastWin32Error();
            if (!ok || error!=0) return error==0?1314:error;
            return SetSystemFileCacheSize(new IntPtr(-1),new IntPtr(-1),0)?0:Marshal.GetLastWin32Error();
        }
    }
}
