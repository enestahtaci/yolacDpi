using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using DpiTool.Config;

namespace DpiTool.Engine;

/// <summary>Hangi bileşenler hangi stratejiyle çalışacak.</summary>
public sealed record Selection(Strategy? Tls, Strategy? Quic, Strategy? Voice, IReadOnlyList<string> HostlistFiles, IReadOnlyList<string> HostlistDomains)
{
    public bool HasEngine => Tls != null || Quic != null || Voice != null;
}

/// <summary>
/// zapret winws'i bu aracın ALT SÜRECİ olarak çalıştırır. Süreç bir Job Object'e bağlanır:
/// araç kapanırsa/çökerse Windows winws'i de kapatır (yetim kalmaz).
/// </summary>
public sealed class WinwsEngine : IDisposable
{
    readonly AppPaths _paths;
    readonly WinwsConfig _cfg;
    Process? _proc;
    IntPtr _job;
    StreamWriter? _log;

    public WinwsEngine(AppPaths paths, WinwsConfig cfg) { _paths = paths; _cfg = cfg; }

    public string ExePath => _paths.Resolve(_cfg.Exe);
    public bool IsRunning => _proc is { HasExited: false };
    public int? Pid => IsRunning ? _proc!.Id : null;

    /// <summary>winws komut satırını kurar. Her bileşen ayrı bir winws profili (--new) olur.</summary>
    public List<string> BuildArgs(Selection s)
    {
        var a = new List<string>();
        var wfTcp = new List<string>();
        var wfUdp = new List<string>();
        if (s.Tls != null) wfTcp.Add("80,443");
        if (s.Quic != null) wfUdp.Add("443");
        if (wfTcp.Count > 0) a.Add($"--wf-tcp={string.Join(',', wfTcp)}");
        if (wfUdp.Count > 0) a.Add($"--wf-udp={string.Join(',', wfUdp)}");
        if (s.Voice != null)
        {
            // Discord ses el sıkışması (IP Discovery) ve STUN'u çekirdek düzeyinde ayıklayan filtreler;
            // tüm UDP akışını kullanıcı alanına çekmez.
            a.Add($"--wf-raw-part=@{Path.Combine(_paths.Config, "windivert", "discord_media.txt")}");
            a.Add($"--wf-raw-part=@{Path.Combine(_paths.Config, "windivert", "stun.txt")}");
        }

        var hosts = new List<string>();
        foreach (var f in s.HostlistFiles) hosts.Add($"--hostlist={f}");
        if (s.HostlistDomains.Count > 0) hosts.Add($"--hostlist-domains={string.Join(',', s.HostlistDomains)}");

        bool first = true;
        void Profile(IEnumerable<string> filter, Strategy st, bool useHosts)
        {
            if (!first) a.Add("--new");
            first = false;
            a.AddRange(filter);
            if (useHosts) a.AddRange(hosts);
            a.AddRange(Expand(st.Args));
        }
        if (s.Tls != null) Profile(["--filter-tcp=80,443"], s.Tls, true);
        if (s.Quic != null) Profile(["--filter-udp=443", "--filter-l7=quic"], s.Quic, true);
        // Ses trafiğinde alan adı yok; hostlist uygulanamaz. Filtre yalnızca Discord IP Discovery + STUN.
        if (s.Voice != null) Profile(["--filter-udp=19294-19344,50000-65535", "--filter-l7=discord,stun"], s.Voice, false);
        if (first) throw new InvalidOperationException("Hiçbir bileşen seçilmedi (tls/quic/voice).");
        return a;
    }

    // Split the template BEFORE expanding paths: Program Files contains spaces.
    IEnumerable<string> Expand(string args) => SplitArgs(args).Select(x => x.Replace("{fake}", _paths.Resolve(_cfg.FakeDir)));

    static IEnumerable<string> SplitArgs(string s)
    {
        var cur = new System.Text.StringBuilder();
        bool q = false;
        foreach (var c in s)
        {
            if (c == '"') { q = !q; continue; }
            if (char.IsWhiteSpace(c) && !q) { if (cur.Length > 0) { yield return cur.ToString(); cur.Clear(); } continue; }
            cur.Append(c);
        }
        if (cur.Length > 0) yield return cur.ToString();
    }

    /// <summary>engines.json'daki SHA256 değerleriyle ikilileri doğrular. Uyuşmazlık varsa başlatma.</summary>
    public List<string> VerifyBinaries()
    {
        var problems = new List<string>();
        var dir = Path.GetDirectoryName(ExePath)!;
        foreach (var (file, expected) in _cfg.Sha256)
        {
            var p = Path.Combine(dir, file);
            if (!File.Exists(p)) { problems.Add($"{file}: bulunamadı"); continue; }
            using var fs = File.OpenRead(p);
            var actual = Convert.ToHexStringLower(SHA256.HashData(fs));
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) problems.Add($"{file}: SHA256 uyuşmuyor ({actual})");
        }
        return problems;
    }

    public void Start(Selection s, string logFile)
    {
        if (IsRunning) throw new InvalidOperationException("winws zaten çalışıyor");
        if (!Elevation.IsAdmin) throw new InvalidOperationException("winws yönetici yetkisi ister (WinDivert sürücüsü). Aracı yönetici terminalinden çalıştırın.");
        var bad = VerifyBinaries();
        if (bad.Count > 0) throw new InvalidOperationException("Motor ikilileri doğrulanamadı: " + string.Join("; ", bad));

        var psi = new ProcessStartInfo
        {
            FileName = ExePath,
            WorkingDirectory = Path.GetDirectoryName(ExePath)!,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var arg in BuildArgs(s)) psi.ArgumentList.Add(arg);

        Directory.CreateDirectory(Path.GetDirectoryName(logFile)!);
        _log = new StreamWriter(logFile, append: true) { AutoFlush = true };
        _log.WriteLine($"# {DateTime.Now:s} winws {string.Join(' ', psi.ArgumentList)}");

        _proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        _proc.OutputDataReceived += (_, e) => { if (e.Data != null) lock (_log) _log.WriteLine(e.Data); };
        _proc.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (_log) _log.WriteLine("ERR " + e.Data); };
        _proc.Start();
        _job = JobObject.CreateKillOnClose();
        JobObject.Assign(_job, _proc.Handle);
        _proc.BeginOutputReadLine();
        _proc.BeginErrorReadLine();
    }

    /// <summary>winws başladıktan sonra kısa süre içinde kapandıysa (geçersiz argüman, sürücü hatası) false.</summary>
    public async Task<bool> WaitReadyAsync(TimeSpan settle)
    {
        await Task.Delay(settle);
        return IsRunning;
    }

    public int? ExitCode => _proc is { HasExited: true } ? _proc.ExitCode : null;

    public void Stop()
    {
        if (_proc != null)
        {
            try { if (!_proc.HasExited) { _proc.Kill(entireProcessTree: true); _proc.WaitForExit(5000); } } catch { }
            _proc.Dispose();
            _proc = null;
        }
        if (_job != IntPtr.Zero) { JobObject.Close(_job); _job = IntPtr.Zero; }
        _log?.Dispose();
        _log = null;
    }

    public void Dispose() => Stop();
}

public static class Elevation
{
    public static bool IsAdmin => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
}

/// <summary>Başka bir WinDivert kullanıcısı varsa ikinci bir motor başlatılmaz (çakışır).</summary>
public static class Conflicts
{
    // "yolacDpi" (eski adı "dpitool"): bu aracın kendi servisi. Servis çalışırken konsoldan ikinci bir run/find başlatılmaz.
    static readonly string[] Services = ["SplitCordDpiService", "GoodbyeDPI", "zapret", "winws1", "winws2", "yolacDpi", "dpitool"];

    public static List<string> Detect(int? ownPid = null)
    {
        var found = new List<string>();
        foreach (var name in new[] { "winws", "winws2", "goodbyedpi", "ciadpi" })
            foreach (var p in Process.GetProcessesByName(name))
                if (p.Id != ownPid) found.Add($"süreç {p.ProcessName} (PID {p.Id})");
        foreach (var svc in Services)
        {
            var st = ServiceState(svc);
            if (st == "RUNNING") found.Add($"servis {svc} çalışıyor");
        }
        return found;
    }

    /// <summary>sc.exe query ile servis durumu (yalnızca okuma).</summary>
    public static string? ServiceState(string name)
    {
        try
        {
            var psi = new ProcessStartInfo("sc.exe", $"query \"{name}\"") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi)!;
            var o = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode != 0) return null;
            var line = o.Split('\n').FirstOrDefault(l => l.Contains("STATE"));
            // "        STATE              : 4  RUNNING \r" → satır sonundaki boşluk/CR'yi önce kırp.
            return line?.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        }
        catch { return null; }
    }
}

static class JobObject
{
    const int JobObjectExtendedLimitInformation = 9;
    const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;

    [StructLayout(LayoutKind.Sequential)]
    struct BASIC { public long PerProcessUserTimeLimit, PerJobUserTimeLimit; public uint LimitFlags; public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize; public uint ActiveProcessLimit; public UIntPtr Affinity; public uint PriorityClass, SchedulingClass; }
    [StructLayout(LayoutKind.Sequential)]
    struct IO { public ulong a, b, c, d, e, f; }
    [StructLayout(LayoutKind.Sequential)]
    struct EXTENDED { public BASIC Basic; public IO Io; public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed; }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string? name);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetInformationJobObject(IntPtr job, int cls, ref EXTENDED info, uint len);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr proc);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr h);

    public static IntPtr CreateKillOnClose()
    {
        var job = CreateJobObject(IntPtr.Zero, null);
        if (job == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
        var info = new EXTENDED { Basic = new BASIC { LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE } };
        if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref info, (uint)Marshal.SizeOf<EXTENDED>()))
            throw new System.ComponentModel.Win32Exception();
        return job;
    }

    public static void Assign(IntPtr job, IntPtr proc)
    {
        if (!AssignProcessToJobObject(job, proc)) throw new System.ComponentModel.Win32Exception();
    }

    public static void Close(IntPtr job) => CloseHandle(job);
}
