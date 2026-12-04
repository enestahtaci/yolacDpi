using System.IO.Compression;
using System.Net;
using DpiTool.Cli;
using DpiTool.Config;
using DpiTool.Engine;
using DpiTool.Installation;
using DpiTool.Probe;

var testRoot = Path.Combine(Path.GetTempPath(), "yolacdpi-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(testRoot);
var failures = new List<string>();
int count = 0;
void Check(string name, Action test)
{
    count++;
    try { test(); Console.WriteLine("PASS " + name); }
    catch (Exception ex) { failures.Add(name); Console.WriteLine("FAIL " + name + ": " + ex.Message); }
}
void Assert(bool value) { if (!value) throw new Exception("Beklenen sonuç alınamadı."); }
void Throws(Action action)
{
    try { action(); } catch (InvalidDataException) { return; }
    throw new Exception("Geçersiz girdi reddedilmedi.");
}
try
{
    var paths = AppPaths.At(Path.Combine(testRoot, "Program Files", "yolacDpi"));
    var cfg = new WinwsConfig { FakeDir = "vendor/fake", Exe = "missing.exe" };
    Check("DNS-only session needs no driver, admin or executable", () =>
    {
        using var engine = new WinwsEngine(paths, cfg);
        using var session = new RunSession(paths, engine, new Selection(null, null, null, [], []), new IspProfile(), "local", _ => { });
        Assert(session.StartEngineAsync().GetAwaiter().GetResult());
        Assert(session.EngineRunning && engine.Pid == null);
    });
    Check("Idle service needs no packet engine", () =>
    {
        using var engine = new WinwsEngine(paths, cfg);
        using var session = new RunSession(paths, engine, new Selection(null, null, null, [], []), new IspProfile(), "none", _ => { });
        Assert(session.StartEngineAsync().GetAwaiter().GetResult() && session.EngineRunning);
    });
    Check("Program Files fake payload stays in one argument", () =>
    {
        using var engine = new WinwsEngine(paths, cfg);
        var args = engine.BuildArgs(new Selection(new Strategy { Args = "--dpi-desync=fake --dpi-desync-fake-tls={fake}/hello.bin" }, null, null, [], ["discord.com"]));
        Assert(args.Contains("--dpi-desync-fake-tls=" + paths.Resolve("vendor/fake") + "/hello.bin"));
        Assert(!args.Any(x => x.StartsWith("Files")));
    });
    Check("Rollback restores profile and binaries, removes new files", () =>
    {
        var root = Path.Combine(testRoot, "rollback");
        Directory.CreateDirectory(Path.Combine(root, "app"));
        File.WriteAllText(Path.Combine(root, "auto.json"), "old-profile");
        File.WriteAllText(Path.Combine(root, "app", "old.dll"), "old-binary");
        var snapshot = new FileSnapshot(root, Path.Combine(testRoot, "backup"));
        snapshot.CaptureFile("auto.json"); snapshot.CaptureTree("app");
        File.WriteAllText(Path.Combine(root, "auto.json"), "new-profile");
        File.WriteAllText(Path.Combine(root, "app", "old.dll"), "new-binary");
        File.WriteAllText(Path.Combine(root, "app", "new.dll"), "new");
        snapshot.Restore();
        Assert(File.ReadAllText(Path.Combine(root, "auto.json")) == "old-profile");
        Assert(File.ReadAllText(Path.Combine(root, "app", "old.dll")) == "old-binary");
        Assert(!File.Exists(Path.Combine(root, "app", "new.dll")));
        snapshot.Restore(); // retrying recovery is safe
    });
    Check("Rollback removes newly created auto profile", () =>
    {
        var root = Path.Combine(testRoot, "fresh"); Directory.CreateDirectory(root);
        var snapshot = new FileSnapshot(root, Path.Combine(testRoot, "fresh-backup"));
        snapshot.CaptureFile("auto.json"); File.WriteAllText(Path.Combine(root, "auto.json"), "new"); snapshot.Restore();
        Assert(!File.Exists(Path.Combine(root, "auto.json")));
    });
    foreach (var bad in new[] { "../escape", "..\\escape", "C:\\escape", "/escape", "name:stream" })
        Check("Reject package traversal " + bad, () => Throws(() => PackageFiles.SafePath(testRoot, bad)));
    Check("Archive extraction rejects traversal", () =>
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
            using (var writer = new StreamWriter(zip.CreateEntry("../escape.txt").Open())) writer.Write("no");
        stream.Position = 0;
        Throws(() => PackageFiles.Extract(stream, Path.Combine(testRoot, "zip")));
        Assert(!File.Exists(Path.Combine(testRoot, "escape.txt")));
    });
    Check("Wrong download hash is rejected", () =>
    {
        var file = Path.Combine(testRoot, "bad.zip"); File.WriteAllText(file, "tampered");
        Throws(() => PackageFiles.VerifyHash(file, new string('0', 64)));
    });
    List<DomainSpec> expected = [new("target.example", "target", "/"), new("control.example", "control", "/")];
    DomainResult Good(string host, string group) => new()
    {
        Domain = host, Group = group, Trials = 1, Verdict = "sorunsuz",
        Tls = [new(host, Outcome.Ok, true, 1, null, null, "TLS")],
        Http = [new(Outcome.Ok, 200, "2", 10, 10, false, false, 1, null)]
    };
    ProbeReport Report() => new() { Results = [Good("target.example", "target"), Good("control.example", "control")] };
    Check("Verified target and control pass", () => Assert(SetupVerification.Passed(expected, Report())));
    Check("Partial improvement does not pass installation", () =>
    {
        var report = Report(); report.Results[0].Verdict = "QUIC engeli";
        Assert(!SetupVerification.Passed(expected, report));
    });
    Check("Broken control triggers rollback", () =>
    {
        var report = Report(); report.Results[1].Http.Clear();
        Assert(!SetupVerification.Passed(expected, report));
    });
    Check("Missing probe results do not pass", () =>
    {
        var report = Report(); report.Results.RemoveAt(0);
        Assert(!SetupVerification.Passed(expected, report));
        Assert(!SetupVerification.Passed([], new ProbeReport()));
    });
    ProbeReport SharedDns(string verdict, string validity) => new()
    {
        Results = Enumerable.Range(0, 3).Select(i => new DomainResult
        {
            Domain = $"host{i}.example", Group = "target", DnsVerdict = verdict, Verdict = "sorunsuz",
            DnsValidity = new() { ["system"] = validity },
            Dns = [new DnsAnswer("system", true, [IPAddress.Parse("128.116.44.3")], null)]
        }).ToList()
    };
    Check("Shared Roblox CDN IP matching DoH is not a sinkhole", () =>
    {
        var report = SharedDns("aynı", "belirsiz(Reset)"); ProbeRunner.ApplySinkholes(report);
        Assert(report.Sinkholes.Count == 0 && report.Results.All(r => r.Verdict == "sorunsuz"));
    });
    Check("Shared CDN IP with valid certificate is not a sinkhole", () =>
    {
        var report = SharedDns("farklı ama geçerli (CDN)", "geçerli"); ProbeRunner.ApplySinkholes(report);
        Assert(report.Sinkholes.Count == 0 && report.Results.All(r => r.Verdict == "sorunsuz"));
    });
    Check("Shared untrusted DNS answer is still detected", () =>
    {
        var report = SharedDns("farklı, belirsiz(Timeout)", "belirsiz(Timeout)"); ProbeRunner.ApplySinkholes(report);
        Assert(report.Sinkholes.Count == 1 && report.Results.All(r => r.Verdict == "DNS engeli"));
    });
}
finally
{
    // This GUID directory is created by this test process, never a caller-supplied path.
    Directory.Delete(testRoot, true);
}
Console.WriteLine($"{count - failures.Count}/{count} test geçti.");
return failures.Count == 0 ? 0 : 1;
