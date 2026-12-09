using System.Text.Json;
using System.Text.Json.Serialization;

namespace SweetPotatoManager.Services.Git;

public sealed class ManifestFile
{
    [JsonPropertyName("blob")]
    public string Blob { get; set; } = "";

    [JsonPropertyName("mode")]
    public string Mode { get; set; } = "100644";
}

public sealed class SweetPotatoManifest
{
    [JsonPropertyName("format")]
    public int Format { get; set; } = 1;

    [JsonPropertyName("commit")]
    public string Commit { get; set; } = "";

    [JsonPropertyName("tree")]
    public string Tree { get; set; } = "";

    [JsonPropertyName("shallow")]
    public bool Shallow { get; set; }

    [JsonPropertyName("files")]
    public Dictionary<string, ManifestFile> Files { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ManifestStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
    };

    public string ClientPath { get; }
    public string StateDirectory { get; }
    public string ManifestPath { get; }
    public string TreesDirectory { get; }
    public string CommitsDirectory { get; }

    public ManifestStore(string clientPath)
    {
        ClientPath = Path.GetFullPath(clientPath);
        StateDirectory = Path.Combine(ClientPath, ".sweetpotato");
        ManifestPath = Path.Combine(StateDirectory, "manifest.json");
        TreesDirectory = Path.Combine(StateDirectory, "trees");
        CommitsDirectory = Path.Combine(StateDirectory, "commits");
    }

    public SweetPotatoManifest? Load()
    {
        if (!File.Exists(ManifestPath)) return null;
        try
        {
            var manifest = JsonSerializer.Deserialize<SweetPotatoManifest>(File.ReadAllText(ManifestPath));
            if (manifest == null || manifest.Format != 1) return null;
            manifest.Files = new Dictionary<string, ManifestFile>(
                manifest.Files ?? new Dictionary<string, ManifestFile>(),
                StringComparer.OrdinalIgnoreCase);
            return manifest;
        }
        catch
        {
            return null;
        }
    }

    public void Save(SweetPotatoManifest manifest)
    {
        Directory.CreateDirectory(StateDirectory);
        Directory.CreateDirectory(TreesDirectory);
        Directory.CreateDirectory(CommitsDirectory);
        var temp = ManifestPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(manifest, JsonOptions));
        File.Move(temp, ManifestPath, true);
    }

    public void WriteCommit(string sha, byte[] data)
    {
        Directory.CreateDirectory(CommitsDirectory);
        var path = Path.Combine(CommitsDirectory, sha + ".commit");
        if (!File.Exists(path)) File.WriteAllBytes(path, data);
    }

    public void PruneCommits(IEnumerable<string> keepCommitShas)
    {
        try
        {
            if (!Directory.Exists(CommitsDirectory)) return;
            var keep = new HashSet<string>(
                keepCommitShas.Select(s => s + ".commit"),
                StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.EnumerateFiles(CommitsDirectory, "*.commit"))
            {
                if (!keep.Contains(Path.GetFileName(file)))
                {
                    try { File.Delete(file); } catch { }
                }
            }
        }
        catch
        {
            // 缓存清理失败不影响更新
        }
    }

    public void PruneTrees(IEnumerable<string> keepTreeShas)
    {
        try
        {
            if (!Directory.Exists(TreesDirectory)) return;
            var keep = new HashSet<string>(
                keepTreeShas.Select(s => s + ".tree"),
                StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.EnumerateFiles(TreesDirectory, "*.tree"))
            {
                if (!keep.Contains(Path.GetFileName(file)))
                {
                    try { File.Delete(file); } catch { }
                }
            }
        }
        catch
        {
            // 缓存清理失败不影响更新
        }
    }
}
