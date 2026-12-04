using DpiTool.Probe;

namespace DpiTool.Installation;

public static class SetupVerification
{
    public static bool Passed(IReadOnlyList<DomainSpec> expected, ProbeReport report) =>
        expected.Any(d => d.Group == "target") && expected.Any(d => d.Group == "control") &&
        expected.Where(d => d.Group is "target" or "control").All(d =>
            report.Results.Any(r => r.Domain == d.Host && r.Group == d.Group &&
                r.Trials > 0 && r.TlsOk == r.Trials && r.HttpOk == r.Trials && r.Verdict == "sorunsuz"));
}
