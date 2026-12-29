using System.Text.Json;
using System.Xml.Linq;
using System.Diagnostics;

// Fault-injection fixture for the shared runner's tests; these are synthetic protocol results.
if (args.Length < 3) return 2;
var mode = args[0];
var output = args[1].StartsWith("--results-directory=", StringComparison.Ordinal)
    ? args[1]["--results-directory=".Length..] : args[1];
var source = args[2];
if (mode == "unit-block-child")
{
    using var interference = new FileStream(".cis/native-interference.lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    File.WriteAllText(".cis/native-block-child.ready", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
    Thread.Sleep(Timeout.Infinite);
    return 1;
}
string? configuredFilter = null;
if (mode == "config-mutation")
{
    using var config = JsonDocument.Parse(File.ReadAllText(source));
    var settings = config.RootElement.GetProperty("stryker-config");
    if (File.Exists(".cis/configuration-probe"))
        File.WriteAllText(".cis/rendered-mutation-config.json", config.RootElement.GetRawText());
    source = settings.GetProperty("mutate")[0].GetString()!;
    configuredFilter = settings.GetProperty("test-case-filter").GetString();
    mode = "mutation";
}
Directory.CreateDirectory(output);
Directory.CreateDirectory(".cis");
if (File.Exists(".cis/environment-probe.json"))
{
    var names = JsonSerializer.Deserialize<string[]>(File.ReadAllText(".cis/environment-probe.json"))!;
    var values = names.ToDictionary(name => name, Environment.GetEnvironmentVariable);
    if (values.TryGetValue("PATH", out var path) && path is not null)
        values["PATH"] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(path)));
    File.WriteAllText(".cis/environment-observed.json", JsonSerializer.Serialize(values));
    File.AppendAllText(".cis/environment-launches.jsonl", JsonSerializer.Serialize(new { kind = mode, output = Path.GetFileName(output), values }) + "\n");
}
var localOverride = Path.Combine(".cis", "local", "fault-" + Path.GetFileName(source));
var overrideFile = File.Exists(localOverride) ? localOverride : Path.Combine(".cis", "fault-" + Path.GetFileName(source));
if (mode is "unit" or "mutation" && File.Exists(overrideFile))
{
    var fault = File.ReadAllText(overrideFile).Trim();
    if (fault.StartsWith(mode + ":", StringComparison.Ordinal)) mode = fault[(mode.Length + 1)..];
}
if (mode != "unit-with-coverage")
    File.AppendAllText(".cis/native-calls.log", mode + " " + source + " " + (configuredFilter ?? (args.Length > 3 ? args[3] : "")) + "\n");
if (mode == "unit-block")
{
    var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
    start.ArgumentList.Add(typeof(Program).Assembly.Location);
    foreach (var argument in new[] { "unit-block-child", output, source }) start.ArgumentList.Add(argument);
    start.Environment["DOTNET_ADD_GLOBAL_TOOLS_TO_PATH"] = "0";
    using var child = Process.Start(start)!;
    var wait = Stopwatch.StartNew();
    while (!File.Exists(".cis/native-block-child.ready") && !child.HasExited && wait.Elapsed < TimeSpan.FromSeconds(10)) Thread.Sleep(10);
    if (!File.Exists(".cis/native-block-child.ready")) return 2;
    var ready = ".cis/native-block-ready.json";
    File.WriteAllText(ready + ".tmp", JsonSerializer.Serialize(new { parent = Environment.ProcessId, child = child.Id }));
    File.Move(ready + ".tmp", ready, overwrite: true);
    Thread.Sleep(Timeout.Infinite);
    return 1;
}
if (mode == "recovery")
{
    if (File.Exists(".cis/recovery-failure")) { Console.Error.WriteLine("native-recovery-failed"); return 1; }
    File.Delete(".cis/instrumented"); Console.WriteLine("native-recovery-complete"); return 0;
}
if (mode == "recovery-failure") return 1;
if (mode == "unit-malformed") { File.WriteAllText(Path.Combine(output, "unit.trx"), "<TestRun>"); return 0; }
if (mode == "timeout")
{
    File.WriteAllText(".cis/instrumented", "active mutant");
    Thread.Sleep(Timeout.Infinite);
    return 1;
}
if (mode is "unit" or "unit-failure" or "unit-abort" or "unit-with-coverage")
{
    if (mode == "unit-with-coverage")
    {
        if (args.Length != 5) return 2;
        var coverage = Path.GetFullPath(args[4]);
        Directory.CreateDirectory(Path.GetDirectoryName(coverage)!);
        File.WriteAllBytes(coverage, File.ReadAllBytes(args[3]));
    }
    var failed = mode == "unit-failure" || File.Exists(".cis/instrumented");
    var passed = failed ? 0 : 1;
    var row = new XElement("UnitTestResult", new XAttribute("testName", "NativeFixtureChecks.Value"),
        new XAttribute("outcome", failed ? "Failed" : "Passed"), new XAttribute("duration", "00:00:00.001"));
    var summary = new XElement("ResultSummary", new XAttribute("outcome", mode == "unit-abort" ? "Aborted" : "Completed"),
        new XElement("Counters", new XAttribute("total", 1), new XAttribute("executed", 1),
            new XAttribute("passed", passed), new XAttribute("failed", 1 - passed)));
    new XDocument(new XElement("TestRun", new XElement("Results", row), summary)).Save(Path.Combine(output, "unit.trx"));
    Console.WriteLine("native-unit-complete");
    return failed ? 1 : 0;
}
if (mode is "mutation" or "survivor" or "pending" or "wrong-source" or "empty" or "reported-timeout")
{
    if (mode == "reported-timeout")
    {
        Console.Write("native-timeout-stdout-prefix" + new string('x', 160 * 1024));
        Console.WriteLine("native-timeout-stdout-tail");
        Console.Error.Write("native-timeout-stderr-prefix" + new string('y', 160 * 1024));
        Console.Error.WriteLine("native-timeout-stderr-tail");
    }
    var mutant = new
    {
        id = "0",
        mutatorName = "Boolean",
        replacement = "false",
        status = mode == "survivor" ? "Survived" : mode == "pending" ? "Pending" : mode == "reported-timeout" ? "Timeout" : "Killed",
        location = new { start = new { line = 1, column = 1 }, end = new { line = 1, column = 2 } },
        killedBy = mode is "survivor" or "reported-timeout" ? Array.Empty<string>() : new[] { "native-case" },
    };
    var files = new Dictionary<string, object>
    {
        [source.Replace('\\', '/')] = new { language = "cs", source = mode == "wrong-source" ? "different source" : File.ReadAllText(source), mutants = new[] { mutant }.Take(mode == "empty" ? 0 : 1).ToArray() },
    };
    Directory.CreateDirectory(Path.Combine(output, "reports"));
    File.WriteAllText(Path.Combine(output, "reports", "mutation-report.json"), JsonSerializer.Serialize(new { schemaVersion = "2", thresholds = new { high = 100, low = 90 }, files }));
    return mode == "survivor" ? 2 : 0;
}
return 2;
