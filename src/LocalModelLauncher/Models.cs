namespace LocalModelLauncher;

/// <summary>A saved model configuration.</summary>
public sealed class ModelProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    /// <summary>Short note shown as the model's title in the sidebar list.</summary>
    public string Remark { get; set; } = "";
    public string Name { get; set; } = "";
    public string Directory { get; set; } = "";
    public string ModelFile { get; set; } = "";
    public string Mmproj { get; set; } = "";
    public string Alias { get; set; } = "";
    public string Host { get; set; } = "127.0.0.1";
    public string Port { get; set; } = "8080";

    // Common llama-server options that used to live inside ExtraArgs.
    public string GpuLayers { get; set; } = "";
    public string ContextSize { get; set; } = "";
    public string ParallelSlots { get; set; } = "";
    public bool UseJinja { get; set; }

    /// <summary>Any remaining, ungrouped arguments appended after the structured options.</summary>
    public string ExtraArgs { get; set; } = "";
    public bool OpenWeb { get; set; } = true;

    /// <summary>The sidebar uses the remark as the model's display title (falling back to its name).</summary>
    public override string ToString()
    {
        var remark = (Remark ?? "").Trim();
        if (remark.Length > 0) return remark;
        var name = (Name ?? "").Trim();
        return name.Length > 0 ? name : "未命名模型";
    }
}

/// <summary>Information about a llama-server process started by this launcher.</summary>
public sealed class RunningServerRecord
{
    public string ModelId { get; set; } = "";
    public string ModelName { get; set; } = "";
    public int ProcessId { get; set; }
    public DateTime StartTimeUtc { get; set; }
    public string Host { get; set; } = "";
    public int Port { get; set; }
    public string ServerPath { get; set; } = "";
    public string LogPath { get; set; } = "";
}

/// <summary>Everything persisted by the launcher.</summary>
public sealed class AppConfig
{
    public const int CurrentVersion = 2;

    public int Version { get; set; } = CurrentVersion;
    public string ServerPath { get; set; } = "";
    public int SelectedModelIndex { get; set; }
    public List<ModelProfile> Models { get; set; } = new();
    public List<RunningServerRecord> Running { get; set; } = new();
}
