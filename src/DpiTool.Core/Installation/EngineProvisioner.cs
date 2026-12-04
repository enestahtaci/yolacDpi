using DpiTool.Config;
using DpiTool.Engine;

namespace DpiTool.Installation;

public static class EngineProvisioner
{
    public const string DownloadUrl = "https://github.com/bol-van/zapret/releases/download/v72.13/zapret-v72.13.zip";
    public const string ArchiveSha256 = "c493e33a0dc4eba23a8686efdaba55f59755ad6ade3564aebd9d13f4c65e2e0c";

    public static async Task EnsureAsync(AppPaths paths, Action<string> log, CancellationToken ct = default)
    {
        var cfg = JsonCfg.Load<EnginesConfig>(Path.Combine(paths.Config, "engines.json")).Winws;
        using var engine = new WinwsEngine(paths, cfg);
        if (engine.VerifyBinaries().Count == 0) { log("Motor dosyaları doğrulandı."); return; }
        var staging = Path.Combine(paths.Root, "downloads", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        var archive = Path.Combine(staging, "zapret.zip");
        log("Resmi zapret v72.13 paketi indiriliyor (yaklaşık 8 MB)...");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        ct = timeout.Token;
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        using (var response = await http.GetAsync(DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            response.EnsureSuccessStatusCode();
            await using var output = File.Create(archive);
            await using var input = await response.Content.ReadAsStreamAsync(ct);
            var buffer = new byte[81920];
            long total = 0;
            int count;
            while ((count = await input.ReadAsync(buffer, ct)) > 0)
            {
                if ((total += count) > 30_000_000) throw new InvalidDataException("Motor arşivi beklenen boyutu aşıyor.");
                await output.WriteAsync(buffer.AsMemory(0, count), ct);
            }
        }
        PackageFiles.VerifyHash(archive, ArchiveSha256);
        log("Arşiv SHA256 doğrulandı; motor hazırlanıyor...");
        using (var input = File.OpenRead(archive)) PackageFiles.Extract(input, Path.Combine(staging, "unpacked"));
        var source = Path.Combine(staging, "unpacked", "zapret-v72.13");
        var destination = Path.Combine(paths.Root, "vendor", "zapret-v72.13");
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            var target = PackageFiles.SafePath(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, true);
        }
        var bad = engine.VerifyBinaries();
        if (bad.Count > 0) throw new InvalidDataException("Motor doğrulanamadı: " + string.Join("; ", bad) + ". Antivirüs geçmişini kontrol edin; korumayı kapatmayın.");
        log("Motor ve sürücü dosyaları SHA256 ile doğrulandı.");
        File.Delete(archive);
    }
}
