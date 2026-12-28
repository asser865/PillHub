// The sound of a prayer notice: the pill's own, not one of Windows, made by tools\make-sound.ps1.
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

static class Chime
{
    static IntPtr held; // Windows reads it while it plays, so it stays where it is

    public static void Play()
    {
        if (held == IntPtr.Zero) held = Load();
        // beside the program, from memory, at the volume of the system's sounds, and nothing else when it cannot
        if (held != IntPtr.Zero) Native.PlaySound(held, IntPtr.Zero, 0x0001 | 0x0002 | 0x0004 | 0x00200000);
    }

    static IntPtr Load()
    {
        using (var from = Assembly.GetExecutingAssembly().GetManifestResourceStream("chime.wav"))
        {
            if (from == null) return IntPtr.Zero; // only in a test, which is built without it
            var all = new MemoryStream();
            from.CopyTo(all);
            var data = all.ToArray();
            var place = Marshal.AllocHGlobal(data.Length);
            Marshal.Copy(data, 0, place, data.Length);
            return place;
        }
    }
}
