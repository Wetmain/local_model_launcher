using System.Globalization;
using System.Text;

namespace LocalModelLauncher;

public sealed class LaunchValidationException : Exception
{
    public IReadOnlyList<string> Errors { get; }

    public LaunchValidationException(IReadOnlyList<string> errors)
        : base(string.Join(Environment.NewLine, errors))
    {
        Errors = errors;
    }
}

/// <summary>A problem that prevented a launched model from becoming ready.</summary>
public sealed class ModelStartupException : Exception
{
    public ModelStartupException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>Everything needed to start one model process and wait for it.</summary>
public sealed class LaunchPlan
{
    public string ServerPath { get; init; } = "";
    public string WorkingDirectory { get; init; } = "";
    public IReadOnlyList<string> Arguments { get; init; } = Array.Empty<string>();
    /// <summary>The exact command line passed to CreateProcess (argv[0] is the executable).</summary>
    public string NativeCommandLine { get; init; } = "";
    public string DisplayCommand { get; init; } = "";
    public string LogPath { get; init; } = "";
    public string HealthUrl { get; init; } = "";
    public string BrowserUrl { get; init; } = "";
    public int Port { get; init; }
    public string Host { get; init; } = "";
}

/// <summary>Builds llama-server arguments and validates each profile before launch.</summary>
public static class CommandBuilder
{
    public const string DefaultHost = "127.0.0.1";
    public const string DefaultPort = "8080";
    public const string ModelFilePlaceholder = "<模型文件>";
    public const string MmprojPlaceholder = "<mmproj 文件>";
    public const string HostPlaceholder = "<主机>";
    public const string PortPlaceholder = "<端口>";

    public static string CleanPathValue(string? value)
        => (value ?? "").Trim().Trim('"').Trim();

    public static bool TryParsePort(string? text, out int port)
    {
        port = 0;
        var value = (text ?? "").Trim();
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out port)
               && port is >= 1 and <= 65535;
    }

    /// <summary>Returns user-facing validation messages; an empty list means the profile can launch.</summary>
    public static List<string> Validate(
        ModelProfile profile,
        string? serverPath,
        IEnumerable<ModelProfile>? allModels = null)
    {
        var errors = new List<string>();
        var name = (profile.Name ?? "").Trim();
        if (name.Length == 0)
        {
            errors.Add("请填写模型名称。");
        }
        else if (allModels is not null &&
                 allModels.Any(other =>
                     !ReferenceEquals(other, profile) &&
                     string.Equals((other.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add("模型名称不能重复，请换一个名称。");
        }

        var directory = CleanPathValue(profile.Directory);
        var directoryExists = false;
        if (directory.Length == 0)
        {
            errors.Add("请填写或选择模型所在目录。");
        }
        else if (!Directory.Exists(directory))
        {
            errors.Add("模型目录不存在：" + directory);
        }
        else
        {
            directoryExists = true;
        }

        var modelFile = CleanPathValue(profile.ModelFile);
        if (modelFile.Length == 0)
        {
            errors.Add("请填写模型文件（.gguf）。");
        }
        else if (directoryExists)
        {
            var modelPath = ResolveModelPath(directory, modelFile);
            if (modelPath is null)
                errors.Add("模型文件路径格式不正确：" + modelFile);
            else if (!File.Exists(modelPath))
                errors.Add("模型文件不存在：" + modelPath);
        }

        var mmproj = CleanPathValue(profile.Mmproj);
        if (mmproj.Length > 0 && directoryExists)
        {
            var mmprojPath = ResolveModelPath(directory, mmproj);
            if (mmprojPath is null)
                errors.Add("mmproj 文件路径格式不正确：" + mmproj);
            else if (!File.Exists(mmprojPath))
                errors.Add("视觉投影文件（mmproj）不存在：" + mmprojPath);
        }

        var host = (profile.Host ?? "").Trim();
        if (host.Length == 0)
        {
            errors.Add("请填写主机地址（如 127.0.0.1）。");
        }
        else
        {
            var checkHost = TrimHostBrackets(host);
            if (checkHost.Contains("://", StringComparison.Ordinal) ||
                checkHost.Contains('/') ||
                checkHost.Any(char.IsWhiteSpace) ||
                Uri.CheckHostName(checkHost) == UriHostNameType.Unknown)
            {
                errors.Add("主机地址格式不正确，请填写 IP 或主机名（如 127.0.0.1）。");
            }
        }

        if (!TryParsePort(profile.Port, out _))
            errors.Add("端口必须是 1–65535 之间的整数。");

        var gpuLayers = (profile.GpuLayers ?? "").Trim();
        if (gpuLayers.Length > 0)
        {
            var autoOrAll = gpuLayers.Equals("auto", StringComparison.OrdinalIgnoreCase) ||
                            gpuLayers.Equals("all", StringComparison.OrdinalIgnoreCase);
            var numeric = int.TryParse(gpuLayers, NumberStyles.None, CultureInfo.InvariantCulture, out var layers) && layers >= 0;
            if (!autoOrAll && !numeric)
                errors.Add("GPU 层数（-ngl）请填写非负整数、auto 或 all；留空则不传 -ngl。");
        }

        var contextSize = (profile.ContextSize ?? "").Trim();
        if (contextSize.Length > 0 &&
            !(int.TryParse(contextSize, NumberStyles.None, CultureInfo.InvariantCulture, out var contextValue) && contextValue >= 0))
        {
            errors.Add("上下文长度（-c）请填写非负整数（如 8192）；留空则不传 -c。");
        }

        var parallelSlots = (profile.ParallelSlots ?? "").Trim();
        if (parallelSlots.Length > 0)
        {
            var valid = int.TryParse(parallelSlots, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var slots) &&
                        (slots == -1 || slots >= 1);
            if (!valid)
                errors.Add("并行槽位（-np）请填写 -1（自动）或正整数（如 1）；留空则不传 -np。");
        }

        var alias = profile.Alias ?? "";
        if (alias.Any(c => c is '\r' or '\n' or '\0'))
            errors.Add("别名不能包含换行符。");
        if ((profile.ExtraArgs ?? "").Contains('\0'))
            errors.Add("额外启动参数包含无效字符。");

        if (string.IsNullOrWhiteSpace(serverPath))
        {
            errors.Add("未设置 llama-server.exe 的路径，请在窗口顶部指定。");
        }
        else
        {
            var cleanedServerPath = CleanPathValue(serverPath);
            if (!File.Exists(cleanedServerPath))
                errors.Add("找不到 llama-server.exe：" + cleanedServerPath);
        }

        return errors;
    }

    /// <summary>Resolves a file field against the model directory; absolute paths are allowed too.</summary>
    public static string? ResolveModelPath(string directory, string value)
    {
        try
        {
            var cleaned = CleanPathValue(value);
            if (cleaned.Length == 0) return null;
            var baseDir = Path.GetFullPath(CleanPathValue(directory));
            return Path.GetFullPath(Path.IsPathFullyQualified(cleaned) ? cleaned : Path.Combine(baseDir, cleaned));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>Builds the actual (non-preview) argument list.</summary>
    public static List<string> BuildArguments(ModelProfile profile)
    {
        var args = new List<string>();
        args.Add("-m");
        args.Add(CleanPathValue(profile.ModelFile));

        var mmproj = CleanPathValue(profile.Mmproj);
        if (mmproj.Length > 0)
        {
            args.Add("--mmproj");
            args.Add(mmproj);
        }

        var alias = (profile.Alias ?? "").Trim();
        if (alias.Length > 0)
        {
            args.Add("--alias");
            args.Add(alias);
        }

        args.Add("--host");
        args.Add((profile.Host ?? "").Trim());
        args.Add("--port");
        args.Add((profile.Port ?? "").Trim());
        AppendExtraArguments(args, profile);
        return args;
    }

    /// <summary>Builds an argument list for the live command preview (empty fields become placeholders).</summary>
    public static List<string> BuildPreviewArguments(ModelProfile profile)
    {
        var args = new List<string>();
        var modelFile = CleanPathValue(profile.ModelFile);
        args.Add("-m");
        args.Add(modelFile.Length == 0 ? ModelFilePlaceholder : modelFile);

        var mmproj = CleanPathValue(profile.Mmproj);
        if (mmproj.Length > 0)
        {
            args.Add("--mmproj");
            args.Add(mmproj);
        }

        var alias = (profile.Alias ?? "").Trim();
        if (alias.Length > 0)
        {
            args.Add("--alias");
            args.Add(alias);
        }

        var host = (profile.Host ?? "").Trim();
        args.Add("--host");
        args.Add(host.Length == 0 ? HostPlaceholder : host);
        var port = (profile.Port ?? "").Trim();
        args.Add("--port");
        args.Add(port.Length == 0 ? PortPlaceholder : port);
        AppendExtraArguments(args, profile);
        return args;
    }

    /// <summary>
    /// Adds the split common options in a stable order, then any free-form extra arguments.
    /// Empty option fields are omitted entirely so llama-server keeps its own default.
    /// </summary>
    private static void AppendExtraArguments(List<string> args, ModelProfile profile)
    {
        var gpuLayers = (profile.GpuLayers ?? "").Trim();
        if (gpuLayers.Length > 0)
        {
            args.Add("-ngl");
            args.Add(gpuLayers);
        }

        var contextSize = (profile.ContextSize ?? "").Trim();
        if (contextSize.Length > 0)
        {
            args.Add("-c");
            args.Add(contextSize);
        }

        var parallelSlots = (profile.ParallelSlots ?? "").Trim();
        if (parallelSlots.Length > 0)
        {
            args.Add("-np");
            args.Add(parallelSlots);
        }

        if (profile.UseJinja)
            args.Add("--jinja");

        args.AddRange(CommandLineTools.SplitArguments(profile.ExtraArgs));
    }

    public static string BuildDisplayCommand(ModelProfile profile, string? serverPath = null)
    {
        var cleanedServerPath = CleanPathValue(serverPath);
        var exeName = cleanedServerPath.Length > 0
            ? Path.GetFileName(cleanedServerPath)
            : "llama-server";
        if (string.IsNullOrWhiteSpace(exeName))
            exeName = "llama-server";

        var arguments = BuildPreviewArguments(profile);
        return CommandLineTools.QuoteArgument(exeName) + " " + CommandLineTools.JoinArguments(arguments);
    }

    /// <summary>Converts any bind-all address into an address a local browser can actually reach.</summary>
    public static string NormalizeHostForUri(string? host)
    {
        var value = (host ?? "").Trim();
        value = TrimHostBrackets(value);
        if (value.Length == 0 || value == "0.0.0.0")
            return "127.0.0.1";
        if (value is "::" or "::0")
            return "[::1]";
        if (value.Contains(':') && !value.StartsWith('['))
            return "[" + value + "]";
        return value;
    }

    public static string BuildBrowserUrl(string? host, string? port)
    {
        var normalizedPort = TryParsePort(port, out var parsed) ? parsed.ToString(CultureInfo.InvariantCulture) : (port ?? "").Trim();
        return $"http://{NormalizeHostForUri(host)}:{normalizedPort}/";
    }

    /// <summary>Validates and builds the complete launch plan.</summary>
    public static LaunchPlan CreatePlan(
        ModelProfile profile,
        string serverPath,
        string logDirectory,
        IEnumerable<ModelProfile>? allModels = null)
    {
        var errors = Validate(profile, serverPath, allModels);
        if (errors.Count > 0)
            throw new LaunchValidationException(errors);

        var fullServerPath = Path.GetFullPath(CleanPathValue(serverPath));
        var fullWorkingDirectory = Path.GetFullPath(CleanPathValue(profile.Directory));
        var port = int.Parse((profile.Port ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture);
        var arguments = BuildArguments(profile);
        var previewArguments = BuildPreviewArguments(profile);
        var browserUrl = BuildBrowserUrl(profile.Host, profile.Port);
        var exeName = Path.GetFileName(fullServerPath);
        if (string.IsNullOrWhiteSpace(exeName)) exeName = "llama-server";

        var logPath = Path.Combine(logDirectory, BuildLogFileName(profile.Name));

        return new LaunchPlan
        {
            ServerPath = fullServerPath,
            WorkingDirectory = fullWorkingDirectory,
            Arguments = arguments,
            NativeCommandLine = CommandLineTools.QuoteArgument(fullServerPath) + " " + CommandLineTools.JoinArguments(arguments),
            DisplayCommand = CommandLineTools.QuoteArgument(exeName) + " " + CommandLineTools.JoinArguments(previewArguments),
            LogPath = logPath,
            HealthUrl = browserUrl + "health",
            BrowserUrl = browserUrl,
            Port = port,
            Host = (profile.Host ?? "").Trim(),
        };
    }

    private static string TrimHostBrackets(string value)
    {
        value = (value ?? "").Trim();
        if (value.Length >= 2 && value.StartsWith('[') && value.EndsWith(']'))
            value = value[1..^1];
        return value;
    }

    private static string BuildLogFileName(string? modelName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = (modelName ?? "").Trim();
        var sb = new StringBuilder();
        foreach (var c in name)
        {
            if (sb.Length >= 32) break;
            sb.Append(invalid.Contains(c) || char.IsWhiteSpace(c) ? '_' : c);
        }
        var safe = sb.ToString().Trim('_', '.');
        if (safe.Length == 0) safe = "model";
        return $"{safe}_{DateTime.Now:yyyyMMdd-HHmmss-fff}.log";
    }
}
