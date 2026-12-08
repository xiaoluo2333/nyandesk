namespace NyanDesk.Agent;

/// <summary>
/// M1 placeholder for the future user-session agent. It deliberately does not
/// capture the screen, inject input, or run as a background daemon.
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
        Console.WriteLine("name=NyanDesk.Agent");
        Console.WriteLine("milestone=M1-placeholder");
        Console.WriteLine("capture=M2");
        Console.WriteLine("input=M3");
        Console.WriteLine("uiAccess=deferred");
        Console.WriteLine("autoStart=false");
        Console.WriteLine("implemented=false");
    }

    private static void PrintUsage()
    {
        Console.WriteLine("NyanDesk.Agent (M1 placeholder)");
        Console.WriteLine("采集与输入尚未实现；M1 不会由服务启动，也不申请 uiAccess。");
        Console.WriteLine("用法: NyanDesk.Agent.exe --describe | --help");
    }

    private static bool HasFlag(string[] args, string flag) =>
        args.Any(argument => string.Equals(argument, flag, StringComparison.OrdinalIgnoreCase));
}
