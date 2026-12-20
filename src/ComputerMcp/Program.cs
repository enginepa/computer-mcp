using System.Text;

namespace ComputerMcp;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        Console.InputEncoding = new UTF8Encoding(false);
        Console.OutputEncoding = new UTF8Encoding(false);

        if (args.Contains("--probe", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine("{\"status\":\"ok\",\"version\":\"0.1.0\",\"mode\":\"probe\"}");
            return 0;
        }

        Console.Error.WriteLine("[ComputerMcp] Skeleton ready.");
        return 0;
    }
}
