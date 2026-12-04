using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using DpiTool.Config;
using DpiTool.Installation;

Console.OutputEncoding = Encoding.UTF8;
var verifyIndex = Array.IndexOf(args, "--verify-package");
bool verify = verifyIndex >= 0;
string? root = null;
bool handedOff = false;
try
{
    if (!OperatingSystem.IsWindows() || RuntimeInformation.OSArchitecture != Architecture.X64)
        throw new PlatformNotSupportedException("Bu kurulum Windows 10/11 x64 içindir.");
    if (!verify && !new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
    {
        Console.WriteLine("Kurulum için Windows yönetici izni isteniyor...");
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" };
        start.ArgumentList.Add("--elevated");
        using var elevated = Process.Start(start) ?? throw new IOException("Kurulum başlatılamadı.");
        handedOff = true;
        await elevated.WaitForExitAsync();
        return elevated.ExitCode;
    }

    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); Console.WriteLine("İptal istendi; güvenli geri alma bekleniyor..."); };
    using var installerLock = verify ? null : new FileStream(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "yolacDpi-installer.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    var version = Assembly.GetExecutingAssembly().GetName().Version!.ToString(3);
    root = verify
        ? Path.GetFullPath(args.ElementAtOrDefault(verifyIndex + 1) ?? throw new ArgumentException("--verify-package için boş bir klasör yolu gerekli."))
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "yolacDpi", "versions", version + "-" + Guid.NewGuid().ToString("N")[..8]);
    if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any()) throw new IOException("Hedef klasör boş olmalı.");
    Directory.CreateDirectory(root);
    using var log = new StreamWriter(Path.Combine(root, "installer.log")) { AutoFlush = true };
    void Log(string message) { Console.WriteLine(message); log.WriteLine($"{DateTimeOffset.Now:O} {message}"); }

    Log($"yolacDpi {version} — kontrollü kurulum");
    Log("[1/4] Uygulama hazırlanıyor (.NET ayrıca kurulmaz)...");
    using (var payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip") ?? throw new InvalidDataException("Kurulum paketi eksik."))
        PackageFiles.Extract(payload, root);
    var paths = AppPaths.At(root);
    var exe = Path.Combine(root, "bin", "yolacdpi.exe");
    if (!File.Exists(exe)) throw new InvalidDataException("Uygulama paketi eksik.");
    if (verify)
    {
        if (args.Contains("--download-engine")) await EngineProvisioner.EnsureAsync(paths, Log, cts.Token);
        var check = await Run(exe, "args", "--profile", "turktelekom");
        if (check != 0) throw new InvalidDataException("Paket yapılandırması geçersiz.");
        Log("Paket doğrulandı. Servise ve sistem DNS ayarlarına dokunulmadı.");
        return 0;
    }

    // Preserve only the user's explicitly managed domain list during an upgrade.
    var oldService = await Capture("sc.exe", "qc", "yolacDpi");
    var binLine = oldService.Split('\n').FirstOrDefault(x => x.Contains("BINARY_PATH_NAME"));
    if (binLine != null)
    {
        var command = binLine[(binLine.IndexOf(':') + 1)..].Trim();
        if (command.StartsWith('"') && command.IndexOf('"', 1) is var end && end > 1)
        {
            var oldExe = command[1..end];
            var oldRoot = Directory.GetParent(Path.GetDirectoryName(oldExe)!)?.FullName;
            if (oldRoot != null && File.Exists(Path.Combine(oldRoot, "config", "lists", "user.txt")))
                File.Copy(Path.Combine(oldRoot, "config", "lists", "user.txt"), Path.Combine(root, "config", "lists", "user.txt"), true);
        }
    }
    Log("[2/4] Paket motoru indiriliyor ve doğrulanıyor...");
    await EngineProvisioner.EnsureAsync(paths, Log, cts.Token);
    cts.Token.ThrowIfCancellationRequested();
    Log("[3/4] Bağlantı ölçümü → strateji seçimi → otomatik servis → son doğrulama");
    Log("Bu adım birkaç dakika sürebilir. Bağlantı kısa süre kesilebilir; pencereyi kapatmayın.");
    var code = await Run(exe, "setup", "--yes");
    if (code != 0) throw new InvalidOperationException($"Kurulum doğrulanamadı (kod {code}). Ayrıntılar: {Path.Combine(root, "results", "setup")}. Önceki ayarlar için bu kayıttaki geri alma sonucuna bakın.");
    Log("[4/4] Başlat menüsü kısayolları hazırlanıyor...");
    try { CreateShortcuts(root); }
    catch (Exception ex) { Log("Servis kuruldu; kısayollar oluşturulamadı: " + ex.Message); }
    Log("TAMAMLANDI. yolacDpi arka planda çalışıyor ve Windows açıldığında otomatik başlayacak.");
    Log("Başlat menüsündeki yolacDpi klasöründen durumu görebilir, durdurabilir veya kaldırabilirsiniz.");
    Log("Kurulum klasörü: " + root);
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine("KURULUM DURDU: " + ex.Message);
    if ((ex.HResult & 0xffff) is 225 or 226)
        Console.Error.WriteLine("Windows güvenlik yazılımı motor dosyasını engelledi. Windows Güvenliği > Koruma geçmişi bölümünü kontrol edin. Bu kurulum güvenlik ayarlarını değiştirmez.");
    if (root != null)
    {
        try { File.AppendAllText(Path.Combine(root, "installer.log"), $"{DateTimeOffset.Now:O} HATA: {ex}\n"); } catch { }
        Console.WriteLine("Kayıt: " + Path.Combine(root, "installer.log"));
    }
    return 1;
}
finally
{
    if (!verify && !handedOff && !Console.IsInputRedirected)
    {
        Console.WriteLine("Kapatmak için bir tuşa basın.");
        Console.ReadKey(true);
    }
}

static async Task<int> Run(string exe, params string[] arguments)
{
    var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
    foreach (var arg in arguments) start.ArgumentList.Add(arg);
    using var process = Process.Start(start) ?? throw new IOException("Uygulama başlatılamadı.");
    // Do not kill a running setup on Ctrl+C: the child owns its rollback.
    await process.WaitForExitAsync();
    return process.ExitCode;
}

static async Task<string> Capture(string exe, params string[] arguments)
{
    var start = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
    foreach (var arg in arguments) start.ArgumentList.Add(arg);
    using var process = Process.Start(start)!;
    var output = await process.StandardOutput.ReadToEndAsync();
    await process.WaitForExitAsync();
    return output;
}

static void CreateShortcuts(string root)
{
    var menu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "yolacDpi");
    Directory.CreateDirectory(menu);
    var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new IOException("Windows kısayol bileşeni bulunamadı.");
    dynamic shell = Activator.CreateInstance(shellType)!;
    foreach (var (name, command) in new[] { ("Durum", "status"), ("Başlat", "service start --yes"), ("Durdur", "service stop --yes"), ("Kaldır", "service uninstall --yes"), ("Bağlantıyı yeniden ayarla", "setup --yes") })
    {
        var file = Path.Combine(menu, name + ".lnk");
        dynamic shortcut = shell.CreateShortcut(file);
        shortcut.TargetPath = Path.Combine(root, "app", "yolacdpi.exe");
        shortcut.Arguments = command + " --pause";
        shortcut.WorkingDirectory = root;
        shortcut.Save();
        Marshal.FinalReleaseComObject(shortcut);
        // ShellLink RunAsUser flag: UAC is required for service and DNS management.
        var bytes = File.ReadAllBytes(file);
        bytes[0x15] |= 0x20;
        File.WriteAllBytes(file, bytes);
    }
    Marshal.FinalReleaseComObject(shell);
}
