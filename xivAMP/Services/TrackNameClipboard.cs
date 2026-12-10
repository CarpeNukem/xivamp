using System.ComponentModel;
using System.Runtime.InteropServices;

namespace xivAMP.Services;

internal static class TrackNameClipboard
{
    private const uint UnicodeText = 13;
    private const uint Movable = 0x0002;

    // False means another process may hold the clipboard. The caller retries on a later frame.
    public static unsafe bool TryWrite(nint owner, string text)
    {
        if (owner == 0)
            throw new InvalidOperationException("The game window is unavailable.");
        if (!OpenClipboard(owner))
            return false;

        nint memory = 0;
        try
        {
            memory = GlobalAlloc(Movable, checked(((nuint)text.Length + 1) * sizeof(char)));
            if (memory == 0)
                throw new Win32Exception();

            var data = GlobalLock(memory);
            if (data == 0)
                throw new Win32Exception();
            try
            {
                var buffer = new Span<char>((void*)data, text.Length + 1);
                text.AsSpan().CopyTo(buffer);
                buffer[^1] = '\0';
            }
            finally
            {
                GlobalUnlock(memory);
            }

            if (!EmptyClipboard() || SetClipboardData(UnicodeText, memory) == 0)
                throw new Win32Exception();
            memory = 0; // Windows owns the handle after a successful transfer.

            var stored = GetClipboardData(UnicodeText);
            if (stored == 0)
                throw new Win32Exception();
            var pointer = GlobalLock(stored);
            if (pointer == 0)
                throw new Win32Exception();
            try
            {
                if (!string.Equals(Marshal.PtrToStringUni(pointer), text, StringComparison.Ordinal))
                    throw new InvalidOperationException("The clipboard did not retain the full selection.");
            }
            finally
            {
                GlobalUnlock(stored);
            }
        }
        finally
        {
            if (memory != 0)
                GlobalFree(memory);
            CloseClipboard();
        }
        return true;
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetClipboardData(uint format, nint memory);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint GetClipboardData(uint format);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll")] private static extern nint GlobalFree(nint memory);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint memory);
}
