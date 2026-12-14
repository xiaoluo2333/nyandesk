using System.Runtime.InteropServices;

namespace NyanDesk.Ipc;

/// <summary>Minimal libc identity helpers used by the Unix socket transport.</summary>
internal static class UnixIdentity
{
    [DllImport("libc", EntryPoint = "geteuid")]
    private static extern uint GetEuid();

    [DllImport("libc", EntryPoint = "getegid")]
    private static extern uint GetEgid();

    [DllImport("libc", EntryPoint = "chown", CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern int Chown(string path, int owner, int group);

    public static bool IsEffectiveRoot() => !OperatingSystem.IsWindows() && GetEuid() == 0;

    public static uint GetEffectiveUserId() => OperatingSystem.IsWindows() ? 0 : GetEuid();

    public static uint GetEffectiveGroupId() => OperatingSystem.IsWindows() ? 0 : GetEgid();

    /// <summary>Changes the group of the socket file so a service group can connect.</summary>
    public static bool TrySetGroup(string path, uint groupId)
    {
        if (OperatingSystem.IsWindows())
        {
            return false;
        }

        return Chown(path, owner: -1, group: unchecked((int)groupId)) == 0;
    }
}
