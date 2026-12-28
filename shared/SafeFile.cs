// Writing a small file so that it is never found half written, not even when the power goes: the new one is whole on the
// disk before it takes the place of the old one.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

static class SafeFile
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool MoveFileEx(string from, string to, int how);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint how, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetFileInformationByHandle(SafeFileHandle file, int what, byte[] data, int size);

    // Puts the new file in the place of the old one, if there is one, in a single step. When it cannot be done, the old file
    // stays as it was, the new one goes, and the caller hears why.
    internal static void Swap(string fresh, string path)
    {
        for (int tries = 1; ; tries++)
        {
            int error = Rename(fresh, path);
            if (error == 0) return;
            // somebody is reading or writing it, such as the hub or an antivirus program; that takes a moment
            if (tries < 8 && (error == 5 || error == 32 || error == 33)) { Thread.Sleep(10 * tries); continue; }
            File.Delete(fresh);
            throw new IOException("\"" + Path.GetFileName(path) + "\" could not be written. " + new Win32Exception(error).Message);
        }
    }

    // The others that Windows has are worse. File.Replace does it with a helper file, "name~RF1a2b3c.TMP", and sometimes leaves
    // that behind. MoveFileEx is refused while anybody has the old one open. This one goes on: who reads the old one keeps it.
    static int Rename(string from, string to)
    {
        int error;
        using (var file = CreateFile(from, 0x110000, 7, IntPtr.Zero, 3, 0, IntPtr.Zero)) // to rename it, and others may use it too
        {
            if (file.IsInvalid) return Marshal.GetLastWin32Error();
            byte[] name = Encoding.Unicode.GetBytes(Path.GetFullPath(to));
            int at = 2 * IntPtr.Size; // FILE_RENAME_INFO: how, a folder that is not used, the length of the name, the name
            var data = new byte[at + 4 + name.Length + 2];
            data[0] = 1 | 2; // over the old one, also when it is open
            BitConverter.GetBytes(name.Length).CopyTo(data, at);
            name.CopyTo(data, at + 4);
            if (SetFileInformationByHandle(file, 22, data, data.Length)) return 0;
            error = Marshal.GetLastWin32Error();
        }
        if (error != 1 && error != 50 && error != 87) return error;
        return MoveFileEx(from, to, 1) ? 0 : Marshal.GetLastWin32Error(); // a disk or a Windows that does not know it
    }

    // Who has just put a new file in place may hold it for a moment yet, to rename it. A reader has to let that be, or it
    // cannot open the file.
    public static string ReadText(string path)
    {
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        using (var reader = new StreamReader(stream, Encoding.UTF8))
            return reader.ReadToEnd();
    }

    // Hold the same lock in the hub and the pill across a read, a merge and the final swap.
    // Only taken when saving, never while drawing or waiting for another process to close.
    public static void Edit(string path, Action change)
    {
        uint id = 0;
        foreach (char c in Path.GetFullPath(path).ToUpperInvariant()) id = unchecked(id * 31 + c);
        using (var gate = new Mutex(false, @"Local\PillHub.Settings." + id.ToString("X8")))
        {
            try { if (!gate.WaitOne(2000)) throw new IOException("Settings are busy. Try again."); }
            catch (AbandonedMutexException) { /* We own it now. The last completed swap is still whole. */ }
            try { change(); }
            finally { gate.ReleaseMutex(); }
        }
    }

    // A placement save must not put old options back while a hub change is on its way.
    public static void WritePosition(string path, List<string> lines, bool inHub)
    {
        if (!inHub) { Write(path, lines); return; }
        Edit(path, delegate
        {
            var merged = new List<string>();
            foreach (string line in lines) if (Position(line)) merged.Add(line);
            if (File.Exists(path))
            {
                foreach (string line in File.ReadAllLines(path)) if (!Position(line)) merged.Add(line);
            }
            else foreach (string line in lines) if (!Position(line)) merged.Add(line);
            Write(path, merged);
        });
    }

    static bool Position(string line)
    {
        int eq = line.IndexOf('=');
        if (eq < 1) return false;
        switch (line.Substring(0, eq).Trim().ToLowerInvariant())
        {
            case "locked": case "taskbar": case "dock": case "position": case "host": case "x": case "stack": case "turn": case "quiet": return true;
            default: return false;
        }
    }

    public static void Write(string path, IEnumerable<string> lines)
    {
        string fresh; // a name of its own: the hub or the panel of the same pill may be saving too
        using (var self = Process.GetCurrentProcess()) fresh = path + "." + self.Id + ".new";
        using (var file = new FileStream(fresh, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var text = new StreamWriter(file, new UTF8Encoding(false));
            foreach (var line in lines) text.WriteLine(line);
            text.Flush();
            file.Flush(true);
        }
        Swap(fresh, path);
        Tidy(path);
    }

    // A program that was ended in the middle of writing leaves its half behind.
    static void Tidy(string path)
    {
        try
        {
            foreach (string left in Directory.GetFiles(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFileName(path) + ".*.new"))
                if (DateTime.UtcNow - File.GetLastWriteTimeUtc(left) > TimeSpan.FromMinutes(1)) File.Delete(left);
        }
        catch (IOException) { } // next time
        catch (UnauthorizedAccessException) { }
    }
}
