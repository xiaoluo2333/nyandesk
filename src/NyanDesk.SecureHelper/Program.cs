namespace NyanDesk.SecureHelper;

/// <summary>
/// M1 placeholder for the future SYSTEM secure-desktop helper. It does not
/// request uiAccess, is not signed and is not installed or started in M1.
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        if (HasFlag(args, "--describe"))
        {
            PrintDescriptor();
            return 0;
        }

        PrintUsage();
        return 0;
    }

    private static void PrintDescriptor()
    {
        Console.WriteLine("name=NyanDesk.SecureHelper");
        Console.WriteLine("milestone=M1-placeholder");
        Console.WriteLine("secureDesktop=M5");
        Console.WriteLine("uiAccess=deferred");
        Console.WriteLine("signed=false");
        Console.WriteLine("installed=false");
        Console.WriteLine("implemented=false");
    }

    private static void PrintUsage()
    {
        Console.WriteLine("NyanDesk.SecureHelper (M1 placeholder)");
        Console.WriteLine("安全桌面采集/输入尚未实现；M1 不安装、不启动、不申请 uiAccess。");
        Console.WriteLine("用法: NyanDesk.SecureHelper.exe --describe | --help");
    }

    private static bool HasFlag(string[] args, string flag) =>
        args.Any(argument => string.Equals(argument, flag, StringComparison.OrdinalIgnoreCase));
}
