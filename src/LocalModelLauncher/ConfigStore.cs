using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace LocalModelLauncher;

/// <summary>Loads and saves the launcher configuration in a small JSON file.</summary>
public sealed class ConfigStore
{
    public const string SampleModelDirectory = @"F:\U_seful\Models\Qwen3-VL-8B-Instruct-GGUF";
    public const string SampleModelFile = "Qwen3VL-8B-Instruct-Q4_K_M.gguf";
    public const string SampleMmprojFile = "mmproj-Qwen3VL-8B-Instruct-Q8_0.gguf";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public string DataDir { get; }
    public string ConfigPath { get; }
    public string LogDir { get; }

    public ConfigStore(string? dataDir = null)
    {
        DataDir = Path.GetFullPath(dataDir ?? ResolveDataDir());
        ConfigPath = Path.Combine(DataDir, "config.json");
        LogDir = Path.Combine(DataDir, "logs");
    }

    private static string ResolveDataDir()
    {
        var overridden = Environment.GetEnvironmentVariable("LOCAL_MODEL_LAUNCHER_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(overridden))
            return overridden;
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LocalModelLauncher");
    }

    public AppConfig Load(out string? warning)
    {
        warning = null;
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(LogDir);

        if (!File.Exists(ConfigPath))
        {
            var fresh = CreateFreshConfig();
            try { Save(fresh); } catch (Exception ex) { warning = "无法写入初始配置文件：" + ex.Message; }
            return fresh;
        }

        try
        {
            var json = File.ReadAllText(ConfigPath, Encoding.UTF8);
            var config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions)
                         ?? throw new JsonException("配置内容为空。");
            var upgraded = UpgradeLegacyConfig(config);
            Normalize(config);
            if (upgraded)
            {
                try { Save(config); }
                catch (Exception ex) { warning = "旧配置已升级到新结构，但写回配置文件失败：" + ex.Message; }
            }
            return config;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            var backupPath = Path.Combine(DataDir, $"config.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            try { File.Copy(ConfigPath, backupPath, overwrite: true); } catch { /* best effort */ }
            warning = "原配置文件无法读取，已备份为：" + Path.GetFileName(backupPath) + Environment.NewLine + ex.Message;
            var fresh = CreateFreshConfig();
            try { Save(fresh); } catch { /* best effort */ }
            return fresh;
        }
    }

    public void Save(AppConfig config)
    {
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(LogDir);
        var json = JsonSerializer.Serialize(config, JsonOptions);
        var tempPath = ConfigPath + ".tmp";
        File.WriteAllText(tempPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tempPath, ConfigPath, overwrite: true);
    }

    private static void Normalize(AppConfig config)
    {
        config.ServerPath ??= "";
        config.Models ??= new List<ModelProfile>();
        config.Running ??= new List<RunningServerRecord>();
        config.Models.RemoveAll(m => m is null);
        config.Running.RemoveAll(r => r is null);

        foreach (var model in config.Models)
        {
            if (string.IsNullOrWhiteSpace(model.Id)) model.Id = Guid.NewGuid().ToString("N");
            model.Remark ??= "";
            model.Name ??= "";
            model.Directory ??= "";
            model.ModelFile ??= "";
            model.Mmproj ??= "";
            model.Alias ??= "";
            model.Host = string.IsNullOrWhiteSpace(model.Host) ? "127.0.0.1" : model.Host;
            model.Port = string.IsNullOrWhiteSpace(model.Port) ? "8080" : model.Port;
            model.GpuLayers ??= "";
            model.ContextSize ??= "";
            model.ParallelSlots ??= "";
            model.ExtraArgs ??= "";
        }

        foreach (var record in config.Running)
        {
            record.ModelId ??= "";
            record.ModelName ??= "";
            record.Host ??= "";
            record.ServerPath ??= "";
            record.LogPath ??= "";
        }

        if (config.Models.Count == 0)
            config.SelectedModelIndex = -1;
        else
            config.SelectedModelIndex = Math.Clamp(config.SelectedModelIndex, 0, config.Models.Count - 1);
    }

    /// <summary>
    /// Version 1 stored everything in ExtraArgs. Move the common -ngl / -c / -np / --jinja
    /// values into their own fields (and use the model name as the initial remark) so old
    /// configurations keep producing the same llama-server command line.
    /// </summary>
    private static bool UpgradeLegacyConfig(AppConfig config)
    {
        if (config.Version >= AppConfig.CurrentVersion)
            return false;

        if (config.Models is null)
        {
            config.Version = AppConfig.CurrentVersion;
            return true;
        }

        foreach (var model in config.Models)
        {
            if (model is null) continue;

            if (string.IsNullOrWhiteSpace(model.Remark) && !string.IsNullOrWhiteSpace(model.Name))
                model.Remark = model.Name.Trim();

            var extra = model.ExtraArgs ?? "";
            if (extra.Length > 0)
            {
                try
                {
                    var tokens = CommandLineTools.SplitArguments(extra);
                    var remaining = new List<string>();
                    for (var i = 0; i < tokens.Count; i++)
                    {
                        var token = tokens[i];
                        switch (token)
                        {
                            case "-ngl":
                            case "--gpu-layers":
                            case "--n-gpu-layers":
                                if (i + 1 < tokens.Count)
                                    model.GpuLayers = tokens[++i].Trim();
                                else
                                    remaining.Add(token);
                                break;
                            case "-c":
                            case "--ctx-size":
                                if (i + 1 < tokens.Count)
                                    model.ContextSize = tokens[++i].Trim();
                                else
                                    remaining.Add(token);
                                break;
                            case "-np":
                            case "--parallel":
                                if (i + 1 < tokens.Count)
                                    model.ParallelSlots = tokens[++i].Trim();
                                else
                                    remaining.Add(token);
                                break;
                            case "--jinja":
                                model.UseJinja = true;
                                break;
                            default:
                                remaining.Add(token);
                                break;
                        }
                    }
                    model.ExtraArgs = CommandLineTools.JoinArguments(remaining);
                }
                catch
                {
                    // Keep the old text intact if it cannot be parsed; the user can still edit it.
                }
            }
        }

        config.Version = AppConfig.CurrentVersion;
        return true;
    }

    /// <summary>
    /// First launch convenience: when the Qwen3-VL example from the requirements exists on disk,
    /// seed it as the first profile so the launcher works immediately.
    /// </summary>
    private static AppConfig CreateFreshConfig()
    {
        var config = new AppConfig { SelectedModelIndex = -1 };
        if (System.IO.Directory.Exists(SampleModelDirectory) &&
            File.Exists(Path.Combine(SampleModelDirectory, SampleModelFile)))
        {
            config.Models.Add(new ModelProfile
            {
                Remark = "Qwen3-VL-8B",
                Name = "Qwen3-VL-8B",
                Directory = SampleModelDirectory,
                ModelFile = SampleModelFile,
                Mmproj = File.Exists(Path.Combine(SampleModelDirectory, SampleMmprojFile)) ? SampleMmprojFile : "",
                Alias = "qwen3-vl-8b",
                Host = "127.0.0.1",
                Port = "8080",
                GpuLayers = "24",
                ContextSize = "8192",
                ParallelSlots = "1",
                UseJinja = true,
                ExtraArgs = "",
                OpenWeb = true,
            });
            config.SelectedModelIndex = 0;
        }
        return config;
    }
}
