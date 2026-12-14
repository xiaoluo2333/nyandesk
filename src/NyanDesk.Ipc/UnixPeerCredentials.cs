using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace NyanDesk.Ipc;

/// <summary>
/// Reads kernel-provided peer credentials for a Unix domain socket via
/// <c>SO_PEERCRED</c>. Used to reject connections from unrelated local users
/// before any protocol data is processed.
/// </summary>
[SupportedOSPlatform("linux")]
internal static class UnixPeerCredentials
{
    private const int SolSocket = 1;
    private const int SoPeerCred = 17;

    [StructLayout(LayoutKind.Sequential)]
    private struct Ucred
    {
        public int ProcessId;
        public uint UserId;
        public uint GroupId;
    }

    [DllImport("libc", EntryPoint = "getsockopt", SetLastError = true)]
    private static extern int GetSockOpt(
        int socket,
        int level,
        int optionName,
        out Ucred optionValue,
        ref int optionLength);

    public static bool TryGet(SafeHandle socket, out uint userId, out uint groupId, out int processId)
    {
        userId = 0;
        groupId = 0;
        processId = 0;

        int length = Marshal.SizeOf<Ucred>();
        int fd = socket.DangerousGetHandle().ToInt32();
        if (GetSockOpt(fd, SolSocket, SoPeerCred, out Ucred credentials, ref length) != 0)
        {
            return false;
        }

        userId = credentials.UserId;
        groupId = credentials.GroupId;
        processId = credentials.ProcessId;
        return true;
    }

    /// <summary>Checks whether the peer is root, the same user, or in the allowed group.</summary>
    public static bool IsAllowed(uint peerUserId, uint peerGroupId, int peerProcessId, uint allowedGroupId)
    {
        uint self = UnixIdentity.GetEffectiveUserId();
        if (peerUserId == 0 || peerUserId == self)
        {
            return true;
        }

        if (allowedGroupId == 0 || peerProcessId <= 0)
        {
            return false;
        }

        if (peerGroupId == allowedGroupId)
        {
            return true;
        }

        return HasSupplementaryGroup(peerProcessId, allowedGroupId);
    }

    private static bool HasSupplementaryGroup(int processId, uint groupId)
    {
        string statusPath = $"/proc/{processId}/status";
        try
        {
            foreach (string line in File.ReadLines(statusPath))
            {
                if (!line.StartsWith("Groups:", StringComparison.Ordinal))
                {
                    continue;
                }

                string[] values = line["Groups:".Length..].Split(
                    ' ',
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                foreach (string value in values)
                {
                    if (uint.TryParse(value, out uint parsed) && parsed == groupId)
                    {
                        return true;
                    }
                }

                return false;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        return false;
    }
}
