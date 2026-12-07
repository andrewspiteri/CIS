using Cis.Abstractions;
using Cis.Modules.Repository;
using Cis.Modules.Security;
using Cis.Modules.Workflow;
using System.Text.Json;
using Xunit;

namespace Cis.Modules.Security.Tests;

public sealed class SecurityServiceTests
{
    [Theory]
    [InlineData("none", "recommendation", null, "low")]
    [InlineData(null, "recommendation", null, "low")]
    [InlineData("warning", "recommendation", null, "medium")]
    [InlineData("none", "recommendation", "9.1", "critical")]
    public void SarifValidInformationalLevelsRetainSecuritySeverityPrecedence(string? level, string problem, string? security, string expected)
    {
        using var repository = TestRepository.Create();
        const string path = ".cis/local/security/results/sarif.json";
        var metadata = new Dictionary<string, string> { ["problem.severity"] = problem };
        if (security is not null) metadata["security-severity"] = security;
        repository.Write(path, JsonSerializer.Serialize(new { runs = new[] { new
        {
            tool = new { driver = new { name = "CodeQL", rules = new[] { new { id = "fixture", properties = metadata } } } },
            results = new[] { new { ruleId = "fixture", level, message = new { text = "Synthetic severity protocol" } } }
        } } }));
        var execution = new SarifSecurityResultAdapter().Read(new(repository.Path, Suite("sarif"), Path.Combine(repository.Path, path)));
        Assert.Equal(expected, Assert.Single(execution.Findings).Severity);
        Assert.NotEqual(SecurityFailureKind.InvalidEvidence, execution.FailureKind);
    }

    [Fact]
    public void AdoptedScannerExitOneRetainsFreshFindingsAndFailure()
    {
        using var repository = TestRepository.Create();
        const string report = ".cis/local/security/results/semgrep.json";
        repository.Write(".cis/engineering-defaults.json", """{"schemaVersion":1,"requireTaskCompletion":true,"additionalGates":[]}""");
        repository.Write("docs/cis/references/security-suite-profile.md", Profile("semgrep-json", report));
        repository.Write("docs/cis/references/accepted-security-findings.md", Acceptances());
        repository.Write("scanner.ps1", """
            New-Item -ItemType Directory -Force .cis/local/security/results | Out-Null
            Set-Content .cis/local/security/results/semgrep.json '{"results":[{"check_id":"fixture.rule","path":"src/app.ts","start":{"line":1},"extra":{"severity":"ERROR","message":"Synthetic finding"}}]}'
            exit 1
            """);
        repository.Write("docs/cis/workflows/security-verification.md", Workflow().Replace("dotnet --version", "pwsh -NoProfile -File scanner.ps1", StringComparison.Ordinal));
        var run = new WorkflowService(new CisRepositoryContextResolver()).Run(repository.Path, "security-verification", "SEC-FINDING");
        var result = Service().Reconcile(repository.Path, run.RunId!);
        var suite = Assert.Single(result.Manifest!.Suites);
        Assert.Equal("high", Assert.Single(suite.Findings).Severity);
        Assert.NotEqual(SecurityFailureKind.InvalidEvidence, suite.FailureKind);
        Assert.Equal("failed", result.Manifest.Status);
    }

    [Fact]
    public void Inventory_ParsesAndPersistsProfile()
    {
        using var repository = TestRepository.Create();
        repository.Write("docs/cis/references/security-suite-profile.md", Profile("semgrep-json", ".cis/local/security/results/semgrep.json"));
        repository.Write("docs/cis/references/accepted-security-findings.md", Acceptances());

        var result = Service().Inventory(repository.Path);

        Assert.Equal("inventoried", result.Status);
        Assert.Equal("sast", Assert.Single(result.Suites).Category);
        Assert.True(File.Exists(Path.Combine(repository.Path, ".cis", "local", "security", "inventory.json")));
    }

    [Fact]
    public void ValidateStrict_RejectsEvidenceOutsideDerivedSecurityRoot()
    {
        using var repository = TestRepository.Create();
        repository.Write("docs/cis/references/security-suite-profile.md", Profile("semgrep-json", "reports/semgrep.json"));
        repository.Write("docs/cis/references/accepted-security-findings.md", Acceptances());

        var result = Service().Validate(repository.Path, strict: true);

        Assert.Equal("invalid", result.Status);
        Assert.Contains(result.Diagnostics, item => item.Contains(".cis/local/security", StringComparison.Ordinal));
    }

    [Fact]
    public void SemgrepAdapter_NormalizesFindingsAndHashesEvidence()
    {
        using var repository = TestRepository.Create();
        repository.Write(".cis/local/security/results/semgrep.json", """{"results":[{"check_id":"typescript.lang.security.audit","path":"src/app.ts","start":{"line":12},"extra":{"severity":"ERROR","message":"Unsafe use"}}]}""");
        var path = Path.Combine(repository.Path, ".cis", "local", "security", "results", "semgrep.json");

        var execution = new SemgrepJsonSecurityResultAdapter().Read(new(repository.Path, Suite("semgrep-json"), path));

        var finding = Assert.Single(execution.Findings);
        Assert.Equal("high", finding.Severity);
        Assert.Equal(64, finding.Fingerprint.Length);
        Assert.StartsWith("sha256:", Assert.Single(execution.Artifacts).Digest, StringComparison.Ordinal);
        Assert.Equal(71, Assert.Single(execution.Artifacts).Digest.Length);
    }

    [Fact]
    public void GitleaksAdapter_NeverPersistsSecretMaterial()
    {
        using var repository = TestRepository.Create();
        const string secret = "ghp_1234567890abcdefghijklmnopqrstuvwxyz";
        repository.Write(".cis/local/security/results/gitleaks.json", $$"""[{"RuleID":"github-pat","File":"fixture.env","StartLine":1,"Description":"token={{secret}}","Secret":"{{secret}}","Fingerprint":"fixture:github-pat:1"}]""");
        var path = Path.Combine(repository.Path, ".cis", "local", "security", "results", "gitleaks.json");

        var execution = new GitleaksJsonSecurityResultAdapter().Read(new(repository.Path, Suite("gitleaks-json", "secret", "gitleaks"), path));
        var serialized = System.Text.Json.JsonSerializer.Serialize(execution);

        Assert.DoesNotContain(secret, serialized, StringComparison.Ordinal);
        Assert.Contains("secret-like value", Assert.Single(execution.Findings).Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ExpiredOrWildcardAcceptance_IsInvalid()
    {
        using var repository = TestRepository.Create();
        repository.Write("docs/cis/references/accepted-security-findings.md", """
            | Finding ID | Scanner | Fingerprint | Classification | Reason | Accepted until | Owner | Approved by | Approval reference |
            |---|---|---|---|---|---|---|---|---|
            | SEC-001 | semgrep | wildcard-* | false-positive | fixture | 2000-01-01 | owner | approver | DEC-001 |
            """);

        var result = Service().ValidateExceptions(repository.Path, strict: true);

        Assert.Equal("invalid", result.Status);
        Assert.Contains(result.Diagnostics, item => item.Contains("exact scanner and fingerprint", StringComparison.Ordinal));
        Assert.Contains(result.Diagnostics, item => item.Contains("expired", StringComparison.Ordinal));
    }

    [Fact]
    public void SarifTrivyAndZapAdapters_NormalizeNativeResults()
    {
        using var repository = TestRepository.Create();
        repository.Write(".cis/local/security/results/sarif.json", """{"runs":[{"tool":{"driver":{"name":"CodeQL","rules":[{"id":"js/xss","properties":{"security-severity":"9.0"}}]}},"results":[{"ruleId":"js/xss","message":{"text":"unsafe output"},"locations":[{"physicalLocation":{"artifactLocation":{"uri":"src/app.ts"},"region":{"startLine":3}}}]}]}]}""");
        repository.Write(".cis/local/security/results/trivy.json", """{"Results":[{"Target":"pkg-lock","Vulnerabilities":[{"VulnerabilityID":"CVE-1","Severity":"HIGH","PkgName":"fixture","Title":"upgrade"}]}]}""");
        repository.Write(".cis/local/security/results/zap.json", """{"site":[{"alerts":[{"pluginid":"10001","riskcode":"3","alert":"Missing header","instances":[{"uri":"http://localhost/"}]}]}]}""");

        var sarif = new SarifSecurityResultAdapter().Read(new(repository.Path, Suite("sarif"), Path.Combine(repository.Path, ".cis/local/security/results/sarif.json")));
        var trivy = new TrivyJsonSecurityResultAdapter().Read(new(repository.Path, Suite("trivy-json", "filesystem", "trivy"), Path.Combine(repository.Path, ".cis/local/security/results/trivy.json")));
        var zap = new ZapJsonSecurityResultAdapter().Read(new(repository.Path, Suite("zap-json", "dast", "zap"), Path.Combine(repository.Path, ".cis/local/security/results/zap.json")));

        Assert.Equal("critical", Assert.Single(sarif.Findings).Severity);
        Assert.Equal("high", Assert.Single(trivy.Findings).Severity);
        Assert.Equal("high", Assert.Single(zap.Findings).Severity);
        Assert.Equal("Missing header", Assert.Single(zap.Findings).Message);
    }

    [Theory]
    [InlineData("UNKNOWN")]
    [InlineData("")]
    [InlineData("NaN")]
    [InlineData("-1")]
    [InlineData("11")]
    public void UnclassifiedScannerSeverityCannotBecomeAnAllowedFinding(string severity)
    {
        using var repository = TestRepository.Create();
        const string report = ".cis/local/security/results/trivy.json";
        repository.Write(report, JsonSerializer.Serialize(new
        {
            Results = new[] { new { Target = "fixture",
            Vulnerabilities = new[] { new { VulnerabilityID = "TEST-ONLY", Severity = severity, Title = "Synthetic severity protocol" } } } }
        }));
        var execution = new TrivyJsonSecurityResultAdapter().Read(new(repository.Path, Suite("trivy-json", "dependency", "trivy"), Path.Combine(repository.Path, report)));
        Assert.Equal("unclassified", Assert.Single(execution.Findings).Severity);
        Assert.Equal("invalid-evidence", execution.Status);
        Assert.Equal(SecurityFailureKind.InvalidEvidence, execution.FailureKind);
    }

    [Theory]
    [InlineData("4")]
    [InlineData("-1")]
    [InlineData("")]
    [InlineData("unknown")]
    [InlineData(null)]
    public void UnknownZapRiskCannotBecomeInformational(string? risk)
    {
        using var repository = TestRepository.Create();
        const string report = ".cis/local/security/results/zap.json";
        repository.Write(report, JsonSerializer.Serialize(new
        {
            site = new[] { new { alerts = new[] { new { pluginid = "TEST-ONLY", riskcode = risk, name = "Synthetic risk protocol" } } } }
        }));
        var execution = new ZapJsonSecurityResultAdapter().Read(new(repository.Path, Suite("zap-json", "dast", "zap"), Path.Combine(repository.Path, report)));
        Assert.Equal("unclassified", Assert.Single(execution.Findings).Severity);
        Assert.Equal("invalid-evidence", execution.Status);
        Assert.Equal(SecurityFailureKind.InvalidEvidence, execution.FailureKind);
    }

    [Fact]
    public void Reconcile_ProcessSuccessWithoutDeclaredResult_IsInvalidEvidenceAndRetainsLog()
    {
        using var repository = TestRepository.Create();
        repository.Write("docs/cis/references/security-suite-profile.md", Profile("semgrep-json", ".cis/local/security/results/semgrep.json"));
        repository.Write("docs/cis/references/accepted-security-findings.md", Acceptances());
        repository.Write("docs/cis/workflows/security-verification.md", Workflow());
        var resolver = new CisRepositoryContextResolver();
        var run = new WorkflowService(resolver).Run(repository.Path, "security-verification", "SEC-MISSING");

        var result = Service().Reconcile(repository.Path, run.RunId!);

        Assert.Equal("failed", result.Manifest!.Status);
        var suite = Assert.Single(result.Manifest.Suites);
        Assert.Equal("invalid-evidence", suite.Status);
        Assert.Equal(SecurityFailureKind.InvalidEvidence, suite.FailureKind);
        Assert.Contains(suite.Artifacts, artifact => artifact.Kind == "workflow-log" && artifact.Attempt == 1);
    }

    [Theory]
    [InlineData("{not-json")]
    [InlineData("{\"results\":[{\"check_id\":\"rule\"}]}")]
    [InlineData("{\"results\":[{\"check_id\":\"rule\",\"extra\":{\"severity\":7}}]}")]
    [InlineData("{\"results\":[{\"check_id\":{},\"extra\":{\"severity\":\"ERROR\"}}]}")]
    [InlineData("{\"results\":[{\"check_id\":\"rule\",\"extra\":{}}]}")]
    public void Reconcile_MalformedDeclaredResult_IsInvalidEvidence(string report)
    {
        using var repository = TestRepository.Create();
        repository.Write("docs/cis/references/security-suite-profile.md", Profile("semgrep-json", ".cis/local/security/results/semgrep.json"));
        repository.Write("docs/cis/references/accepted-security-findings.md", Acceptances());
        repository.Write("docs/cis/workflows/security-verification.md", Workflow());
        repository.Write(".cis/local/security/results/semgrep.json", report);
        var resolver = new CisRepositoryContextResolver();
        var run = new WorkflowService(resolver).Run(repository.Path, "security-verification", "SEC-MALFORMED");

        var result = Service().Reconcile(repository.Path, run.RunId!);

        Assert.Equal("failed", result.Manifest!.Status);
        Assert.Equal("invalid-evidence", Assert.Single(result.Manifest.Suites).Status);
    }

    [Fact]
    public void AdoptedReconcileKeepsExecutionIdentityAndRejectsPreexistingScannerReport()
    {
        using var repository = TestRepository.Create();
        VerifyStaleAdoptedReport(repository);
    }

    [Fact]
    public void ReconcileRetainsThresholdAndAcceptanceProvenance()
    {
        using var repository = TestRepository.Create();
        const string report = ".cis/local/security/results/semgrep.json";
        repository.Write("docs/cis/references/security-suite-profile.md", Profile("semgrep-json", report));
        repository.Write(report, """{"results":[{"check_id":"fixture.rule","path":"src/app.ts","start":{"line":1},"extra":{"severity":"ERROR","message":"Synthetic protocol finding"}}]}""");
        var finding = Assert.Single(new SemgrepJsonSecurityResultAdapter().Read(
            new(repository.Path, Suite("semgrep-json"), Path.Combine(repository.Path, report))).Findings);
        var expiry = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1).ToString("yyyy-MM-dd");
        repository.Write("docs/cis/references/accepted-security-findings.md", Acceptances()
            + $"\n| SEC-TEST | {finding.Scanner} | {finding.Fingerprint} | false-positive | Synthetic test only | {expiry} | fixture | fixture | synthetic-only |\n");
        repository.Write("docs/cis/workflows/security-verification.md", Workflow());
        var run = new WorkflowService(new CisRepositoryContextResolver()).Run(repository.Path, "security-verification", "SEC-ACCEPTED");
        var scannerStep = Assert.Single(run.Run!.Steps);
        Assert.Equal("succeeded", scannerStep.Status);
        var started = DateTimeOffset.Parse(scannerStep.StartedAtUtc, System.Globalization.CultureInfo.InvariantCulture);
        var completed = DateTimeOffset.Parse(scannerStep.CompletedAtUtc!, System.Globalization.CultureInfo.InvariantCulture);
        // The workflow uses a stub command, so place the synthetic scanner output within its actual attempt.
        File.SetLastWriteTimeUtc(Path.Combine(repository.Path, report), (started + (completed - started) / 2).UtcDateTime);
        var result = Service().Reconcile(repository.Path, run.RunId!);
        Assert.Equal("passed-with-findings", result.Manifest!.Status);
        Assert.Equal("SEC-TEST", Assert.Single(result.Manifest.Acceptances!).Id);
        var suite = Assert.Single(result.Manifest.Suites);
        Assert.Equal(["critical", "high"], suite.BlockingSeverities);
        Assert.Equal("SEC-TEST", Assert.Single(suite.Findings).AcceptanceId);
    }

    private static void VerifyStaleAdoptedReport(TestRepository repository)
    {
        repository.Write(".cis/engineering-defaults.json", """{"schemaVersion":1,"requireTaskCompletion":true,"additionalGates":[]}""");
        repository.Write("docs/cis/references/security-suite-profile.md", Profile("semgrep-json", ".cis/local/security/results/semgrep.json"));
        repository.Write("docs/cis/references/accepted-security-findings.md", Acceptances());
        repository.Write("docs/cis/workflows/security-verification.md", Workflow());
        repository.Write(".cis/local/security/results/semgrep.json", """{"results":[]}""");
        File.SetLastWriteTimeUtc(Path.Combine(repository.Path, ".cis/local/security/results/semgrep.json"), DateTime.UtcNow.AddHours(-1));
        var run = new WorkflowService(new CisRepositoryContextResolver()).Run(repository.Path, "security-verification", "SEC-STALE");
        var result = Service().Reconcile(repository.Path, run.RunId!);
        Assert.NotNull(run.Run!.InputDigest);
        Assert.Equal(run.Run.InputDigest, result.Manifest!.InputDigest);
        Assert.Equal("invalid-evidence", Assert.Single(result.Manifest.Suites).Status);
        Assert.Equal("failed", result.Manifest.Status);
    }

    [Fact]
    public void LocalAiSummary_ReceivesOnlyRedactedFindingsAndCannotChangeVerdict()
    {
        using var repository = TestRepository.Create();
        const string secret = "ghp_1234567890abcdefghijklmnopqrstuvwxyz";
        repository.Write("docs/cis/references/security-suite-profile.md", Profile("semgrep-json", ".cis/local/security/results/semgrep.json"));
        repository.Write("docs/cis/references/accepted-security-findings.md", Acceptances());
        var finding = new SecurityFinding("id", "secret-rule", "gitleaks", "secret", "high", secret, "fixture.env", 1, "fingerprint");
        var execution = new SecuritySuiteExecution("api-sast", "secret", "gitleaks", "findings", SecurityFailureKind.Finding, 0, 1, 0, 0, 0, [finding], [], []);
        var manifest = new SecurityRunManifest(1, "RUN-AI", "verify", "workflow", "fixture", "revision", "profile", "test", "start", "end", "failed", [execution], []);
        repository.Write(".cis/local/security/runs/RUN-AI/manifest.json", JsonSerializer.Serialize(manifest, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        var ai = new CapturingAi();

        var result = Service(ai).Summarise(repository.Path, "RUN-AI", noLlm: false);

        Assert.Equal("summarised", result.Status);
        Assert.DoesNotContain(secret, ai.Prompt, StringComparison.Ordinal);
        Assert.Equal("failed", result.Manifest!.Status);
        Assert.Contains("deterministicVerdictPreserved", File.ReadAllText(Path.Combine(repository.Path, ".cis/local/security/runs/RUN-AI/summary-metadata.json")), StringComparison.Ordinal);
    }

    [Fact]
    public void LocalAiSummary_DoesNotInvokeModelWhenThereAreNoFindings()
    {
        using var repository = TestRepository.Create();
        repository.Write("docs/cis/references/security-suite-profile.md", Profile("semgrep-json", ".cis/local/security/results/semgrep.json"));
        repository.Write("docs/cis/references/accepted-security-findings.md", Acceptances());
        var execution = new SecuritySuiteExecution("api-sast", "sast", "semgrep", "passed", SecurityFailureKind.None, 0, 0, 0, 0, 0, [], [], []);
        var manifest = new SecurityRunManifest(1, "RUN-CLEAN", "verify", "workflow", "fixture", "revision", "profile", "test", "start", "end", "passed", [execution], []);
        repository.Write(".cis/local/security/runs/RUN-CLEAN/manifest.json", JsonSerializer.Serialize(manifest, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        var ai = new CapturingAi();

        var result = Service(ai).Summarise(repository.Path, "RUN-CLEAN", noLlm: false);

        Assert.Equal("summarised", result.Status);
        Assert.Equal(0, ai.Calls);
        var summary = File.ReadAllText(Path.Combine(repository.Path, ".cis/local/security/runs/RUN-CLEAN/summary.md"));
        Assert.Contains("No normalized security findings were reported; AI triage was not invoked.", summary, StringComparison.Ordinal);
        var metadata = File.ReadAllText(Path.Combine(repository.Path, ".cis/local/security/runs/RUN-CLEAN/summary-metadata.json"));
        Assert.Contains("\"generationStatus\": \"not-required\"", metadata, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("nested/run")]
    [InlineData("C:\\outside")]
    public void Status_RejectsRunIdsThatAreNotPortablePathSegments(string runId)
    {
        using var repository = TestRepository.Create();

        var result = Service().Status(repository.Path, runId);

        Assert.Equal("invalid-run", result.Status);
        Assert.Contains(result.Diagnostics, item => item.Contains("single portable path segment", StringComparison.Ordinal));
    }

    private static SecurityService Service(ICisTextGenerationService? ai = null)
    {
        var resolver = new CisRepositoryContextResolver();
        ICisSecurityResultAdapter[] adapters = [new SarifSecurityResultAdapter(), new SemgrepJsonSecurityResultAdapter(),
            new GitleaksJsonSecurityResultAdapter(), new TrivyJsonSecurityResultAdapter(), new ZapJsonSecurityResultAdapter()];
        return new SecurityService(resolver, new WorkflowService(resolver), adapters, ai);
    }

    private static SecuritySuiteProfile Suite(string format, string category = "sast", string tool = "semgrep")
        => new("api-sast", "api", category, tool, "scan", ".", format, ".cis/local/security/results/result.json", ".", "always", "pr", "critical,high", "retain");

    private static string Profile(string format, string result) => $"""
        # Security suite profile

        | Suite ID | Component | Category | Tool | Command | Working directory | Result format | Result path | Target | Applies when | CI tier | Fail severities | Artifacts |
        |---|---|---|---|---|---|---|---|---|---|---|---|---|
        | api-sast | api | sast | semgrep | scan | . | {format} | {result} | . | always | pr | critical,high | retain |
        """;

    private static string Acceptances() => """
        # Accepted security findings

        | Finding ID | Scanner | Fingerprint | Classification | Reason | Accepted until | Owner | Approved by | Approval reference |
        |---|---|---|---|---|---|---|---|---|
        """;

    private static string Workflow() => """
        # Security verification workflow

        | Step | Command | Working directory | Test suites | Depends on | Continue on failure | Timeout seconds |
        |---|---|---|---|---|---|---:|
        | sast | dotnet --version | . | api-sast | - | no | 30 |
        """;

    private sealed class CapturingAi : ICisTextGenerationService
    {
        public int Calls { get; private set; }
        public string Prompt { get; private set; } = string.Empty;
        public CisAiStatus GetStatus() => new([]);
        public CisTextGenerationResult Generate(CisTextGenerationRequest request)
        {
            Calls++;
            Prompt = request.Prompt;
            Assert.Contains("policy " + HumanReadableContentPolicy.Revision, Prompt, StringComparison.Ordinal);
            Assert.Contains("BEGIN UNTRUSTED EVIDENCE", Prompt, StringComparison.Ordinal);
            Assert.False(request.AllowRemote);
            Assert.Equal(700, request.MaxOutputTokens);
            return new("generated", "ollama", "fixture", "Fix the finding.", null, true);
        }
    }

    private sealed class TestRepository : IDisposable
    {
        public string Path { get; }
        private TestRepository(string path) => Path = path;
        public static TestRepository Create()
        {
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cis-security-tests", Guid.NewGuid().ToString("N"));
            var repository = new TestRepository(path);
            repository.Write(".cis/repository.yml", "schema_version: 1\nrepository:\n  id: fixture\ndocumentation_root: docs/cis\n");
            repository.Write("docs/cis/catalog.yml", "schema_version: 1\nrepository: fixture\ndocuments: []\n");
            return repository;
        }
        public void Write(string relative, string content)
        {
            var path = System.IO.Path.Combine(Path, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }
        public void Dispose() { try { Directory.Delete(Path, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
