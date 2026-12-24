using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace LocalModelLauncher;

/// <summary>Windows command-line quoting and parsing helpers.</summary>
public static class CommandLineTools
{
    /// <summary>Quotes a single argument using the Windows CommandLineToArgvW conventions.</summary>
    public static string QuoteArgument(string? argument)
    {
        argument ??= "";
        if (argument.Length == 0)
            return "\"\"";

        var needsQuotes = false;
        foreach (var c in argument)
        {
            if (char.IsWhiteSpace(c) || c == '"')
            {
                needsQuotes = true;
                break;
            }
        }
        if (!needsQuotes)
            return argument;

        var sb = new StringBuilder();
        sb.Append('"');
        var backslashes = 0;
        foreach (var c in argument)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }
            if (c == '"')
            {
                sb.Append('\\', backslashes * 2 + 1);
                sb.Append('"');
                backslashes = 0;
                continue;
            }
            if (backslashes > 0)
            {
                sb.Append('\\', backslashes);
                backslashes = 0;
            }
            sb.Append(c);
        }
        if (backslashes > 0)
            sb.Append('\\', backslashes * 2);
        sb.Append('"');
        return sb.ToString();
    }

    /// <summary>Joins arguments into a Windows command line.</summary>
    public static string JoinArguments(IEnumerable<string> arguments)
        => string.Join(" ", arguments.Select(QuoteArgument));

    /// <summary>Splits a string the same way the C runtime / CommandLineToArgvW splits arguments.</summary>
    public static IReadOnlyList<string> SplitArguments(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
            return Array.Empty<string>();

        // A dummy executable name makes CommandLineToArgvW apply its normal (non-argv[0]) rules
        // to every token the user typed into the "extra arguments" box.
        var argv = CommandLineToArgvW("launcher " + commandLine, out var count);
        if (argv == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "无法解析额外启动参数。");
        try
        {
            var result = new List<string>(Math.Max(0, count - 1));
            for (var i = 1; i < count; i++)
            {
                var ptr = Marshal.ReadIntPtr(argv, i * IntPtr.Size);
                result.Add(Marshal.PtrToStringUni(ptr) ?? "");
            }
            return result;
        }
        finally
        {
            LocalFree(argv);
        }
    }

    [DllImport("shell32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr CommandLineToArgvW(string lpCmdLine, out int pNumArgs);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
