namespace DpiTool.Installation;

/// <summary>Back up precisely the files setup may replace. The backup survives failed rollback.</summary>
public sealed class FileSnapshot
{
    readonly string _root;
    readonly string _backup;
    readonly Dictionary<string, string?> _files = new(StringComparer.OrdinalIgnoreCase);
    readonly List<string> _trees = [];

    public FileSnapshot(string root, string backup) { _root = Path.GetFullPath(root); _backup = backup; }

    public void CaptureFile(string relative)
    {
        if (_files.ContainsKey(relative)) return;
        var file = PackageFiles.SafePath(_root, relative);
        string? saved = null;
        if (File.Exists(file))
        {
            saved = PackageFiles.SafePath(_backup, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
            File.Copy(file, saved, true);
        }
        _files.Add(relative, saved);
    }

    public void CaptureTree(string relative)
    {
        var dir = PackageFiles.SafePath(_root, relative);
        if (Directory.Exists(dir))
            foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                CaptureFile(Path.GetRelativePath(_root, file));
        _trees.Add(relative);
    }

    public void Restore()
    {
        foreach (var tree in _trees)
        {
            var dir = PackageFiles.SafePath(_root, tree);
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                if (!_files.ContainsKey(Path.GetRelativePath(_root, file))) File.Delete(file);
        }
        foreach (var (relative, saved) in _files)
        {
            var file = PackageFiles.SafePath(_root, relative);
            if (saved == null) File.Delete(file);
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.Copy(saved, file, true);
            }
        }
    }
}
