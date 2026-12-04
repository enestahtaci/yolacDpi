using System.Diagnostics;
using System.Text;
using DpiTool.Cli;
using DpiTool.Config;
using DpiTool.Dns;
using DpiTool.Engine;
using DpiTool.Probe;
using DpiTool.Installation;

const string SvcName = "yolacDpi";
const string LegacySvcName = "dpitool"; // eski sürümlerin servis adı (kurtarma ve çakışma denetimi için)
string[] ExeNames = ["yolacdpi", "dpitool"]; // güncel ve eski exe adları (kurtarmada süreç kapatmak için)
var a = new Args(args);
if (a.Command != "service-run") Console.OutputEncoding = Encoding.UTF8;
AppPaths paths;
try { paths = AppPaths.Discover(); }
catch (Exception ex)
{
    // Kurtarma, yapılandırma bozuk olsa bile çalışabilmeli.
    if (a.Command != "recover") { Console.Error.WriteLine(ex.Message); return 2; }
    Console.Error.WriteLine($"UYARI: {ex.Message} Kurtarma exe'nin klasörüyle devam ediyor.");
    paths = AppPaths.At(AppContext.BaseDirectory);
}

try
{
    return a.Command switch
    {
        "status" => Status(),
        "probe" => await ProbeCmd(),
        "args" => ArgsCmd(),
        "find" => await FindCmd(),
        "run" => await RunCmd(),
        "stop" => await StopCmd(),
        "dns" => a.Sub == "serve" ? await DnsServe() : DnsCmd(),
        "service" => ServiceCmd(),
        "service-run" => ServiceRun(),
        "recover" => RecoverCmd(),
        "setup" => await SetupCmd(),
        "diagnose" => DiagnoseCmd(),
        _ => Help(),
    };
}
catch (Exception ex)
{
    Console.Error.WriteLine($"HATA: {ex.Message}");
    return 1;
}
finally
{
    if (a.Has("--pause") && !Console.IsInputRedirected)
    {
        Console.WriteLine("Kapatmak için bir tuşa basın.");
        Console.ReadKey(true);
    }
}

// ---------------------------------------------------------------------------------------- komutlar

int Help()
{
    Console.WriteLine("""
        yolacdpi — yerel şifreli DNS (DoH) ve bağlantı iyileştirme aracı (zapret winws + DoH yönlendirici)

        Sistemi DEĞİŞTİRMEYEN komutlar:
          status                         motor, çakışma, profil ve DNS durumu
          diagnose --report dosya.json    kayıtlı bir probe raporundan setup'ın teşhisini ve planını gösterir
          probe [--label X] [--trials N] [--no-quic] [--domains dosya]
                                         alan adı başına engel türünü ölçer (results/)
          args  --profile ID [--voice]   çalıştırılacak winws komut satırını gösterir
          dns status                     arayüz DNS'leri ve DoH kayıtları
          dns plan --profile ID          run / dns apply'ın çalıştıracağı DNS komutlarını gösterir
          dns serve --profile ID [--port 5353] [--seconds N]
                                         DoH yönlendiriciyi yalnız bu portta dener (sistem DNS'i değişmez)

        Tek tıkla kurulum (kurulum.cmd):
          setup --yes [--full] [--no-install]
                                         bağlantıyı ölçer, engel türünü bulur, yalnızca gereken stratejileri dener,
                                         config/profiles/auto.json'u yazar, servisi kurar ve önce/sonra ölçer.
                                         --full: ilk kusursuz adayda durmaz, hepsini dener
                                         --no-install: aday profili ayrı yazar; ölçüm sonrası eski servisi geri başlatır

        Sistemi DEĞİŞTİREN komutlar (yönetici + --yes gerekir):
          find  [--yes]                  aday stratejileri dener (winws'i tek tek başlatır/durdurur)
          run   --profile ID [--voice] [--tls ID] [--quic ID] [--dns local|windows|none] --yes
                                         bu pencere açık kaldıkça winws + DNS yönlendirici çalışır;
                                         Ctrl+C ya da pencereyi kapatmak her şeyi geri alır.
                                         dns=local (varsayılan): 127.0.0.1:53'te DoH yönlendirici, DNS → 127.0.0.1
          stop                           çalışan run'ı ya da servisi düzgün durdurur (DNS geri alınır)
          dns apply --profile ID --yes   DNS'i DoH sağlayıcılarına ayarlar (önce yedek alır)
          dns revert --yes               yedekten eski DNS ayarlarına döner

        Windows servisi (pencere açık kalmadan, bilgisayar açılınca kendiliğinden):
          service status                 servis kurulu mu, çalışıyor mu (değiştirmez)
          service install --profile ID --yes [--no-start]
                                         exe'yi app\ klasörüne kopyalar, "yolacDpi" servisini kurar ve başlatır
          service start|stop --yes       servisi başlatır / durdurur (durunca DNS geri alınır)
          service update --yes           yeni derlemeyi app\'e kopyalar (servis çalışıyorsa durdurup yeniden başlatır)
          service uninstall --yes        servisi durdurur, siler, DNS'i geri alır

        Kurtarma (bir şey ters giderse — her şeyi bu araçtan önceki haline döndürür):
          recover                        yapılacakları gösterir, hiçbir şeyi değiştirmez
          recover --yes [--splitcord-auto]
                                         servisi siler, süreçleri kapatır, DNS'i geri alır;
                                         --splitcord-auto: SplitCord servisini yeniden Otomatik başlatmaya alır
        """);
    return 0;
}

int Status()
{
    var eng = LoadEngine();
    Console.WriteLine($"Kök: {paths.Root}");
    Console.WriteLine($"Yönetici: {(Elevation.IsAdmin ? "evet" : "hayır")}");
    Console.WriteLine($"winws: {eng.ExePath} {(File.Exists(eng.ExePath) ? "" : "(YOK)")}");
    var bad = eng.VerifyBinaries();
    Console.WriteLine($"Motor ikilileri SHA256: {(bad.Count == 0 ? "doğrulandı" : string.Join("; ", bad))}");
    var conf = Conflicts.Detect();
    Console.WriteLine($"Çakışan WinDivert kullanıcıları: {(conf.Count == 0 ? "yok" : string.Join(", ", conf))}");
    Console.WriteLine($"yolacDpi servisi: {Conflicts.ServiceState(SvcName) ?? "kurulu değil"}");
    Console.WriteLine("Profiller:");
    foreach (var f in Directory.GetFiles(paths.Profiles, "*.json"))
    {
        var p = JsonCfg.Load<IspProfile>(f);
        Console.WriteLine($"  {p.Id,-14} {p.Name,-20} doğrulandı: {p.Verified ?? "HAYIR"}  tls={p.Tls ?? "-"} quic={p.Quic ?? "-"} voice={p.Voice ?? "-"}");
    }
    var dns = new DnsManager(paths);
    PrintDns(dns.Snapshot());
    Console.WriteLine($"DNS yedeği: {(dns.HasBackup ? dns.BackupFile : "yok")}");
    return 0;
}

async Task<int> ProbeCmd()
{
    var domains = ProbeRunner.LoadDomains(a.Get("--domains") ?? Path.Combine(paths.Config, "domains.txt"));
    var opt = new ProbeOptions { Trials = a.Int("--trials", 5), Quic = !a.Has("--no-quic") };
    var label = a.Get("--label") ?? "probe";
    Console.WriteLine($"probe  etiket={label}  çalışan DPI süreçleri: {string.Join(", ", EngineProcesses.Running()) switch { "" => "(yok)", var s => s }}");
    var rep = await ProbeRunner.RunAsync(domains, opt, label, Console.WriteLine);
    Console.WriteLine();
    if (rep.Sinkholes.Count > 0) Console.WriteLine($"Sinkhole IP'leri (sistem DNS): {string.Join(", ", rep.Sinkholes)}");
    ProbeRunner.PrintTable(rep, Console.WriteLine);
    Console.WriteLine($"\nYazıldı: {ProbeRunner.Save(rep, paths.Results)}.csv / .json");
    return 0;
}

int ArgsCmd()
{
    var (eng, sel, _) = Prepare();
    if (!sel.HasEngine) { Console.WriteLine("Paket motoru kullanılmayacak (yalnız DNS / bekleme modu)."); return 0; }
    Console.WriteLine($"\"{eng.ExePath}\" " + string.Join(' ', eng.BuildArgs(sel).Select(x => x.Contains(' ') ? $"\"{x}\"" : x)));
    return 0;
}

async Task<int> FindCmd()
{
    RequireYesAdminNoConflict("find");
    var eng = LoadEngine();
    var cat = JsonCfg.Load<StrategyCatalog>(Path.Combine(paths.Strategies, "winws.json"));
    var domains = ProbeRunner.LoadDomains(a.Get("--domains") ?? Path.Combine(paths.Config, "domains.txt"));
    var logFile = Path.Combine(paths.Results, "find", $"{DateTime.Now:yyyyMMdd-HHmmss}-find.log");
    Directory.CreateDirectory(Path.GetDirectoryName(logFile)!);
    using var logw = new StreamWriter(logFile) { AutoFlush = true };
    void Log(string s) { Console.WriteLine(s); logw.WriteLine(s); }

    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
    var finder = new StrategyFinder(paths, eng, cat, Log);
    var (rows, tls, quic) = await finder.RunAsync(domains, [], cts.Token);

    Log("");
    Log($"{"tür",-5} {"aday",-26} {"başladı",-8} {"hedef",-9} {"kontrol hatası",-15} QUIC");
    foreach (var r in rows)
        Log($"{r.Kind,-5} {r.Id,-26} {(r.Started ? "evet" : "HAYIR"),-8} {r.TargetOk}/{r.TargetTotal,-6} {r.ControlFailures,-15} {(r.Kind == "quic" ? $"{r.QuicOk}/{r.QuicTotal}" : "")}");
    var outFile = Path.Combine(paths.State, "find-result.json");
    JsonCfg.Save(outFile, new { date = DateTime.Now, tls = tls?.Id, quic = quic?.Id, rows });
    Log($"\nSeçilen: tls={tls?.Id ?? "-"} quic={quic?.Id ?? "-"}  → {outFile}");
    Log("Profil dosyası otomatik değiştirilmez; sonuçlar incelendikten sonra güncellenir.");
    return tls == null ? 3 : 0;
}

async Task<int> RunCmd()
{
    RequireYesAdminNoConflict("run");
    var (eng, sel, profile) = Prepare();
    var dnsMode = a.Get("--dns") ?? profile.DnsMode ?? "local";
    if (dnsMode is not ("local" or "windows" or "none")) throw new ArgumentException("--dns local|windows|none");
    var dns = new DnsManager(paths);
    if (dnsMode != "none" && dns.HasBackup)
        throw new InvalidOperationException($"Önceki bir oturumdan DNS yedeği kalmış ({dns.BackupFile}); DNS hâlâ değiştirilmiş olabilir. Önce: yolacdpi dns revert --yes");

    // Tek geri alma yolu (session.Cleanup): Ctrl+C, pencere kapatma, oturum kapanışı, hata — hepsi buraya gelir.
    using var session = new RunSession(paths, eng, sel, profile, dnsMode, Console.WriteLine);
    var logFile = session.LogFile;
    // Pencere kapatılırken (CTRL_CLOSE) / oturum kapanırken Windows ~5 sn verir: geri almayı burada eşzamanlı yap.
    using var onClose = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGHUP, _ => session.Cleanup());
    using var onTerm = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGTERM, _ => session.Cleanup());
    var done = new TaskCompletionSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; done.TrySetResult(); };
    // `yolacdpi stop` başka bir pencereden bu dosyayı oluşturur → düzgün kapanış (DNS geri alınır).
    var stopFile = Path.Combine(paths.State, "stop-request");
    var pidFile = Path.Combine(paths.State, "run.pid");
    Directory.CreateDirectory(paths.State);
    File.Delete(stopFile);
    File.WriteAllText(pidFile, Environment.ProcessId.ToString());

    try
    {
        if (!await session.StartEngineAsync()) return 1;
        session.StartForwarder();
        if (dnsMode == "local")
        {
            var (ok, detail) = await session.SelfTestAsync();
            if (!ok) throw new InvalidOperationException($"DoH sunucularına ulaşılamadı ({detail}); sistem DNS'i değiştirilmedi.");
            Console.WriteLine($"DNS yönlendirici 127.0.0.1:53 / [::1]:53 hazır — deneme: {detail}");
        }
        session.ApplyDns();
        Console.WriteLine($"Çalışıyor: {session.Describe()}");
        Console.WriteLine($"Log: {logFile}\nDurdurmak için Ctrl+C. Pencereyi kapatmak da durdurur ve DNS'i geri alır.");
        while (!done.Task.IsCompleted && session.EngineRunning && !File.Exists(stopFile)) await Task.WhenAny(done.Task, Task.Delay(1000));
        if (File.Exists(stopFile)) Console.WriteLine("Durdurma isteği alındı (yolacdpi stop).");
        else if (!session.EngineRunning) Console.Error.WriteLine($"winws beklenmedik şekilde kapandı (çıkış kodu {session.EngineExitCode}).");
    }
    finally
    {
        session.Cleanup();
        File.Delete(stopFile);
        File.Delete(pidFile);
    }
    Console.WriteLine("Durduruldu.");
    return 0;
}

/// <summary>Çalışan `run`'a düzgün kapanma isteği gönderir ve kapanmasını bekler (DNS'i run kendisi geri alır).</summary>
async Task<int> StopCmd()
{
    if (Conflicts.ServiceState(SvcName) is "RUNNING" or "START_PENDING")
    {
        if (!Elevation.IsAdmin) throw new InvalidOperationException("yolacDpi servisi çalışıyor; durdurmak yönetici yetkisi ister (durdur.cmd bunu kendisi ister).");
        StopService(TimeSpan.FromSeconds(a.Int("--timeout", 40)));
        return 0;
    }
    var pidFile = Path.Combine(paths.State, "run.pid");
    if (!File.Exists(pidFile) || !int.TryParse(File.ReadAllText(pidFile), out var pid)) { Console.WriteLine("Çalışan bir yolacdpi run yok."); return 0; }
    System.Diagnostics.Process proc;
    try { proc = System.Diagnostics.Process.GetProcessById(pid); }
    catch { Console.WriteLine("Çalışan bir yolacdpi run yok (eski pid dosyası silindi)."); File.Delete(pidFile); return 0; }
    File.WriteAllText(Path.Combine(paths.State, "stop-request"), DateTime.Now.ToString("s"));
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(a.Int("--timeout", 20)));
    try { await proc.WaitForExitAsync(cts.Token); }
    catch (OperationCanceledException) { Console.Error.WriteLine($"yolacdpi run (PID {pid}) zamanında kapanmadı."); return 1; }
    Console.WriteLine($"yolacdpi run (PID {pid}) durdu.");
    return 0;
}

/// <summary>Yönlendiriciyi sistem DNS'ine dokunmadan, verilen portta çalıştırır (deneme için; yönetici gerekmez).</summary>
async Task<int> DnsServe()
{
    var p = LoadProfile();
    int port = a.Int("--port", 5353);
    using var fwd = new DohForwarder(DohForwarder.UpstreamsFrom(p.DnsServers), port, Console.WriteLine);
    fwd.Start();
    var (ok, detail) = await fwd.SelfTestAsync();
    Console.WriteLine($"127.0.0.1:{port} / [::1]:{port} dinleniyor (UDP+TCP). Deneme: {(ok ? "" : "BAŞARISIZ ")}{detail}");
    Console.WriteLine("Sistem DNS'i değiştirilmedi. Durdurmak için Ctrl+C.");
    var done = new TaskCompletionSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; done.TrySetResult(); };
    var seconds = a.Int("--seconds", 0);
    await (seconds > 0 ? Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(seconds))) : done.Task);
    var (q, h, f) = fwd.Stats;
    Console.WriteLine($"{q} sorgu, {h} önbellekten, {f} başarısız.");
    return ok ? 0 : 1;
}

int DnsCmd()
{
    var dns = new DnsManager(paths);
    switch (a.Sub)
    {
        case "status":
            PrintDns(dns.Snapshot());
            Console.WriteLine($"Yedek: {(dns.HasBackup ? dns.BackupFile : "yok")}");
            return 0;
        case "plan":
        {
            var p = LoadProfile();
            var snap = dns.Snapshot();
            Console.WriteLine("run (dns=local, varsayılan) yönlendiriciyi başlattıktan sonra şunları çalıştıracak:");
            foreach (var c in dns.PlanApplyLocal(snap, p.DnsServers)) Console.WriteLine("  " + c);
            Console.WriteLine("dns apply / run --dns windows (Windows yerleşik DoH) şunları çalıştıracak:");
            foreach (var c in dns.PlanApply(snap, p.DnsServers)) Console.WriteLine("  " + c);
            Console.WriteLine($"Önce mevcut ayarlar şuraya yedeklenir: {dns.BackupFile}");
            return 0;
        }
        case "apply":
        {
            RequireYesAdmin("dns apply");
            var p = LoadProfile();
            if (p.DnsServers.Count == 0) throw new InvalidOperationException($"{p.Id} profilinde DNS sunucusu yok.");
            dns.Apply(p.DnsServers);
            Console.WriteLine($"Uygulandı. Yedek: {dns.BackupFile}\nGeri almak için: yolacdpi dns revert --yes");
            PrintDns(dns.Snapshot());
            return 0;
        }
        case "revert":
            RequireYesAdmin("dns revert");
            foreach (var c in dns.PlanRevert(JsonCfg.Load<DnsSnapshot>(dns.BackupFile))) Console.WriteLine("  " + c);
            dns.Revert();
            Console.WriteLine("Geri alındı.");
            PrintDns(dns.Snapshot());
            return 0;
        default:
            return Help();
    }
}

// ---------------------------------------------------------------------------------------- servis

string AppDir() => Path.Combine(paths.Root, "app");
string ServiceExe() => Path.Combine(AppDir(), "yolacdpi.exe");

int ServiceCmd()
{
    var state = Conflicts.ServiceState(SvcName);
    switch (a.Sub)
    {
        case "status":
        {
            Console.WriteLine($"yolacDpi servisi: {state ?? "kurulu değil"}");
            if (state != null)
            {
                Console.WriteLine(Sc("qc", SvcName).Output.Trim());
                Console.WriteLine($"Servis logu: {Path.Combine(paths.State, "logs")}\\service-*.log");
            }
            return 0;
        }
        case "install":
        {
            RequireYesAdmin("service install");
            if (state != null) throw new InvalidOperationException($"yolacDpi servisi zaten kurulu ({state}). Yeni derleme için: yolacdpi service update --yes");
            var c = Conflicts.Detect();
            if (c.Count > 0) throw new InvalidOperationException($"Başka bir DPI aracı ya da açık bir 'yolacdpi run' penceresi var ({string.Join(", ", c)}). Önce onu kapatın (durdur.cmd).");
            var (_, _, profile) = Prepare(); // profil ve stratejiler geçerli mi — kurmadan önce
            CopyApp();
            var steps = InstallPlan(profile.Id);
            foreach (var s in steps) Console.WriteLine("  sc.exe " + ShowArgs(s));
            foreach (var s in steps)
            {
                var r = Sc(s);
                if (r.Code != 0) throw new InvalidOperationException($"sc.exe {s[0]} başarısız ({r.Code}): {r.Output.Trim()}");
            }
            Console.WriteLine($"Kuruldu: {SvcName} (otomatik başlangıç). Exe: {ServiceExe()}");
            Console.WriteLine("Geri almak için: yolacdpi service uninstall --yes  (ya da kurtar.cmd)");
            if (!a.Has("--no-start")) StartService();
            return 0;
        }
        case "start":
            RequireYesAdmin("service start");
            if (state == null) throw new InvalidOperationException("yolacDpi servisi kurulu değil (yolacdpi service install --profile ID --yes).");
            if (state == "RUNNING") { Console.WriteLine("Servis zaten çalışıyor."); return 0; }
            var conf = Conflicts.Detect().Where(x => !x.Contains(SvcName)).ToList();
            if (conf.Count > 0) throw new InvalidOperationException($"Başka bir DPI aracı çalışıyor ({string.Join(", ", conf)}); servis başlatılmadı.");
            StartService();
            return 0;
        case "stop":
            RequireYesAdmin("service stop");
            StopService(TimeSpan.FromSeconds(a.Int("--timeout", 40)));
            return 0;
        case "update":
        {
            RequireYesAdmin("service update");
            if (state == null) throw new InvalidOperationException("yolacDpi servisi kurulu değil.");
            bool wasRunning = state is "RUNNING" or "START_PENDING";
            if (wasRunning) StopService(TimeSpan.FromSeconds(40));
            CopyApp();
            if (wasRunning) StartService();
            return 0;
        }
        case "uninstall":
        {
            RequireYesAdmin("service uninstall");
            if (state == null) Console.WriteLine("yolacDpi servisi zaten kurulu değil.");
            else
            {
                StopService(TimeSpan.FromSeconds(40));
                var r = Sc("delete", SvcName);
                Console.WriteLine(r.Code == 0 ? "Servis silindi." : $"sc.exe delete başarısız ({r.Code}): {r.Output.Trim()}");
                if (r.Code != 0) return 1;
            }
            var dns = new DnsManager(paths);
            if (dns.HasBackup) { dns.Revert(); Console.WriteLine("Kalan DNS yedeği geri yüklendi."); }
            PrintDns(dns.Snapshot());
            return 0;
        }
        default:
            return Help();
    }
}

List<string[]> InstallPlan(string profileId) =>
[
    ["create", SvcName, "binPath=", $"\"{ServiceExe()}\" service-run --profile {profileId}", "start=", "auto", "DisplayName=", "yolacDpi"],
    ["description", SvcName, $"zapret winws + yerel DoH DNS yönlendirici (profil {profileId}). Durunca DNS eski haline döner. Kaldırma: yolacdpi service uninstall --yes"],
    // Çökme (süreç durum bildirmeden kapanırsa) → 5 sn, 30 sn, sonra her seferinde 60 sn sonra yeniden başlat; sayaç 1 günde sıfırlanır.
    // Yapılandırma/çakışma hatasında servis hata koduyla "durdu" der; bu kurtarma eylemini TETİKLEMEZ (sonsuz döngü olmaz).
    ["failure", SvcName, "reset=", "86400", "actions=", "restart/5000/restart/30000/restart/60000"],
];

void CopyApp()
{
    var src = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd('\\');
    var dst = Path.GetFullPath(AppDir()).TrimEnd('\\');
    if (string.Equals(src, dst, StringComparison.OrdinalIgnoreCase)) return;
    foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
    {
        var to = Path.Combine(dst, Path.GetRelativePath(src, f));
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Copy(f, to, overwrite: true);
    }
    Console.WriteLine($"Kopyalandı: {src} → {dst}");
}

void StartService()
{
    var r = Sc("start", SvcName);
    if (r.Code != 0 && !r.Output.Contains("1056")) // 1056: zaten çalışıyor
        throw new InvalidOperationException($"sc.exe start başarısız ({r.Code}): {r.Output.Trim()}");
    var st = WaitService(s => s is "RUNNING" or "STOPPED", TimeSpan.FromSeconds(30));
    if (st != "RUNNING") throw new InvalidOperationException($"Servis başlamadı (durum {st}). Log: {Path.Combine(paths.State, "logs")}\\service-*.log");
    Console.WriteLine("Servis çalışıyor. DNS, DoH sunucularına ulaşılınca birkaç saniye içinde 127.0.0.1'e çevrilir (yolacdpi status).");
}

void StopService(TimeSpan timeout)
{
    var st = Conflicts.ServiceState(SvcName);
    if (st is null or "STOPPED") { Console.WriteLine($"yolacDpi servisi zaten çalışmıyor ({st ?? "kurulu değil"})."); return; }
    Sc("stop", SvcName);
    st = WaitService(s => s == "STOPPED", timeout);
    if (st != "STOPPED") throw new InvalidOperationException($"Servis {timeout.TotalSeconds:0} sn içinde durmadı (durum {st}). Gerekirse: kurtar.cmd");
    Console.WriteLine("Servis durdu (DNS eski haline döndü).");
}

string? WaitService(Func<string?, bool> done, TimeSpan timeout, string? name = null)
{
    var sw = Stopwatch.StartNew();
    string? st;
    while (!done(st = Conflicts.ServiceState(name ?? SvcName)) && sw.Elapsed < timeout) Thread.Sleep(500);
    return st;
}

static (int Code, string Output) Sc(params string[] args)
{
    var psi = new ProcessStartInfo("sc.exe") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
    foreach (var x in args) psi.ArgumentList.Add(x);
    using var p = Process.Start(psi)!;
    var o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
    p.WaitForExit();
    return (p.ExitCode, o);
}

static string ShowArgs(string[] s) => string.Join(' ', s.Select(x => x.Contains(' ') || x.Contains('"') ? "\"" + x.Replace("\"", "\\\"") + "\"" : x));

/// <summary>SCM tarafından çalıştırılan servis gövdesi. Pencere yok; her şey state/logs/service-*.log'a yazılır.</summary>
int ServiceRun()
{
    var logDir = Path.Combine(paths.State, "logs");
    Directory.CreateDirectory(logDir);
    var logGate = new object();
    void Log(string s)
    {
        lock (logGate)
            try { File.AppendAllText(Path.Combine(logDir, $"service-{DateTime.Now:yyyyMMdd}.log"), $"{DateTime.Now:s} {s}{Environment.NewLine}"); } catch { }
    }

    return WinService.Run(SvcName, async (ctx, ct) =>
    {
        Log($"servis başlıyor (PID {Environment.ProcessId}, profil {a.Get("--profile")})");
        RunSession? session = null;
        try
        {
            // --- Yapılandırma/çakışma denetimi: başarısızsa hata koduyla dur, yeniden deneme (kurtarma eylemi) YOK.
            WinwsEngine eng; Selection sel; IspProfile profile;
            try { (eng, sel, profile) = Prepare(); }
            catch (Exception ex) { Log($"HATA (yapılandırma): {ex.Message}"); return 2; }
            var conf = Conflicts.Detect();
            if (conf.Count > 0) { Log($"HATA: başka bir DPI aracı çalışıyor ({string.Join(", ", conf)}); servis başlamadı."); return 3; }
            var bad = sel.HasEngine ? eng.VerifyBinaries() : [];
            if (bad.Count > 0) { Log($"HATA: motor ikilileri doğrulanamadı: {string.Join("; ", bad)}"); return 4; }
            var dnsMode = profile.DnsMode ?? "local";

            // --- Önceki oturum düzgün kapanmadıysa (elektrik kesintisi, çökme) önce eski DNS'i geri yükle.
            var dns = new DnsManager(paths);
            if (dnsMode != "none" && dns.HasBackup)
            {
                Log("önceki oturumdan DNS yedeği kalmış; önce eski ayarlar geri yükleniyor");
                dns.Revert();
            }

            session = new RunSession(paths, eng, sel, profile, dnsMode, Log);
            File.Delete(Path.Combine(paths.State, "service-ready"));
            if (!await session.StartEngineAsync()) return 5; // winws hemen kapandı: büyük olasılıkla yapılandırma; yeniden deneme yok
            session.StartForwarder();
            ctx.ReportRunning();
            Log($"çalışıyor: {session.Describe()}");

            // --- Açılışta ağ henüz hazır olmayabilir: DoH'a ulaşılana kadar bekle; o zamana dek sistem DNS'i değişmez.
            for (int i = 0; !ct.IsCancellationRequested; i++)
            {
                var (ok, detail) = await session.SelfTestAsync();
                if (ok) { Log($"DoH denemesi başarılı: {detail}"); break; }
                if (i % 12 == 0) Log($"DoH sunucularına henüz ulaşılamıyor ({detail}); 5 sn sonra yeniden denenecek. Sistem DNS'i değiştirilmedi.");
                try { await Task.Delay(5000, ct); } catch (OperationCanceledException) { }
            }
            if (!ct.IsCancellationRequested)
            {
                session.ApplyDns();
                File.WriteAllText(Path.Combine(paths.State, "service-ready"), Environment.ProcessId.ToString());
                Log($"servis hazır (dns={dnsMode})");
            }

            while (!ct.IsCancellationRequested && session.EngineRunning)
                try { await Task.Delay(1000, ct); } catch (OperationCanceledException) { }

            if (ct.IsCancellationRequested) { Log("durdurma isteği alındı"); return 0; }
            Log($"winws beklenmedik şekilde kapandı (çıkış kodu {session.EngineExitCode}); Windows servisi yeniden başlatacak");
            return WinService.Crash;
        }
        catch (Exception ex)
        {
            Log($"HATA: {ex}");
            return WinService.Crash;
        }
        finally
        {
            try { File.Delete(Path.Combine(paths.State, "service-ready")); }
            finally { session?.Cleanup(); }
            Log("servis durdu");
        }
    });
}

// ---------------------------------------------------------------------------------------- tek tıkla kurulum

/// <summary>
/// Teşhis → (gerekirse) strateji arama → auto profili → servis → doğrulama.
/// Kendi servisimiz çalışıyorsa ölçüm için geçici durdurulur; bir şey ters giderse eski haline döndürülür.
/// Başka araçları (SplitCord, GoodbyeDPI) durdurmaz; varsa başlamayı reddeder.
/// </summary>
async Task<int> SetupCmd()
{
    RequireYesAdmin("setup");
    using var setupLock = new FileStream(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "yolacDpi-setup.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    var outDir = Path.Combine(paths.Results, "setup");
    Directory.CreateDirectory(outDir);
    var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
    using var logw = new StreamWriter(Path.Combine(outDir, $"{stamp}-setup.log")) { AutoFlush = true };
    void Log(string x) { Console.WriteLine(x); lock (logw) logw.WriteLine(x); }
    void Step(string x) { Log(""); Log("=== " + x); }

    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); Log("İptal isteniyor (Ctrl+C)…"); };

    var svcState = Conflicts.ServiceState(SvcName);
    bool wasRunning = svcState is "RUNNING" or "START_PENDING";
    string? oldBinPath = svcState == null ? null : ServiceBinPath();
    var oldStartMode = svcState == null ? "auto" : ServiceStartMode();
    bool committed = false, serviceTouched = false;
    FileSnapshot? snapshot = null;

    try
    {
        Step("0/5 Hazırlık");
        if (wasRunning) { Log("yolacDpi servisi ölçüm için geçici olarak durduruluyor (DNS eski haline döner)."); StopService(TimeSpan.FromSeconds(40)); }
        var conf = Conflicts.Detect().Where(x => !x.Contains(SvcName)).ToList();
        if (conf.Count > 0)
            throw new InvalidOperationException($"Başka bir DPI aracı çalışıyor ({string.Join(", ", conf)}). Ölçüm yanlış çıkar; önce onu kapatın. Bu araç başka araçları kendiliğinden durdurmaz.");
        var dns = new DnsManager(paths);
        if (dns.HasBackup)
            throw new InvalidOperationException($"Önceki bir oturumdan DNS yedeği kalmış ({dns.BackupFile}). Önce kurtar.cmd ya da: yolacdpi dns revert --yes");
        var eng = LoadEngine();
        var bad = eng.VerifyBinaries();
        if (bad.Count > 0) throw new InvalidOperationException("Motor dosyaları doğrulanamadı: " + string.Join("; ", bad) + ". README'deki kurulum adımlarına bakın.");
        var domains = ProbeRunner.LoadDomains(a.Get("--domains") ?? Path.Combine(paths.Config, "domains.txt"))
            .Where(d => d.Group is "target" or "control").ToList();
        if (!domains.Any(d => d.Group == "target") || !domains.Any(d => d.Group == "control"))
            throw new InvalidDataException("Kurulum ölçümünde hedef ve kontrol alan adları gerekli.");
        bool quicOk = System.Net.Quic.QuicConnection.IsSupported;

        // ---------------------------------------------------------------- 1) teşhis
        Step("1/5 Teşhis: bağlantı hiçbir araç olmadan ölçülüyor (~1 dk)");
        var before = await ProbeRunner.RunAsync(domains, new ProbeOptions { Trials = 3, Parallel = 4, Timeout = TimeSpan.FromSeconds(5), Quic = quicOk, CheckDns = true }, "setup-once", Log, stun: false);
        ProbeRunner.Save(before, outDir);
        cts.Token.ThrowIfCancellationRequested();
        Log("");
        ProbeRunner.PrintTable(before, Log);
        var d = Diagnose(before);
        Log("");
        Log($"Sonuç: DNS engeli {(d.Dns ? "VAR" : "yok")} · site adına göre kesme (SNI) {(d.Sni ? "VAR" : "yok")} · QUIC engeli {(d.Quic ? "VAR" : quicOk ? "yok" : "ölçülemedi")} · IP engeli {(d.Ip.Count > 0 ? "VAR: " + string.Join(", ", d.Ip) : "yok")}");
        if (before.Sinkholes.Count > 0) Log($"Sahte DNS adresi (sinkhole): {string.Join(", ", before.Sinkholes)}");
        if (d.ControlsBroken)
            throw new InvalidOperationException("Kontrol siteleri (engelsiz siteler) de açılmıyor; internet bağlantısında genel bir sorun var. Bağlantı düzelince tekrar deneyin.");
        if (d.Ip.Count > 0)
            Log($"UYARI: {string.Join(", ", d.Ip)} IP adresinden engelli görünüyor. Bu yöntem IP engelini aşamaz; bu adlar düzelmeyebilir.");
        if (!d.Dns && !d.Sni && !d.Quic)
        {
            Log("Engel bulunamadı. Servis ağ ayarlarını değiştirmeden bekleme modunda kurulacak.");
        }
        if (d.Dns && !d.DohCloudflare && !d.DohGoogle)
            Log("UYARI: Şifreli DNS (DoH) sunucularına ulaşılamıyor; DNS engeli bu araçla düzeltilemeyecek.");

        // ---------------------------------------------------------------- 2) arama
        Strategy? tls = null, quic = null;
        if (d.Sni || (d.Quic && quicOk))
        {
            Step($"2/5 Strateji arama ({(a.Has("--full") ? "tüm adaylar" : "ilk kusursuz adayda durur")}; her aday ~15 sn, bu sırada bağlantı kısa süre aksayabilir)");
            var cat = JsonCfg.Load<StrategyCatalog>(Path.Combine(paths.Strategies, "winws.json"));
            var finder = new StrategyFinder(paths, eng, cat, Log) { EarlyStop = !a.Has("--full") };
            List<FindRow> rows;
            (rows, tls, quic) = await finder.RunAsync(domains, [], cts.Token, searchTls: d.Sni, searchQuic: d.Quic && quicOk);
            JsonCfg.Save(Path.Combine(outDir, $"{stamp}-find.json"), new { date = DateTime.Now, tls = tls?.Id, quic = quic?.Id, rows });
            if (d.Sni && tls == null)
            {
                if (!d.Dns) throw new InvalidOperationException("Hiçbir strateji site adına göre kesmeyi aşamadı. Bu bağlantı için katalogda uygun yöntem yok (config/strategies/winws.json).");
                Log("UYARI: Hiçbir strateji site adına göre kesmeyi aşamadı; yalnızca DNS düzeltmesi uygulanacak.");
            }
        }
        else Step("2/5 Paket stratejisi arama gerekmiyor");
        cts.Token.ThrowIfCancellationRequested();

        // ---------------------------------------------------------------- 3) profil
        Step("3/5 Profil yazılıyor");
        var dnsServers = d.DohCloudflare || !d.DohGoogle
            ? new List<string> { "1.1.1.1", "1.0.0.1", "2606:4700:4700::1111", "2606:4700:4700::1001" }
            : new List<string> { "8.8.8.8", "8.8.4.4", "2001:4860:4860::8888", "2001:4860:4860::8844" };
        var profile = new IspProfile
        {
            Id = "auto",
            Name = $"Otomatik (setup {DateTime.Now:yyyy-MM-dd HH:mm})",
            Notes = $"setup ölçümü: DNS engeli={d.Dns}, SNI={d.Sni}, QUIC={d.Quic}, IP engeli={string.Join(" ", d.Ip)}. Kayıtlar: results/setup/{stamp}-*",
            SinkholeIps = before.Sinkholes,
            DnsMode = d.Dns && (d.DohCloudflare || d.DohGoogle) ? "local" : "none",
            DnsServers = dnsServers,
            Lists = Directory.GetFiles(paths.Lists, "*.txt").Select(Path.GetFileName).OfType<string>().Order().ToList(),
            Tls = tls?.Id,
            Quic = quic?.Id,
        };
        if ((d.Dns || d.Sni || d.Quic) && profile.Tls == null && profile.Quic == null && profile.DnsMode == "none")
            throw new InvalidOperationException("Uygulanabilecek bir düzeltme bulunamadı (ne strateji ne DoH).");
        var profFile = Path.Combine(paths.Profiles, "auto.json");
        if (a.Has("--no-install"))
        {
            JsonCfg.Save(Path.Combine(paths.Profiles, "auto-candidate.json"), profile);
            Log("Aday profil auto-candidate.json'a yazıldı. Önceki servis ve etkin profil korunuyor.");
            return 0;
        }
        snapshot = new FileSnapshot(paths.Root, Path.Combine(outDir, stamp + "-rollback"));
        snapshot.CaptureFile("config/profiles/auto.json");
        if (!Path.GetFullPath(AppContext.BaseDirectory).TrimEnd('\\').Equals(Path.GetFullPath(AppDir()).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            snapshot.CaptureTree("app");
        JsonCfg.Save(profFile, profile);
        Log($"{profFile}: dns={profile.DnsMode} tls={profile.Tls ?? "-"} quic={profile.Quic ?? "-"}");

        // ---------------------------------------------------------------- 4) servis
        Step("4/5 Servis kuruluyor (yolacDpi, profil auto)");
        cts.Token.ThrowIfCancellationRequested();
        serviceTouched = true;
        if (svcState == null)
        {
            var conf2 = Conflicts.Detect();
            if (conf2.Count > 0) throw new InvalidOperationException($"Kurulum öncesi çakışma: {string.Join(", ", conf2)}");
            CopyApp();
            foreach (var st in InstallPlan("auto"))
            {
                var r = Sc(st);
                if (r.Code != 0) throw new InvalidOperationException($"sc.exe {st[0]} başarısız ({r.Code}): {r.Output.Trim()}");
            }
        }
        else
        {
            CopyApp();
            var r = Sc("config", SvcName, "binPath=", $"\"{ServiceExe()}\" service-run --profile auto", "start=", "auto");
            if (r.Code != 0) throw new InvalidOperationException($"sc.exe config başarısız ({r.Code}): {r.Output.Trim()}");
        }
        File.Delete(Path.Combine(paths.State, "service-ready"));
        StartService();

        // ---------------------------------------------------------------- 5) doğrulama
        Step("5/5 Doğrulama: aynı ölçüm servis çalışırken tekrarlanıyor");
        {
            var sw = Stopwatch.StartNew();
            var ready = Path.Combine(paths.State, "service-ready");
            while (!File.Exists(ready) && sw.Elapsed < TimeSpan.FromSeconds(60))
            {
                if (Conflicts.ServiceState(SvcName) != "RUNNING") throw new InvalidOperationException("Servis hazır olmadan durdu.");
                await Task.Delay(1000, cts.Token);
            }
            if (!File.Exists(ready)) throw new TimeoutException("Servis 60 saniye içinde DNS hazırlığını tamamlayamadı.");
        }
        var after = await ProbeRunner.RunAsync(domains, new ProbeOptions { Trials = 2, Parallel = 4, Timeout = TimeSpan.FromSeconds(5), Quic = quicOk, CheckDns = true }, "setup-sonra", _ => { }, stun: false);
        ProbeRunner.Save(after, outDir);
        cts.Token.ThrowIfCancellationRequested();
        ProbeRunner.PrintTable(after, Log);
        // Özet yalnızca "target" grubuna bakar: "blocked" örnekler (wattpad vb.) teşhis içindir, listelerde yoksa düzelmeleri beklenmez.
        int okBefore = before.Results.Count(r => r.Group == "target" && r.Verdict == "sorunsuz");
        int okAfter = after.Results.Count(r => r.Group == "target" && r.Verdict == "sorunsuz");
        int total = before.Results.Count(r => r.Group == "target");
        Log("");
        Log($"Sorunsuz açılan hedef: önce {okBefore}/{total} → sonra {okAfter}/{total}");
        if (!SetupVerification.Passed(domains, after) || Conflicts.ServiceState(SvcName) != "RUNNING")
            throw new InvalidOperationException("Son doğrulama başarısız. Hedefler ve kontrol siteleri birlikte geçmeli; önceki ayarlar geri yükleniyor.");
        profile.Verified = DateTimeOffset.Now.ToString("O");
        JsonCfg.Save(profFile, profile);
        committed = true;
        Log("Kurulum ve doğrulama tamam. Servis bilgisayar açılınca kendiliğinden başlar.");
        return 0;
    }
    finally
    {
        if (!committed)
        {
            try
            {
                if (serviceTouched)
                {
                    StopService(TimeSpan.FromSeconds(40));
                    var remainingDns = new DnsManager(paths);
                    if (remainingDns.HasBackup) remainingDns.Revert();
                }
                snapshot?.Restore();
                if (serviceTouched)
                {
                    var restore = oldBinPath == null ? Sc("delete", SvcName) :
                        Sc("config", SvcName, "binPath=", oldBinPath, "start=", oldStartMode);
                    if (restore.Code != 0 && !restore.Output.Contains("1060")) throw new InvalidOperationException(restore.Output);
                }
                if (wasRunning)
                {
                    Log("Önceki servis, uygulama ve profil geri yükleniyor.");
                    StartService();
                }
            }
            catch (Exception ex) { Log($"GERİ ALMA HATASI: {ex.Message}. Yedekler: {outDir}. kurtar.cmd ile DNS geri alınabilir."); throw; }
        }
    }
}

/// <summary>Kayıtlı bir probe raporu üzerinde setup'ın karar mantığını çalıştırır (sistemi değiştirmez).</summary>
int DiagnoseCmd()
{
    var f = a.Get("--report") ?? throw new ArgumentException("--report <probe .json dosyası> gerekli");
    var rep = ProbeRunner.Load(f);
    if (rep.Results.Count == 0) throw new InvalidDataException($"{f}: alan adı sonucu yok (eski ya da farklı biçimde bir rapor).");
    var d = Diagnose(rep);
    Console.WriteLine($"Rapor: {rep.Label} ({rep.Started:yyyy-MM-dd HH:mm}), {rep.Results.Count} alan adı");
    Console.WriteLine($"DNS engeli: {d.Dns}  SNI: {d.Sni}  QUIC: {d.Quic}  IP engeli: {(d.Ip.Count == 0 ? "-" : string.Join(", ", d.Ip))}");
    Console.WriteLine($"Kontrol siteleri bozuk: {d.ControlsBroken}  DoH Cloudflare: {d.DohCloudflare}  DoH Google: {d.DohGoogle}  Sinkhole: {string.Join(", ", rep.Sinkholes)}");
    Console.WriteLine("setup'ın yapacağı:");
    if (d.ControlsBroken) Console.WriteLine("  durur: genel bağlantı sorunu");
    else if (!d.Dns && !d.Sni && !d.Quic) Console.WriteLine("  bekleme modunda servis: engel yok, ağ ayarları değişmez");
    else
    {
        Console.WriteLine($"  TLS strateji araması: {(d.Sni ? "evet" : "hayır")}, QUIC araması: {(d.Quic ? "evet (QUIC destekleniyorsa)" : "hayır")}");
        Console.WriteLine($"  DNS modu: {(d.Dns && (d.DohCloudflare || d.DohGoogle) ? "local (DoH yönlendirici)" : "none")}");
    }
    return 0;
}

string? ServiceBinPath()
{
    var o = Sc("qc", SvcName).Output;
    var line = o.Split('\n').FirstOrDefault(l => l.Contains("BINARY_PATH_NAME"));
    return line?[(line.IndexOf(':') + 1)..].Trim();
}

string ServiceStartMode()
{
    var output = Sc("qc", SvcName).Output;
    var line = output.Split('\n').FirstOrDefault(l => l.Contains("START_TYPE")) ?? "";
    return line.Contains("DISABLED") ? "disabled" : line.Contains("DEMAND_START") ? "demand" : "auto";
}

static SetupDiag Diagnose(ProbeReport rep)
{
    var targets = rep.Results.Where(r => r.Group == "target").ToList();
    var controls = rep.Results.Where(r => r.Group == "control").ToList();
    bool DohOk(string resolver) => rep.Results.Any(r => r.Dns.Any(x => x.Resolver == resolver && x.Ok));
    return new SetupDiag(
        Dns: targets.Any(r => r.Verdict.Contains("DNS engeli")),
        Sni: targets.Any(r => r.Verdict.Contains("SNI-DPI") || r.Verdict.Contains("kararsız (TLS")),
        Quic: targets.Any(r => r.Verdict.Contains("QUIC engeli")),
        Ip: targets.Where(r => r.Verdict.Contains("IP engeli")).Select(r => r.Domain).ToList(),
        ControlsBroken: controls.Count == 0 || controls.Any(r => r.TlsOk == 0 || r.HttpOk == 0),
        DohCloudflare: DohOk("doh-cloudflare"),
        DohGoogle: DohOk("doh-google"));
}

// ---------------------------------------------------------------------------------------- kurtarma

/// <summary>
/// Bu aracın yaptığı her şeyi geri alır: servis, süreçler, DNS, durum dosyaları (+ isteğe bağlı SplitCord başlangıç türü).
/// --yes olmadan yalnızca planı gösterir. Adımlardan biri başarısız olsa da diğerlerine devam eder.
/// SplitCord'a ve onun winws'ine DOKUNMAZ (yalnızca --splitcord-auto ile başlangıç türü).
/// </summary>
int RecoverCmd()
{
    bool apply = a.Has("--yes");
    if (apply && !Elevation.IsAdmin) throw new InvalidOperationException("recover --yes yönetici yetkisi ister (kurtar.cmd bunu kendisi ister).");
    var steps = new List<(string Text, Action Act)>();
    var dns = new DnsManager(paths);

    // Güncel servis adı + eski sürümlerin adı ("yolacdpi").
    foreach (var name in new[] { SvcName, LegacySvcName })
    {
        if (Conflicts.ServiceState(name) == null) continue;
        steps.Add(($"{name} servisini durdur ve sil   (sc.exe stop {name}; sc.exe delete {name})", () =>
        {
            if (Conflicts.ServiceState(name) is not ("STOPPED" or null))
            {
                Sc("stop", name);
                if (WaitService(s => s is "STOPPED" or null, TimeSpan.FromSeconds(40), name) is not ("STOPPED" or null))
                    Console.WriteLine("    servis zamanında durmadı; süreci kapatılacak");
            }
            var r = Sc("delete", name);
            if (r.Code != 0 && !r.Output.Contains("1060")) throw new InvalidOperationException($"sc.exe delete: {r.Output.Trim()}");
        }));
    }

    var me = Environment.ProcessId;
    foreach (var p in ExeNames.SelectMany(Process.GetProcessesByName).Where(p => p.Id != me))
    {
        var pid = p.Id;
        steps.Add(($"yolacdpi sürecini kapat (PID {pid})", () => KillPid(pid)));
    }
    foreach (var p in Process.GetProcessesByName("winws"))
    {
        string? path = null;
        try { path = p.MainModule?.FileName; } catch { }
        if (path == null || !path.StartsWith(paths.Root, StringComparison.OrdinalIgnoreCase)) continue; // SplitCord vb. başkasının winws'i: dokunma
        var pid = p.Id;
        steps.Add(($"bu aracın winws sürecini kapat (PID {pid})", () => KillPid(pid)));
    }

    if (dns.HasBackup)
    {
        var b = JsonCfg.Load<DnsSnapshot>(dns.BackupFile);
        steps.Add(($"DNS'i yedekten geri yükle ({dns.BackupFile}):\n      " + string.Join("\n      ", dns.PlanRevert(b)), dns.Revert));
    }
    var loop = SafeLoopback(dns);
    steps.Add(("DNS'i hâlâ 127.0.0.1 / ::1 gösteren arayüzleri otomatiğe (DHCP) döndür" +
               (loop.Count == 0 ? "  (şu an böyle arayüz yok; yedek geri yüklendikten sonra yeniden bakılır)" : ":\n      " + string.Join("\n      ", loop.Select(DnsManager.PlanResetToDhcp))), () =>
    {
        var now = dns.LoopbackInterfaces();
        if (now.Count > 0) dns.ResetToDhcp(now); else dns.ClearCache();
    }));

    steps.Add(("winws kalmadıysa WinDivert sürücüsünü durdur   (sc.exe stop WinDivert; başka araç kullanıyorsa atlanır)", () =>
    {
        if (Process.GetProcessesByName("winws").Length + Process.GetProcessesByName("winws2").Length + Process.GetProcessesByName("goodbyedpi").Length > 0)
            Console.WriteLine("    başka bir WinDivert kullanıcısı açık; sürücüye dokunulmadı");
        else Sc("stop", "WinDivert");
    }));

    steps.Add(("durum dosyalarını temizle (state\\run.pid, state\\stop-request)", () =>
    {
        File.Delete(Path.Combine(paths.State, "run.pid"));
        File.Delete(Path.Combine(paths.State, "stop-request"));
    }));

    if (a.Has("--splitcord-auto"))
    {
        if (Conflicts.ServiceState("SplitCordDpiService") == null) Console.WriteLine("(SplitCord servisi kurulu değil; --splitcord-auto atlandı)");
        else steps.Add(("SplitCord servisini yeniden Otomatik başlatmaya al   (sc.exe config SplitCordDpiService start= auto)", () =>
        {
            var r = Sc("config", "SplitCordDpiService", "start=", "auto");
            if (r.Code != 0) throw new InvalidOperationException(r.Output.Trim());
        }));
    }

    Console.WriteLine(apply ? "Kurtarma uygulanıyor:" : "Kurtarma planı (hiçbir şey değiştirilmedi):");
    for (int i = 0; i < steps.Count; i++)
    {
        Console.WriteLine($"  {i + 1}. {steps[i].Text}");
        if (!apply) continue;
        try { steps[i].Act(); Console.WriteLine("     → tamam"); }
        catch (Exception ex) { Console.WriteLine($"     → HATA: {ex.Message}"); }
    }
    if (!apply)
    {
        Console.WriteLine("\nUygulamak için (yönetici): yolacdpi recover --yes   [--splitcord-auto]   — ya da kurtar.cmd");
        return 0;
    }
    Console.WriteLine();
    Console.WriteLine($"yolacDpi servisi: {Conflicts.ServiceState(SvcName) ?? "kurulu değil"}");
    var left = ExeNames.SelectMany(Process.GetProcessesByName).Where(p => p.Id != me).Select(p => p.Id).ToList();
    Console.WriteLine($"Kalan yolacdpi süreçleri: {(left.Count == 0 ? "yok" : string.Join(", ", left))}");
    var conf2 = Conflicts.Detect();
    Console.WriteLine($"Açık WinDivert kullanıcıları: {(conf2.Count == 0 ? "yok" : string.Join(", ", conf2))}");
    PrintDns(dns.Snapshot());
    Console.WriteLine("Bitti. Bilgisayar bu araçtan önceki ayarlarında.");
    return 0;
}

static List<DnsManager.IfRef> SafeLoopback(DnsManager dns)
{
    try { return dns.LoopbackInterfaces(); } catch { return []; }
}

static void KillPid(int pid)
{
    try
    {
        using var p = Process.GetProcessById(pid);
        p.Kill(entireProcessTree: true);
        p.WaitForExit(5000);
    }
    catch (ArgumentException) { } // zaten kapanmış
}

// ---------------------------------------------------------------------------------------- yardımcılar

WinwsEngine LoadEngine() => new(paths, JsonCfg.Load<EnginesConfig>(Path.Combine(paths.Config, "engines.json")).Winws);

IspProfile LoadProfile()
{
    var id = a.Get("--profile") ?? throw new ArgumentException("--profile gerekli (config/profiles/*.json)");
    var f = Path.Combine(paths.Profiles, id + ".json");
    if (!File.Exists(f)) throw new FileNotFoundException($"profil yok: {f}");
    return JsonCfg.Load<IspProfile>(f);
}

(WinwsEngine eng, Selection sel, IspProfile profile) Prepare()
{
    var eng = LoadEngine();
    var p = LoadProfile();
    var cat = JsonCfg.Load<StrategyCatalog>(Path.Combine(paths.Strategies, "winws.json"));
    Strategy? Pick(string kind, string? fromProfile)
    {
        var id = a.Get("--" + kind) ?? fromProfile;
        if (id == null || id == "none") return null;
        return cat.Find(kind, id) ?? throw new ArgumentException($"{kind} stratejisi bulunamadı: {id}");
    }
    var voiceId = a.Has("--voice") ? (a.Get("--voice-id") ?? p.Voice ?? cat.Voice.FirstOrDefault()?.Id) : null;
    var lists = p.Lists.Select(l => Path.Combine(paths.Lists, l)).Where(File.Exists).ToList();
    var sel = new Selection(Pick("tls", p.Tls), Pick("quic", p.Quic), voiceId == null ? null : cat.Find("voice", voiceId), lists, []);
    return (eng, sel, p);
}

void RequireYesAdmin(string what)
{
    if (!a.Has("--yes")) throw new InvalidOperationException($"{what} sistemi değiştirir. Onaylıyorsanız --yes ekleyin.");
    if (!Elevation.IsAdmin) throw new InvalidOperationException($"{what} yönetici yetkisi ister. Yönetici terminalinden çalıştırın.");
}

void RequireYesAdminNoConflict(string what)
{
    RequireYesAdmin(what);
    var c = Conflicts.Detect();
    if (c.Count > 0) throw new InvalidOperationException($"Başka bir DPI aracı çalışıyor ({string.Join(", ", c)}). İki WinDivert kullanıcısı çakışır; önce onu kapatın. Bu araç başka araçları kendiliğinden durdurmaz.");
}

static void PrintDns(DnsSnapshot s)
{
    Console.WriteLine("DNS (bağlı arayüzler):");
    foreach (var i in s.Interfaces)
        Console.WriteLine($"  [{i.Index}] {i.Alias,-12} v4: {string.Join(' ', i.V4),-30} v6: {string.Join(' ', i.V6)}  ({(i.StaticV4 + i.StaticV6).Length switch { 0 => "DHCP", _ => "statik" }})");
    var on = s.Doh.Where(d => d.AutoUpgrade).Select(d => d.ServerAddress).ToList();
    Console.WriteLine($"  DoH kayıtları: {s.Doh.Count}, otomatik yükseltme açık olan: {(on.Count == 0 ? "yok" : string.Join(' ', on))}");
}

sealed class Args(string[] raw)
{
    public string Command => raw.Length > 0 ? raw[0] : "help";
    public string? Sub => raw.Length > 1 && !raw[1].StartsWith("--") ? raw[1] : null;
    public bool Has(string f) => raw.Contains(f);
    public string? Get(string f) { var i = Array.IndexOf(raw, f); return i >= 0 && i + 1 < raw.Length && !raw[i + 1].StartsWith("--") ? raw[i + 1] : null; }
    public int Int(string f, int d) => int.TryParse(Get(f), out var v) ? v : d;
}

sealed record SetupDiag(bool Dns, bool Sni, bool Quic, List<string> Ip, bool ControlsBroken, bool DohCloudflare, bool DohGoogle);
