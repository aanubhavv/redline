using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Redline.Hardware;

namespace Redline;

/// <summary>What to use while a game runs. Null means leave that setting alone.</summary>
public sealed class GameProfile
{
    public string Name { get; set; } = "";
    public string Exe { get; set; } = "";
    public PowerMode? Power { get; set; }
    public FanChoice? Fan { get; set; }
    public KeyboardSettings? Keyboard { get; set; }
}

/// <summary>What a game profile changed, kept on disk so it can be undone even after a crash.</summary>
public sealed record BeforeGame(PowerMode? Power, PowerMode? PowerSet, KeyboardSettings? Keyboard, KeyboardSettings? KeyboardSet);

static class GameWatcher
{
    /// <summary>The first listed game that is running, compared by its full path.</summary>
    public static GameProfile? FindRunning(IReadOnlyList<GameProfile> games)
    {
        if (games.Count == 0) return null;
        var byName = games.ToLookup(g => Path.GetFileNameWithoutExtension(g.Exe), StringComparer.OrdinalIgnoreCase);
        GameProfile? found = null;
        foreach (var process in Process.GetProcesses())
            using (process)
            {
                if (found is not null || !byName.Contains(process.ProcessName)) continue;
                string? path = PathOf(process.Id);
                // Some anti-cheat systems hide the path; the name alone has to do then.
                found = byName[process.ProcessName].FirstOrDefault(g => path is null || string.Equals(g.Exe, path, StringComparison.OrdinalIgnoreCase));
            }
        return found;
    }

    static string? PathOf(int id)
    {
        const uint queryLimited = 0x1000;
        nint process = OpenProcess(queryLimited, false, id);
        if (process == 0) return null;
        try
        {
            var path = new StringBuilder(1024);
            int size = path.Capacity;
            return QueryFullProcessImageNameW(process, 0, path, ref size) ? path.ToString() : null;
        }
        finally { CloseHandle(process); }
    }

    [DllImport("kernel32.dll")] static extern nint OpenProcess(uint access, bool inherit, int id);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(nint process, uint flags, StringBuilder path, ref int size);
}
