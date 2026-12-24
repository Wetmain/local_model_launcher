using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using LocalModelLauncher;

namespace Launcher.Tests;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static async Task<int> Main(string[] args)
    {
        if (args.Contains("--fake-server"))
        {
            await FakeServer.RunAsync(args);
            return 0;
        }

        Console.OutputEncoding = Encoding.UTF8;
        Console.WriteLine("LocalModelLauncher tests");

        await Run("QuoteArgument / SplitArguments round-trip", TestQuoting);
        await Run("extra argument parsing", TestExtraArgumentParsing);
        await Run("launch plan for a multimodal profile", TestBuildPlan);
        await Run("optional arguments are omitted", TestOptionalArguments);
        await Run("profile validation and duplicate names", TestValidation);
        await Run("URL normalization for bind-all hosts", TestUrlNormalization);
        await Run("config save / load / corrupt backup", TestConfigStore);
        await Run("legacy config migration to remark and split options", TestLegacyConfigMigration);
        await Run("detached process + health polling + stop (fake llama-server)", TestProcessLifecycle);
        await Run("early process exit is reported as startup failure", TestEarlyExit);
        await Run("startup cancellation is observed", TestCancellation);

        Console.WriteLine();
        Console.WriteLine($"RESULT: passed={_passed} failed={_failed}");
        return _failed == 0 ? 0 : 1;
    }

    private static async Task Run(string name, Func<Task> body)
    {
        try
        {
            await body();
            _passed++;
            Console.WriteLine($"PASS  {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"FAIL  {name}");
            Console.WriteLine("      " + ex.Message.Replace("\n", "\n      "));
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"{what}: expected <{expected}>, got <{actual}>");
    }

    private static Task TestQuoting()
    {
        var cases = new[]
        {
            "simple",
            "with space",
            @"C:\Program Files\llama.cpp\llama-server.exe",
            @"C:\path with trailing\",
            "a\"b",
            "",
            @"back\\slashes and space",
            "--chat-template",
            "参数 带有中文 和 空格",
            "a\tb",
        };

        foreach (var value in cases)
        {
            var quoted = CommandLineTools.QuoteArgument(value);
            var parsed = CommandLineTools.SplitArguments(quoted);
            Equal(1, parsed.Count, $"token count for {value}");
            Equal(value, parsed[0], $"round-trip for {value}");
        }

        Equal("plain", CommandLineTools.QuoteArgument("plain"), "no quotes for a plain token");
        Equal("\"\"", CommandLineTools.QuoteArgument(""), "empty token is represented by two quotes");
        return Task.CompletedTask;
    }

    private static Task TestExtraArgumentParsing()
    {
        var tokens = CommandLineTools.SplitArguments("-ngl 24 -c 8192 -np 1 --jinja");
        Equal("-ngl 24 -c 8192 -np 1 --jinja", string.Join(' ', tokens), "basic extra arguments");

        tokens = CommandLineTools.SplitArguments("--chat-template \"a b\" --flag");
        Equal(3, tokens.Count, "quoted arg token count");
        Equal("--chat-template", tokens[0], "token 0");
        Equal("a b", tokens[1], "quoted token value");
        Equal("--flag", tokens[2], "token 2");

        tokens = CommandLineTools.SplitArguments("--note \"a \\\"quoted\\\" word\"");
        Equal(2, tokens.Count, "escaped quote token count");
        Equal("a \"quoted\" word", tokens[1], "escaped quotes are preserved");

        tokens = CommandLineTools.SplitArguments("--empty \"\" tail");
        Equal(3, tokens.Count, "empty quoted token count");
        Equal("", tokens[1], "empty quoted token");
        return Task.CompletedTask;
    }

    private static Task TestBuildPlan()
    {
        using var temp = new TempDir();
        var profile = CreateValidProfile(temp.Root);
        var fakeServer = Path.Combine(temp.Root, "server dir", "llama-server.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(fakeServer)!);
        File.WriteAllText(fakeServer, "placeholder");
        var logDir = Path.Combine(temp.Root, "logs");

        var plan = CommandBuilder.CreatePlan(profile, fakeServer, logDir);
        var expectedPrefix = new[]
        {
            "-m", "model file.gguf", "--mmproj", "mmproj file.gguf", "--alias", "test alias",
            "--host", "127.0.0.1", "--port", "18080", "-ngl", "24", "-c", "8192", "-np", "1",
            "--jinja", "--chat-template", "a b",
        };
        Equal(expectedPrefix.Length, plan.Arguments.Count, "argument count");
        for (var i = 0; i < expectedPrefix.Length; i++)
            Equal(expectedPrefix[i], plan.Arguments[i], $"argument {i}");
        Equal(Path.GetFullPath(fakeServer), plan.ServerPath, "server full path");
        Equal(Path.GetFullPath(profile.Directory), plan.WorkingDirectory, "working directory");
        Equal("http://127.0.0.1:18080/", plan.BrowserUrl, "browser URL");
        Equal("http://127.0.0.1:18080/health", plan.HealthUrl, "health URL");
        Check(plan.NativeCommandLine.StartsWith('"' + Path.GetFullPath(fakeServer) + '"'), "native command should quote the exe path");
        Check(plan.NativeCommandLine.Contains("\"test alias\""), "native command should quote values with spaces");
        Check(plan.NativeCommandLine.Contains("\"a b\""), "quoted extra args should stay one token");
        Check(plan.DisplayCommand.Contains("llama-server.exe -m \"model file.gguf\""), "preview command: " + plan.DisplayCommand);
        Check(plan.LogPath.StartsWith(Path.GetFullPath(logDir), StringComparison.OrdinalIgnoreCase), "log path under log dir");
        Check(plan.LogPath.EndsWith(".log", StringComparison.OrdinalIgnoreCase), "log extension");
        return Task.CompletedTask;
    }

    private static Task TestOptionalArguments()
    {
        using var temp = new TempDir();
        var profile = CreateValidProfile(temp.Root);
        profile.Mmproj = "";
        profile.Alias = "";
        profile.GpuLayers = "";
        profile.ContextSize = "";
        profile.ParallelSlots = "";
        profile.UseJinja = false;
        profile.ExtraArgs = "";
        var server = Path.Combine(temp.Root, "llama-server.exe");
        File.WriteAllText(server, "placeholder");

        var args = CommandBuilder.BuildArguments(profile);
        Equal(6, args.Count, "argument count without optional values");
        Check(!args.Contains("--mmproj"), "--mmproj should be omitted");
        Check(!args.Contains("--alias"), "--alias should be omitted");
        Check(!args.Contains("-ngl"), "-ngl should be omitted when empty");
        Check(!args.Contains("-c"), "-c should be omitted when empty");
        Check(!args.Contains("-np"), "-np should be omitted when empty");
        Check(!args.Contains("--jinja"), "--jinja should be omitted when unchecked");
        Equal("-m", args[0], "first argument");
        Equal("--host", args[2], "host argument position");
        return Task.CompletedTask;
    }

    private static Task TestValidation()
    {
        using var temp = new TempDir();
        var profile = CreateValidProfile(temp.Root);
        var server = Path.Combine(temp.Root, "llama-server.exe");
        File.WriteAllText(server, "placeholder");
        var all = new List<ModelProfile> { profile };
        Check(CommandBuilder.Validate(profile, server, all).Count == 0, "valid profile should pass validation");

        var bad = Clone(profile);
        bad.Name = "  ";
        Check(CommandBuilder.Validate(bad, server, all).Any(e => e.Contains("名称")), "empty name should be reported");

        var duplicate = Clone(profile);
        duplicate.Name = "TEST MODEL";
        duplicate.Id = Guid.NewGuid().ToString("N");
        Check(CommandBuilder.Validate(duplicate, server, all).Any(e => e.Contains("不能重复")), "duplicate name should be reported");
        Check(all.Count == 1, "validation should not modify the list");

        bad = Clone(profile);
        bad.Directory = Path.Combine(temp.Root, "does-not-exist");
        Check(CommandBuilder.Validate(bad, server, all).Any(e => e.Contains("目录不存在")), "missing directory should be reported");

        bad = Clone(profile);
        bad.ModelFile = "missing.gguf";
        Check(CommandBuilder.Validate(bad, server, all).Any(e => e.Contains("模型文件不存在")), "missing model file should be reported");

        bad = Clone(profile);
        bad.Mmproj = "missing mmproj.gguf";
        Check(CommandBuilder.Validate(bad, server, all).Any(e => e.Contains("mmproj")), "missing mmproj should be reported");

        bad = Clone(profile);
        bad.Host = "http://127.0.0.1";
        Check(CommandBuilder.Validate(bad, server, all).Any(e => e.Contains("主机地址")), "bad host should be reported");

        foreach (var port in new[] { "0", "65536", "abc", "", "80 81" })
        {
            bad = Clone(profile);
            bad.Port = port;
            Check(CommandBuilder.Validate(bad, server, all).Any(e => e.Contains("端口")), $"bad port <{port}> should be reported");
        }

        bad = Clone(profile);
        bad.GpuLayers = "lots";
        Check(CommandBuilder.Validate(bad, server, all).Any(e => e.Contains("GPU 层数")), "bad -ngl should be reported");
        foreach (var validGpuLayers in new[] { "0", "24", "auto", "all" })
        {
            bad = Clone(profile);
            bad.GpuLayers = validGpuLayers;
            Check(!CommandBuilder.Validate(bad, server, all).Any(e => e.Contains("GPU 层数")), $"<{validGpuLayers}> should be a valid -ngl value");
        }

        bad = Clone(profile);
        bad.ContextSize = "-1";
        Check(CommandBuilder.Validate(bad, server, all).Any(e => e.Contains("上下文长度")), "bad -c should be reported");
        bad = Clone(profile);
        bad.ContextSize = "8192";
        Check(!CommandBuilder.Validate(bad, server, all).Any(e => e.Contains("上下文长度")), "a numeric -c should be valid");

        bad = Clone(profile);
        bad.ParallelSlots = "0";
        Check(CommandBuilder.Validate(bad, server, all).Any(e => e.Contains("并行槽位")), "zero -np should be reported");
        foreach (var validParallel in new[] { "-1", "1", "4" })
        {
            bad = Clone(profile);
            bad.ParallelSlots = validParallel;
            Check(!CommandBuilder.Validate(bad, server, all).Any(e => e.Contains("并行槽位")), $"<{validParallel}> should be a valid -np value");
        }

        Check(CommandBuilder.Validate(profile, "", all).Any(e => e.Contains("llama-server")), "missing server path should be reported");
        Check(CommandBuilder.Validate(profile, Path.Combine(temp.Root, "missing-server.exe"), all).Any(e => e.Contains("llama-server")), "missing server file should be reported");

        var allErrors = new List<string>();
        bad = Clone(profile);
        bad.Name = "";
        bad.Port = "x";
        allErrors.AddRange(CommandBuilder.Validate(bad, server, all));
        Check(allErrors.Count >= 2, "multiple validation issues should be aggregated");

        var threw = false;
        try
        {
            CommandBuilder.CreatePlan(bad, server, Path.Combine(temp.Root, "logs"), all);
        }
        catch (LaunchValidationException ex)
        {
            threw = true;
            Check(ex.Errors.Count >= 2, "LaunchValidationException should contain all errors");
        }
        Check(threw, "CreatePlan should throw LaunchValidationException for an invalid profile");
        return Task.CompletedTask;
    }

    private static Task TestUrlNormalization()
    {
        Equal("127.0.0.1", CommandBuilder.NormalizeHostForUri("127.0.0.1"), "loopback is unchanged");
        Equal("127.0.0.1", CommandBuilder.NormalizeHostForUri("0.0.0.0"), "bind-all IPv4 becomes loopback");
        Equal("[::1]", CommandBuilder.NormalizeHostForUri("::"), "bind-all IPv6 becomes ::1");
        Equal("[::1]", CommandBuilder.NormalizeHostForUri("::1"), "IPv6 is bracketed");
        Equal("[::1]", CommandBuilder.NormalizeHostForUri("[::1]"), "existing brackets are not duplicated");
        Equal("localhost", CommandBuilder.NormalizeHostForUri("localhost"), "localhost is unchanged");
        Equal("http://127.0.0.1:8080/", CommandBuilder.BuildBrowserUrl("0.0.0.0", "8080"), "bind-all browser URL");
        Equal("http://[::1]:9090/", CommandBuilder.BuildBrowserUrl("::", "9090"), "IPv6 browser URL");
        return Task.CompletedTask;
    }

    private static Task TestConfigStore()
    {
        using var temp = new TempDir();
        var store = new ConfigStore(temp.Root);
        var config = store.Load(out var warning);
        Check(warning is null, "fresh load should not warn");
        Check(File.Exists(store.ConfigPath), "fresh load should write config.json");
        Check(Directory.Exists(store.LogDir), "log directory should exist");

        config.ServerPath = @"C:\Tools\llama server\llama-server.exe";
        config.Models.Add(new ModelProfile
        {
            Remark = "中文备注",
            Name = "中文 模型 测试",
            Directory = @"F:\Models\Demo",
            ModelFile = "demo.gguf",
            Mmproj = "mmproj.gguf",
            Alias = "demo",
            Host = "127.0.0.1",
            Port = "18080",
            GpuLayers = "24",
            ContextSize = "8192",
            ParallelSlots = "1",
            UseJinja = true,
            ExtraArgs = "--flag --chat-template \"a b\"",
            OpenWeb = false,
        });
        config.SelectedModelIndex = config.Models.Count - 1;
        var start = DateTime.UtcNow;
        config.Running.Add(new RunningServerRecord
        {
            ModelId = config.Models[^1].Id,
            ModelName = config.Models[^1].Name,
            ProcessId = 12345,
            StartTimeUtc = start,
            Host = "127.0.0.1",
            Port = 18080,
            ServerPath = config.ServerPath,
            LogPath = Path.Combine(store.LogDir, "demo.log"),
        });
        store.Save(config);

        var raw = File.ReadAllText(store.ConfigPath, Encoding.UTF8);
        Check(raw.Contains("中文 模型 测试"), "JSON should keep readable Chinese text");

        var secondStore = new ConfigStore(temp.Root);
        var reloaded = secondStore.Load(out var warning2);
        Check(warning2 is null, "valid config should load without warning");
        Equal(config.ServerPath, reloaded.ServerPath, "server path round-trip");
        Equal(config.SelectedModelIndex, reloaded.SelectedModelIndex, "selected index round-trip");
        Equal(config.Models.Count, reloaded.Models.Count, "model count round-trip");
        var loaded = reloaded.Models[^1];
        Equal("中文 模型 测试", loaded.Name, "model name round-trip");
        Equal("中文备注", loaded.Remark, "model remark round-trip");
        Equal("中文备注", loaded.ToString(), "sidebar title uses the remark");
        Equal("24", loaded.GpuLayers, "GPU layers round-trip");
        Equal("8192", loaded.ContextSize, "context size round-trip");
        Equal("1", loaded.ParallelSlots, "parallel slots round-trip");
        Equal(true, loaded.UseJinja, "jinja flag round-trip");
        Equal("--flag --chat-template \"a b\"", loaded.ExtraArgs, "remaining extra args round-trip");
        Equal("demo.gguf", loaded.ModelFile, "model file round-trip");
        Equal(false, loaded.OpenWeb, "open web round-trip");
        Equal(1, reloaded.Running.Count, "running record count");
        Equal(12345, reloaded.Running[0].ProcessId, "running PID round-trip");
        Equal(start, reloaded.Running[0].StartTimeUtc.ToUniversalTime(), "running start time round-trip");

        // Corrupt JSON should be backed up and replaced by a fresh config.
        File.WriteAllText(store.ConfigPath, "{ this is not json", Encoding.UTF8);
        var thirdStore = new ConfigStore(temp.Root);
        var recovered = thirdStore.Load(out var warning3);
        Check(!string.IsNullOrWhiteSpace(warning3), "corrupt config should produce a warning");
        Check(Directory.GetFiles(temp.Root, "config.corrupt-*.json").Length == 1, "corrupt config should be backed up");
        Check(recovered.Models.Count > 0 == Directory.Exists(ConfigStore.SampleModelDirectory), "fresh config sample presence");
        return Task.CompletedTask;
    }

    private static Task TestLegacyConfigMigration()
    {
        using var temp = new TempDir();
        var store = new ConfigStore(temp.Root);
        store.Load(out _); // ensure the data directory exists

        var legacyJson = """
        {
          "version": 1,
          "serverPath": "C:\\Tools\\llama-server.exe",
          "selectedModelIndex": 0,
          "models": [
            {
              "id": "legacy-model-id",
              "name": "旧模型",
              "directory": "C:\\Models\\Old",
              "modelFile": "old.gguf",
              "mmproj": "",
              "alias": "old",
              "host": "127.0.0.1",
              "port": "8080",
              "extraArgs": "-ngl 24 -c 8192 -np 1 --jinja --chat-template \"a b\" --flag",
              "openWeb": true
            }
          ],
          "running": []
        }
        """;
        File.WriteAllText(store.ConfigPath, legacyJson, new UTF8Encoding(false));

        var upgraded = new ConfigStore(temp.Root).Load(out var warning);
        Check(warning is null, "legacy migration should not warn");
        Equal(AppConfig.CurrentVersion, upgraded.Version, "config version after migration");
        var model = upgraded.Models.Single();
        Equal("旧模型", model.Remark, "legacy name becomes the initial remark");
        Equal("24", model.GpuLayers, "legacy -ngl is moved to its own field");
        Equal("8192", model.ContextSize, "legacy -c is moved to its own field");
        Equal("1", model.ParallelSlots, "legacy -np is moved to its own field");
        Equal(true, model.UseJinja, "legacy --jinja becomes the checkbox");
        Equal("--chat-template \"a b\" --flag", model.ExtraArgs, "unknown legacy args are preserved");

        var args = CommandBuilder.BuildArguments(model);
        var expectedTail = new[]
        {
            "-ngl", "24", "-c", "8192", "-np", "1", "--jinja", "--chat-template", "a b", "--flag",
        };
        Check(args.Count >= expectedTail.Length, "migrated argument list is too short");
        for (var i = 0; i < expectedTail.Length; i++)
            Equal(expectedTail[i], args[args.Count - expectedTail.Length + i], $"migrated argument -{expectedTail.Length - i}");

        var rewritten = File.ReadAllText(store.ConfigPath, Encoding.UTF8);
        Check(rewritten.Contains("\"version\": 2"), "upgraded config should be written back as version 2");
        Check(rewritten.Contains("\"gpuLayers\": \"24\""), "upgraded config should contain gpuLayers");
        return Task.CompletedTask;
    }

    private static string GetFakeServerPath()
    {
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath) &&
            Path.GetFileName(processPath).Equals("Launcher.Tests.exe", StringComparison.OrdinalIgnoreCase))
        {
            return processPath;
        }
        var candidate = Path.Combine(AppContext.BaseDirectory, "Launcher.Tests.exe");
        Check(File.Exists(candidate), "fake server apphost not found: " + candidate);
        return candidate;
    }

    private static async Task TestProcessLifecycle()
    {
        using var temp = new TempDir();
        var port = GetFreePort();
        var profile = CreateValidProfile(temp.Root, "Fake Process Test");
        profile.Port = port.ToString();
        profile.ExtraArgs = "--fake-server";
        profile.OpenWeb = false;
        var plan = CommandBuilder.CreatePlan(profile, GetFakeServerPath(), Path.Combine(temp.Root, "logs"));
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(1) };
        var record = ServerProcess.Start(profile, plan);
        try
        {
            Check(ServerProcess.IsRecordAlive(record), "the freshly started process should be alive");
            Check(record.ProcessId > 0, "a PID should be recorded");
            Check(Math.Abs((ServerProcess.AsUtc(record.StartTimeUtc) - DateTime.UtcNow).TotalMinutes) < 1, "start time should be near now");

            await ServerProcess.WaitUntilReadyAsync(plan, record, http, TimeSpan.FromSeconds(20), CancellationToken.None);
            using (var response = await http.GetAsync(plan.HealthUrl))
            {
                Check(response.IsSuccessStatusCode, "health endpoint should be 200 once ready");
            }

            var log = ServerProcess.ReadLogTail(plan.LogPath, 100, 20_000);
            Check(log.Contains("Fake Process Test"), "launcher header should name the model");
            Check(log.Contains("FAKE_SERVER_READY"), "fake server stdout should be redirected to the log: " + log);
            Check(ServerProcess.IsRecordAlive(record), "still alive after health success");

            var ok = ServerProcess.TryStop(record, out var error);
            Check(ok, "TryStop should succeed: " + error);
            Check(!ServerProcess.IsRecordAlive(record), "process should be gone after stop");
            await Task.Delay(100);
            Check(!ServerProcess.IsRecordAlive(record), "process should remain gone");
        }
        finally
        {
            if (ServerProcess.IsRecordAlive(record))
                ServerProcess.TryStop(record, out _);
        }
    }

    private static async Task TestEarlyExit()
    {
        using var temp = new TempDir();
        var port = GetFreePort();
        var profile = CreateValidProfile(temp.Root, "Exits Immediately");
        profile.Port = port.ToString();
        profile.ExtraArgs = "--definitely-not-a-where-option";
        var where = Path.Combine(Environment.SystemDirectory, "where.exe");
        Check(File.Exists(where), "where.exe should exist");
        var plan = CommandBuilder.CreatePlan(profile, where, Path.Combine(temp.Root, "logs"));
        using var http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(700) };
        var record = ServerProcess.Start(profile, plan);
        try
        {
            var failedAsExpected = false;
            try
            {
                await ServerProcess.WaitUntilReadyAsync(plan, record, http, TimeSpan.FromSeconds(10), CancellationToken.None);
            }
            catch (ModelStartupException ex)
            {
                failedAsExpected = true;
                Check(ex.Message.Contains("进程已退出"), "unexpected startup failure message: " + ex.Message);
            }
            Check(failedAsExpected, "a process that exits before listening should fail health polling");
            Check(!ServerProcess.IsRecordAlive(record), "exited process should not be considered alive");
        }
        finally
        {
            ServerProcess.TryStop(record, out _);
        }
    }

    private static async Task TestCancellation()
    {
        using var temp = new TempDir();
        var port = GetFreePort();
        var profile = CreateValidProfile(temp.Root, "Cancellation Test");
        profile.Port = port.ToString();
        profile.ExtraArgs = "--fake-server";
        var plan = CommandBuilder.CreatePlan(profile, GetFakeServerPath(), Path.Combine(temp.Root, "logs"));
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(1) };
        var record = ServerProcess.Start(profile, plan);
        try
        {
            using var cts = new CancellationTokenSource(120);
            var cancelled = false;
            try
            {
                await ServerProcess.WaitUntilReadyAsync(plan, record, http, TimeSpan.FromSeconds(20), cts.Token);
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }
            Check(cancelled, "a cancelled wait should throw OperationCanceledException");
            Check(ServerProcess.TryStop(record, out _), "cleanup should stop the fake server");
        }
        finally
        {
            if (ServerProcess.IsRecordAlive(record))
                ServerProcess.TryStop(record, out _);
        }
    }

    private static ModelProfile CreateValidProfile(string root, string name = "Test Model")
    {
        var dir = Path.Combine(root, "Model Dir With Space");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "model file.gguf"), "dummy");
        File.WriteAllText(Path.Combine(dir, "mmproj file.gguf"), "dummy");
        return new ModelProfile
        {
            Remark = name,
            Name = name,
            Directory = dir,
            ModelFile = "model file.gguf",
            Mmproj = "mmproj file.gguf",
            Alias = "test alias",
            Host = "127.0.0.1",
            Port = "18080",
            GpuLayers = "24",
            ContextSize = "8192",
            ParallelSlots = "1",
            UseJinja = true,
            ExtraArgs = "--chat-template \"a b\"",
            OpenWeb = true,
        };
    }

    private static ModelProfile Clone(ModelProfile source) => new()
    {
        Id = source.Id,
        Remark = source.Remark,
        Name = source.Name,
        Directory = source.Directory,
        ModelFile = source.ModelFile,
        Mmproj = source.Mmproj,
        Alias = source.Alias,
        Host = source.Host,
        Port = source.Port,
        GpuLayers = source.GpuLayers,
        ContextSize = source.ContextSize,
        ParallelSlots = source.ParallelSlots,
        UseJinja = source.UseJinja,
        ExtraArgs = source.ExtraArgs,
        OpenWeb = source.OpenWeb,
    };

    private static int GetFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}

internal sealed class TempDir : IDisposable
{
    public string Root { get; }

    public TempDir()
    {
        Root = Path.Combine(Path.GetTempPath(), "LocalModelLauncherTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, recursive: true);
        }
        catch
        {
            // Best-effort cleanup of the test's own scratch directory.
        }
    }
}
