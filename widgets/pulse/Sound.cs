// Which programs are playing sound right now. Boost leaves those alone, or the music could stutter.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

static class Sound
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class DeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int states, out IDevices devices); }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevices { [PreserveSig] int GetCount(out int count); [PreserveSig] int Item(int index, out IDevice device); }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice { [PreserveSig] int Activate(ref Guid kind, int where, IntPtr more, [MarshalAs(UnmanagedType.IUnknown)] out object made); }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessionManager
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr guid, int flags, out IntPtr control);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr guid, int flags, out IntPtr volume);
        [PreserveSig] int GetSessionEnumerator(out ISessions sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessions { [PreserveSig] int GetCount(out int count); [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session); }

    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISession
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr name);
        [PreserveSig] int SetDisplayName(IntPtr name, IntPtr context);
        [PreserveSig] int GetIconPath(out IntPtr path);
        [PreserveSig] int SetIconPath(IntPtr path, IntPtr context);
        [PreserveSig] int GetGroupingParam(out Guid group);
        [PreserveSig] int SetGroupingParam(IntPtr group, IntPtr context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr n);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr n);
        [PreserveSig] int GetSessionIdentifier(out IntPtr id);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
        [PreserveSig] int GetProcessId(out int id);
    }

    // Null when Windows does not say; then nobody knows whether something plays.
    public static HashSet<int> Playing()
    {
        var ids = new HashSet<int>();
        var made = new List<object>(); // everything to give back at the end
        try
        {
            var all = (IDeviceEnumerator)new DeviceEnumerator();
            made.Add(all);
            IDevices devices;
            int count;
            if (all.EnumAudioEndpoints(0, 1, out devices) != 0 || devices == null) return null; // that play, and are connected
            made.Add(devices);
            devices.GetCount(out count);
            for (int i = 0; i < count; i++)
            {
                IDevice device;
                object manager;
                Guid kind = typeof(ISessionManager).GUID;
                if (devices.Item(i, out device) != 0 || device == null) continue;
                made.Add(device);
                if (device.Activate(ref kind, 23, IntPtr.Zero, out manager) != 0 || manager == null) continue;
                made.Add(manager);
                ISessions sessions;
                int n;
                if (((ISessionManager)manager).GetSessionEnumerator(out sessions) != 0 || sessions == null) continue;
                made.Add(sessions);
                sessions.GetCount(out n);
                for (int j = 0; j < n; j++)
                {
                    object one;
                    int state, id;
                    if (sessions.GetSession(j, out one) != 0 || one == null) continue;
                    made.Add(one);
                    var session = one as ISession;
                    if (session != null && session.GetState(out state) == 0 && state == 1 && session.GetProcessId(out id) == 0 && id != 0) ids.Add(id);
                }
            }
            return ids;
        }
        catch (COMException e) { Log.Write(e); return null; }
        catch (InvalidCastException e) { Log.Write(e); return null; }
        finally { foreach (var thing in made) Marshal.ReleaseComObject(thing); }
    }
}
