using System.IO.Compression;
using System.Security.Cryptography;

namespace DpiTool.Installation;

public static class PackageFiles
{
    public static string SafePath(string root, string relative)
    {
        var basePath = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (Path.IsPathRooted(relative) || relative.Contains(':')) throw new InvalidDataException("Paket yolu geçersiz.");
        var result = Path.GetFullPath(Path.Combine(basePath, relative));
        if (!result.StartsWith(basePath, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Paket kökünün dışına çıkan dosya reddedildi.");
        return result;
    }

    public static void Extract(Stream input, string destination)
    {
        using var zip = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            var target = SafePath(destination, entry.FullName);
            if ((total += entry.Length) > 1_000_000_000) throw new InvalidDataException("Paket beklenen boyutu aşıyor.");
            if (entry.FullName.EndsWith('/')) { Directory.CreateDirectory(target); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: false);
        }
    }

    public static void VerifyHash(string path, string expected)
    {
        using var stream = File.OpenRead(path);
        var actual = Convert.ToHexStringLower(SHA256.HashData(stream));
        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("İndirilen dosyanın SHA256 değeri uyuşmuyor; kurulum durduruldu.");
    }
}
