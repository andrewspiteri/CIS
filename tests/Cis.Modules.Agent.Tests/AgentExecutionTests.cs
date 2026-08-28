using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Cis.Abstractions;
using Cis.Host;
using Cis.Modules.Agent;
using Cis.Modules.Repository;
using Cis.Providers.Agent.Claude;
using Cis.Providers.Agent.Codex;
using Microsoft.Extensions.DependencyInjection;

namespace Cis.Modules.Agent.Tests;

public sealed class AgentExecutionTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    // Trace: TC-AGENT-001-001, TC-AGENT-002-001, TC-AGENT-022-001, TC-AGENT-024-001.
    [Fact(DisplayName = "TC-AGENT-001-001 TC-AGENT-002-001 TC-AGENT-022-001 TC-AGENT-024-001 agent lifecycle commands and provider discovery")]
    public void Commands_RegisterEveryLifecycleSurfaceAndAllOutputFormats()
    {
        using var repository = AgentRepository.Create();
        using var application = new CisHostBuilder()
            .AddModule(new RepositoryModule())
            .AddModule(new AgentModule())
            .AddModule(new FakeProviderModule())
            .Build();
        foreach (var command in new[] { "providers", "prepare", "run", "runs", "show", "cancel", "recover", "resume", "import-result", "status" })
            Assert.Equal(0, application.Invoke(["agent", command, "--help"]));
        foreach (var format in new[] { "human", "json", "agent" })
            Assert.Equal(0, application.Invoke(["agent", "providers", "--repo", repository.Path, "--format", format]));
    }

    [Fact]
    public void Providers_FailClosedOnDuplicateProviderIdentity()
    {
        using var repository = AgentRepository.Create();
        var service = new AgentService(new CisRepositoryContextResolver(), [new FakeProvider(), new FakeProvider()]);

        var result = service.Providers(repository.Path);

        Assert.Equal(4, result.ExitCode);
        Assert.Contains(result.Diagnostics, item => item.Contains("Duplicate agent provider identifier 'fake'", StringComparison.Ordinal));
    }

    // Trace: TC-AGENT-021-001.
    [Fact(DisplayName = "TC-AGENT-021-001 repository doctor and initialized agent governance")]
    public void Doctor_ReportsMissingPolicyDuplicateProvidersAndOrphanedRuns()
    {
        using var repository = AgentRepository.Create();
        File.Delete(System.IO.Path.Combine(repository.Path, "docs", "cis", "references", "agent-provider-profile.md"));
        var runRoot = System.IO.Path.Combine(repository.Path, AgentService.RootPath.Replace('/', System.IO.Path.DirectorySeparatorChar),
            "runs", "RUN-ORPHAN");
        Directory.CreateDirectory(runRoot);
        File.WriteAllText(System.IO.Path.Combine(runRoot, "manifest.json"), JsonSerializer.Serialize(new AgentRunManifest(
            SchemaVersion: 1, RunId: "RUN-ORPHAN", Attempt: 1, ChangeId: "CIS-0001", TaskId: "WORK-090",
            EnvelopeId: "ENV-ORPHAN", EnvelopeDigest: "sha256:envelope", Provider: "fake", Transport: "fake-json",
            Mode: CisAgentRunModes.Review, Permission: CisAgentPermissions.ReadOnly, AuthorityRepositoryId: "agent-fixture",
            TargetRepositoryId: "agent-fixture", TargetRepositoryPath: repository.Path, WorkingDirectory: repository.Path,
            IsolatedWorktree: false, RepositoryRevision: "working-tree", RepositoryDirty: true,
            WorkingTreeDigest: "sha256:tree", TaskDigest: "sha256:task", AcceptedScopeDigest: "sha256:scope",
            ProviderVersion: "1.0.0", ProfileDigest: "sha256:profile", StartedAtUtc: Clock().AddMinutes(-5).ToString("O"),
            UpdatedAtUtc: Clock().AddMinutes(-5).ToString("O"), CompletedAtUtc: null, Status: CisAgentRunStates.Running,
            FailureKind: null, ProviderSessionId: null, ProcessId: int.MaxValue,
            ProcessStartedAtUtc: Clock().AddMinutes(-5).ToString("O"), Actor: "Andrew Spiteri", TimeoutSeconds: 60), JsonOptions));
        var context = Assert.IsType<CisRepositoryContext>(new CisRepositoryContextResolver().Resolve(repository.Path).Context);

        var findings = new AgentProviderDoctorCheck([new FakeProvider(), new FakeProvider()]).Inspect(context);

        Assert.Contains(findings, finding => finding.Code == "CIS-AGENT-DOCTOR-001");
        Assert.Contains(findings, finding => finding.Code == "CIS-AGENT-DOCTOR-002");
        Assert.Contains(findings, finding => finding.Code == "CIS-AGENT-DOCTOR-006");
    }

    // Trace: TC-AGENT-003-001, TC-AGENT-007-001, TC-AGENT-014-001, TC-AGENT-015-001,
    // TC-AGENT-016-001, TC-AGENT-017-001.
    [Fact(DisplayName = "TC-AGENT-003-001 TC-AGENT-007-001 TC-AGENT-014-001 TC-AGENT-015-001 TC-AGENT-016-001 TC-AGENT-017-001 durable provider-neutral execution evidence")]
    public void Run_PreservesCanonicalTaskAndWritesDurableStructuredEvidence()
    {
        using var repository = AgentRepository.Create();
        repository.AddEligibleChange();
        var provider = new FakeProvider();
        var progress = new List<CisAgentProviderEvent>();
        var service = new AgentService(new CisRepositoryContextResolver(), [provider], clock: Clock);

        var result = service.Run(repository.Path, "CIS-0001", "WORK-090", "fake", CisAgentRunModes.Implement,
            CisAgentPermissions.ReadOnly, null, "fake-json", 60, false, "Andrew Spiteri",
            TestContext.Current.CancellationToken, progress.Add);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(CisAgentRunStates.Succeeded, Assert.IsType<AgentRunView>(result.Run).Manifest.Status);
        Assert.Equal("Ready", FrontMatter(repository.Read("docs/cis/changes/CIS-0001/agent-tasks/WORK-090.md"), "task_status"));
        Assert.Contains(progress, item => item.ProviderEventType == "fake/progress");
        Assert.True(File.Exists(System.IO.Path.Combine(repository.Path, AgentService.RootPath.Replace('/', System.IO.Path.DirectorySeparatorChar),
            "runs", result.Run!.Manifest.RunId, "artifacts.json")));
        Assert.NotEmpty(result.Run.Artifacts);
        Assert.Equal(["fake-validation"], result.Run.Result!.Validations);
    }

    [Fact]
    public void Run_RejectsProviderSuccessWithoutStructuredCompletion()
    {
        using var repository = AgentRepository.Create();
        repository.AddEligibleChange();
        var service = new AgentService(new CisRepositoryContextResolver(), [new FakeProvider(malformed: true)], clock: Clock);

        var result = service.Run(repository.Path, "CIS-0001", "WORK-090", "fake", CisAgentRunModes.Implement,
            CisAgentPermissions.ReadOnly, null, null, 60, false, "Andrew Spiteri", TestContext.Current.CancellationToken);

        Assert.Equal(4, result.ExitCode);
        Assert.Equal(CisAgentRunStates.InvalidEvidence, result.Run!.Manifest.Status);
        Assert.Contains(result.Diagnostics, item => item.Contains("structured completion", StringComparison.Ordinal));
    }

    // Trace: TC-AGENT-004-001.
    [Fact(DisplayName = "TC-AGENT-004-001 eligibility gate blocks unapproved execution")]
    public void Run_BlocksUnapprovedPlanBeforeProviderExecution()
    {
        using var repository = AgentRepository.Create();
        repository.AddEligibleChange(planStatus: "Draft");
        var provider = new FakeProvider();
        var service = new AgentService(new CisRepositoryContextResolver(), [provider], clock: Clock);

        var result = service.Run(repository.Path, "CIS-0001", "WORK-090", "fake", CisAgentRunModes.Implement,
            CisAgentPermissions.ReadOnly, null, null, 60, false, "Andrew Spiteri", TestContext.Current.CancellationToken);

        Assert.Equal(4, result.ExitCode);
        Assert.Equal(0, provider.ExecuteCalls);
        Assert.Contains(result.Diagnostics, item => item.Contains("approved current plan", StringComparison.Ordinal));
    }

    [Fact]
    public void Run_BlocksAFeatureSpecificationChangedAfterApproval()
    {
        using var repository = AgentRepository.Create();
        repository.AddEligibleChange();
        repository.Write("docs/specs/features/example.md", "---\ntitle: changed\n---\n");
        repository.Write("docs/cis/changes/CIS-0001/plan.md", "---\nstatus: Approved\nfeature_spec_frontend: false\nfeature_spec_path: docs/specs/features/example.md\nfeature_spec_sha256: sha256:0000\n---\n# Plan\n");
        var provider = new FakeProvider();
        var service = new AgentService(new CisRepositoryContextResolver(), [provider], clock: Clock);

        var result = service.Run(repository.Path, "CIS-0001", "WORK-090", "fake", CisAgentRunModes.Implement,
            CisAgentPermissions.ReadOnly, null, null, 60, false, "Andrew Spiteri", TestContext.Current.CancellationToken);

        Assert.Equal(4, result.ExitCode);
        Assert.Equal(0, provider.ExecuteCalls);
        Assert.Contains(result.Diagnostics, item => item.Contains("changed after plan approval", StringComparison.Ordinal));
    }

    // Trace: TC-AGENT-005-001, TC-AGENT-006-001, TC-AGENT-019-001, TC-AGENT-020-001.
    [Fact(DisplayName = "TC-AGENT-005-001 TC-AGENT-006-001 TC-AGENT-019-001 TC-AGENT-020-001 contained isolated workspace execution")]
    public void Run_UsesAnIsolatedWorktreeForWorkspaceWrite()
    {
        using var repository = AgentRepository.Create(git: true);
        repository.AddEligibleChange();
        repository.CommitAll("eligible change");
        var provider = new FakeProvider(writeFile: true);
        var service = new AgentService(new CisRepositoryContextResolver(), [provider], clock: Clock);

        var result = service.Run(repository.Path, "CIS-0001", "WORK-090", "fake", CisAgentRunModes.Implement,
            CisAgentPermissions.WorkspaceWrite, null, null, 60, false, "Andrew Spiteri", TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.True(result.Run!.Manifest.IsolatedWorktree);
        Assert.NotEqual(repository.Path, result.Run.Manifest.WorkingDirectory);
        Assert.False(File.Exists(System.IO.Path.Combine(repository.Path, "generated.txt")));
        Assert.True(File.Exists(System.IO.Path.Combine(result.Run.Manifest.WorkingDirectory, "generated.txt")));
        Assert.Contains("generated.txt", result.Run.Result!.ChangedFiles);
    }

    [Fact]
    public void Run_IsolatesTheExactDirtyWorkingTreeBaselineWithoutCountingItAsProviderOutput()
    {
        using var repository = AgentRepository.Create(git: true);
        repository.AddEligibleChange();
        repository.Write("tracked-baseline.txt", "committed\n");
        repository.CommitAll("eligible change");
        repository.Write("tracked-baseline.txt", "current working tree\n");
        repository.Write("untracked-planning-baseline.txt", "approved uncommitted plan\n");
        var service = new AgentService(new CisRepositoryContextResolver(), [new FakeProvider(writeFile: true)], clock: Clock);

        var result = service.Run(repository.Path, "CIS-0001", "WORK-090", "fake", CisAgentRunModes.Implement,
            CisAgentPermissions.WorkspaceWrite, null, null, 60, false, "Andrew Spiteri", TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("current working tree\n", File.ReadAllText(System.IO.Path.Combine(result.Run!.Manifest.WorkingDirectory, "tracked-baseline.txt")));
        Assert.Equal("approved uncommitted plan\n", File.ReadAllText(System.IO.Path.Combine(result.Run.Manifest.WorkingDirectory, "untracked-planning-baseline.txt")));
        Assert.Equal(["generated.txt"], result.Run.Result!.ChangedFiles);
        Assert.Equal("current working tree\n", repository.Read("tracked-baseline.txt"));
    }

    [Fact]
    public void Run_AllowsDesignPreparationButBlocksDownstreamWorkBeforeDesignApproval()
    {
        using var repository = AgentRepository.Create();
        repository.AddEligibleChange();
        repository.Write("docs/cis/changes/CIS-0001/plan.md", "---\nstatus: Approved\nfeature_spec_frontend: true\n---\n# Plan\n");
        repository.Write("docs/cis/changes/CIS-0001/design.md", "---\napproval_status: NotReviewed\n---\n# Design\n");
        repository.Write("docs/cis/changes/CIS-0001/agent-tasks/WORK-090.md",
            "---\ntask_status: Ready\ncategory: wireframe\napproval_gate: global-design-approval\ntargets: [\"agent-fixture\"]\n---\n# Wireframe\n");
        var provider = new FakeProvider();
        var service = new AgentService(new CisRepositoryContextResolver(), [provider], clock: Clock);

        var prepared = service.Prepare(repository.Path, "CIS-0001", "WORK-090", "fake");
        var wireframe = service.Run(repository.Path, "CIS-0001", "WORK-090", "fake", CisAgentRunModes.Implement,
            CisAgentPermissions.ReadOnly, null, null, 60, false, "Andrew Spiteri", TestContext.Current.CancellationToken);
        repository.Write("docs/cis/changes/CIS-0001/agent-tasks/WORK-090.md",
            "---\ntask_status: Ready\ncategory: frontend\ntargets: [\"agent-fixture\"]\n---\n# Frontend\n");
        var downstream = service.Run(repository.Path, "CIS-0001", "WORK-090", "fake", CisAgentRunModes.Implement,
            CisAgentPermissions.ReadOnly, null, null, 60, false, "Andrew Spiteri", TestContext.Current.CancellationToken);

        Assert.Equal(0, prepared.ExitCode);
        Assert.Equal(0, wireframe.ExitCode);
        Assert.Equal(4, downstream.ExitCode);
        Assert.Contains(downstream.Diagnostics, item => item.Contains("global design approval barrier", StringComparison.Ordinal));
        Assert.Equal(1, provider.ExecuteCalls);
    }

    // Trace: TC-AGENT-012-001, TC-AGENT-013-001.
    [Fact(DisplayName = "TC-AGENT-012-001 resume appends an immutable attempt")]
    public void Resume_AppendsAttemptAndPreservesFirstAttemptManifest()
    {
        using var repository = AgentRepository.Create();
        repository.AddEligibleChange();
        var provider = new FakeProvider();
        var service = new AgentService(new CisRepositoryContextResolver(), [provider], clock: Clock);
        var first = service.Run(repository.Path, "CIS-0001", "WORK-090", "fake", CisAgentRunModes.Review,
            CisAgentPermissions.ReadOnly, null, null, 60, false, "Andrew Spiteri", TestContext.Current.CancellationToken);

        var resumed = service.Resume(repository.Path, first.Run!.Manifest.RunId, "Review once more.", "Assurer", "Independent review", false,
            TestContext.Current.CancellationToken);

        Assert.Equal(0, resumed.ExitCode);
        Assert.Equal(2, resumed.Run!.Manifest.Attempt);
        var attempts = System.IO.Path.Combine(repository.Path, AgentService.RootPath.Replace('/', System.IO.Path.DirectorySeparatorChar),
            "runs", first.Run.Manifest.RunId, "attempts");
        Assert.True(File.Exists(System.IO.Path.Combine(attempts, "1", "manifest.json")));
        Assert.True(File.Exists(System.IO.Path.Combine(attempts, "2", "manifest.json")));
        Assert.Contains(resumed.Run.Events, item => item.Kind == "resume" && item.Attempt == 2);
        Assert.Contains("Implement the bounded behavior.", provider.LastRequest!.Prompt, StringComparison.Ordinal);
        Assert.Contains("Review once more.", provider.LastRequest.Prompt, StringComparison.Ordinal);
        Assert.Contains("do not invoke repository index", provider.LastRequest.Prompt, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "TC-AGENT-013-001 deterministic orphan recovery")]
    public void Recover_RequiresAnOrphanAndReleasesOnlyItsMatchingLock()
    {
        using var repository = AgentRepository.Create();
        repository.AddEligibleChange();
        var service = new AgentService(new CisRepositoryContextResolver(), [new FakeProvider()], clock: Clock);
        var first = service.Run(repository.Path, "CIS-0001", "WORK-090", "fake", CisAgentRunModes.Review,
            CisAgentPermissions.ReadOnly, null, null, 60, false, "Andrew Spiteri", TestContext.Current.CancellationToken);
        var runRoot = System.IO.Path.Combine(repository.Path, AgentService.RootPath.Replace('/', System.IO.Path.DirectorySeparatorChar), "runs", first.Run!.Manifest.RunId);
        File.Delete(System.IO.Path.Combine(runRoot, "artifacts.json"));
        var orphan = first.Run.Manifest with { Status = CisAgentRunStates.Running, UpdatedAtUtc = Clock().AddMinutes(-5).ToString("O"),
            CompletedAtUtc = null, ProcessId = int.MaxValue, ProcessStartedAtUtc = Clock().AddMinutes(-5).ToString("O") };
        File.WriteAllText(System.IO.Path.Combine(runRoot, "manifest.json"), JsonSerializer.Serialize(orphan, JsonOptions));
        var lockRoot = System.IO.Path.Combine(repository.Path, AgentService.RootPath.Replace('/', System.IO.Path.DirectorySeparatorChar), "locks");
        Directory.CreateDirectory(lockRoot);
        var lockPath = System.IO.Path.Combine(lockRoot, "CIS-0001-WORK-090-agent-fixture.json");
        File.WriteAllText(lockPath, JsonSerializer.Serialize(new { runId = first.Run.Manifest.RunId }));

        var recovered = service.Recover(repository.Path, first.Run.Manifest.RunId, "Andrew Spiteri", "Provider process was lost.");

        Assert.Equal(0, recovered.ExitCode);
        Assert.Equal(CisAgentRunStates.Interrupted, recovered.Run!.Manifest.Status);
        Assert.False(File.Exists(lockPath));
        Assert.Contains(recovered.Run.Events, item => item.Kind == "recovered");
    }

    [Fact]
    public void Show_RejectsTamperedArtifactEvidence()
    {
        using var repository = AgentRepository.Create();
        repository.AddEligibleChange();
        var service = new AgentService(new CisRepositoryContextResolver(), [new FakeProvider()], clock: Clock);
        var run = service.Run(repository.Path, "CIS-0001", "WORK-090", "fake", CisAgentRunModes.Review,
            CisAgentPermissions.ReadOnly, null, null, 60, false, "Andrew Spiteri", TestContext.Current.CancellationToken);
        var resultPath = System.IO.Path.Combine(repository.Path, AgentService.RootPath.Replace('/', System.IO.Path.DirectorySeparatorChar),
            "runs", run.Run!.Manifest.RunId, "result.json");
        File.AppendAllText(resultPath, " ");

        var shown = service.Show(repository.Path, run.Run.Manifest.RunId);

        Assert.Equal(4, shown.ExitCode);
        Assert.Contains(shown.Diagnostics, item => item.Contains("artifact inventory entry", StringComparison.Ordinal));
        Assert.Contains(shown.Run!.Artifacts, item => item.Path == "result.json" && !item.Valid);
    }

    [Fact]
    public void ProviderExceptions_AreContainedAndNeverReportedAsSuccessful()
    {
        using var repository = AgentRepository.Create();
        repository.AddEligibleChange();
        var diagnose = new AgentService(new CisRepositoryContextResolver(), [new FakeProvider(throwDiagnosis: true)], clock: Clock)
            .Diagnose(repository.Path, "fake");
        Assert.Equal("diagnostic-failure", Assert.Single(diagnose.Diagnoses).Status);

        var service = new AgentService(new CisRepositoryContextResolver(), [new FakeProvider(throwExecution: true)], clock: Clock);
        var result = service.Run(repository.Path, "CIS-0001", "WORK-090", "fake", CisAgentRunModes.Review,
            CisAgentPermissions.ReadOnly, null, null, 60, false, "Andrew Spiteri", TestContext.Current.CancellationToken);

        Assert.Equal(4, result.ExitCode);
        Assert.Equal(CisAgentRunStates.Failed, result.Run!.Manifest.Status);
        Assert.Equal("runner-infrastructure", result.Run.Manifest.FailureKind);
    }

    // Trace: TC-AGENT-003-001, TC-AGENT-005-001, TC-AGENT-014-001.
    [Fact]
    public void Import_RejectsExpiredEnvelopeAndEscapingChangedFile()
    {
        using var repository = AgentRepository.Create();
        repository.AddEligibleChange();
        var service = new AgentService(new CisRepositoryContextResolver(), clock: Clock);
        var prepared = service.Prepare(repository.Path, "CIS-0001", "WORK-090", "portable");
        var envelopePath = System.IO.Path.Combine(repository.Path, AgentService.RootPath.Replace('/', System.IO.Path.DirectorySeparatorChar),
            "envelopes", "CIS-0001", "WORK-090.json");
        var expired = prepared.Envelope! with { ExpiresAtUtc = Clock().AddMinutes(-1).ToString("O") };
        File.WriteAllText(envelopePath, JsonSerializer.Serialize(expired, JsonOptions));
        var resultPath = System.IO.Path.Combine(repository.Path, "agent-result.json");
        File.WriteAllText(resultPath, JsonSerializer.Serialize(new AgentResultDocument(1, expired.Id, "Succeeded", "done",
            ["../escape.txt"], ["test"], ["evidence"]), JsonOptions));

        var imported = service.ImportResult(repository.Path, envelopePath, resultPath);

        Assert.Equal(4, imported.ExitCode);
        Assert.Contains(imported.Diagnostics, item => item.Contains("expired", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(imported.Diagnostics, item => item.Contains("repository-relative", StringComparison.OrdinalIgnoreCase));
    }

    // Trace: TC-AGENT-006-001, TC-AGENT-008-001, TC-AGENT-009-001, TC-AGENT-011-001,
    // TC-AGENT-018-001, TC-AGENT-019-001.
    [Fact(DisplayName = "TC-AGENT-006-001 TC-AGENT-011-001 TC-AGENT-018-001 TC-AGENT-019-001 provider permission ceiling")]
    public void CodexApproval_AllowsOnlyContainedCommandOrFileRequestsAndNeverNetwork()
    {
        using var repository = AgentRepository.Create();
        var request = Request(repository.Path, approve: true);
        using var insideDocument = JsonDocument.Parse(JsonSerializer.Serialize(new { cwd = repository.Path }));
        using var outsideDocument = JsonDocument.Parse(JsonSerializer.Serialize(new { grantRoot = System.IO.Path.GetTempPath() }));
        using var networkDocument = JsonDocument.Parse("""{"cwd":".","networkApprovalContext":{"host":"example.com","protocol":"https"}}""");
        using var dynamicDocument = JsonDocument.Parse("""{"cwd":".","permissions":{"network":{"hosts":["example.com"]}}}""");

        Assert.True(CodexAgentProvider.EvaluateApproval("item/commandExecution/requestApproval", insideDocument.RootElement, request).Approved);
        Assert.False(CodexAgentProvider.EvaluateApproval("item/fileChange/requestApproval", outsideDocument.RootElement, request).Approved);
        var network = CodexAgentProvider.EvaluateApproval("item/commandExecution/requestApproval", networkDocument.RootElement, request);
        Assert.False(network.Approved);
        Assert.Equal("network", network.Capability);
        Assert.False(CodexAgentProvider.EvaluateApproval("item/permissions/requestApproval", dynamicDocument.RootElement, request).Approved);
        Assert.False(CodexAgentProvider.EvaluateApproval("item/commandExecution/requestApproval", insideDocument.RootElement, request with { ApproveWithinCeiling = false }).Approved);
    }

    // Trace: TC-AGENT-008-001, TC-AGENT-009-001, TC-AGENT-010-001, TC-AGENT-022-001.
    [Fact(DisplayName = "TC-AGENT-008-001 TC-AGENT-009-001 TC-AGENT-010-001 TC-AGENT-022-001 supported provider protocols and structured output")]
    public void CodexAndClaudeParsers_NormalizeSessionsSummariesAndUsage()
    {
        string? codexSession = null; var codexSummary = string.Empty; long? codexInput = null, codexOutput = null;
        var codex = CodexAgentProvider.ParseJsonEvent(
            """{"type":"item.completed","thread_id":"thr-1","item":{"type":"agent_message","text":"{\"summary\":\"done\",\"changedFiles\":[],\"validations\":[\"test\"],\"evidence\":[]}"},"usage":{"input_tokens":12,"output_tokens":8}}""",
            ref codexSession, ref codexSummary, ref codexInput, ref codexOutput);
        Assert.Equal("thr-1", codex.ProviderSessionId);
        Assert.Contains("\"summary\":\"done\"", codexSummary, StringComparison.Ordinal);
        Assert.Equal(12, codexInput);

        string? claudeSession = null; var claudeSummary = new StringBuilder(); long? claudeInput = null, claudeOutput = null; decimal? cost = null;
        var claude = ClaudeAgentProvider.ParseEvent(
            """{"type":"result","session_id":"session-1","result":"{\"summary\":\"done\",\"changedFiles\":[],\"validations\":[\"test\"],\"evidence\":[]}","usage":{"input_tokens":20,"output_tokens":9},"total_cost_usd":0.01}""",
            ref claudeSession, claudeSummary, ref claudeInput, ref claudeOutput, ref cost);
        Assert.Equal("session-1", claude.ProviderSessionId);
        Assert.Equal(20, claudeInput);
        Assert.Equal(0.01m, cost);
        Assert.Contains("\"summary\":\"done\"", claudeSummary.ToString(), StringComparison.Ordinal);
        Assert.Equal("invalid-provider-event", CodexAgentProvider.ParseJsonEvent("{", ref codexSession, ref codexSummary, ref codexInput, ref codexOutput).Kind);
        Assert.Equal("invalid-provider-event", ClaudeAgentProvider.ParseEvent(new string('x', 70_000), ref claudeSession,
            claudeSummary, ref claudeInput, ref claudeOutput, ref cost).Kind);
    }

    [Fact]
    public void CodexAppServer_UsesTheSupportedHyphenatedApprovalPolicy()
    {
        using var parameters = JsonDocument.Parse(JsonSerializer.Serialize(
            CodexAgentProvider.BuildThreadParameters(Request("C:/bounded-worktree", approve: false), CisAgentPermissions.WorkspaceWrite)));

        Assert.Equal("on-request", parameters.RootElement.GetProperty("approvalPolicy").GetString());
        Assert.Equal("workspace-write", parameters.RootElement.GetProperty("sandbox").GetString());
    }

    [Fact]
    public void CodexExec_DeniesInteractiveEscalationUnlessTheRunExplicitlyApprovesBoundedRequests()
    {
        var denied = new ProcessStartInfo("codex");
        CodexAgentProvider.ConfigureExecArguments(denied, Request("C:/bounded-worktree", approve: false));
        var approved = new ProcessStartInfo("codex");
        CodexAgentProvider.ConfigureExecArguments(approved, Request("C:/bounded-worktree", approve: true));

        Assert.Contains("approval_policy=\"never\"", denied.ArgumentList);
        Assert.DoesNotContain("--approve-for-me", denied.ArgumentList);
        Assert.Contains("--approve-for-me", approved.ArgumentList);
        Assert.DoesNotContain("approval_policy=\"never\"", approved.ArgumentList);
        Assert.Contains("workspace-write", denied.ArgumentList);
    }

    [Fact]
    public void CodexJsonParser_ParsesAndBoundsLargeToolEventsWithoutFailingTheRun()
    {
        string? session = null;
        var summary = string.Empty;
        long? input = null, output = null;
        var line = JsonSerializer.Serialize(new
        {
            type = "item.completed",
            item = new { type = "command_execution", aggregated_output = new string('x', 70_000) },
        });

        var parsed = CodexAgentProvider.ParseJsonEvent(line, ref session, ref summary, ref input, ref output);

        Assert.Equal("provider-event", parsed.Kind);
        Assert.Contains("raw payload truncated", parsed.Message, StringComparison.Ordinal);
        Assert.True(parsed.RawJson!.Length <= 64 * 1024);
    }

    // Trace: TC-AGENT-012-001, TC-AGENT-013-001, TC-AGENT-019-001, TC-AGENT-023-001.
    [Fact(DisplayName = "TC-AGENT-012-001 TC-AGENT-013-001 TC-AGENT-019-001 TC-AGENT-023-001 bounded process lifecycle")]
    public void ProcessRunner_ValidatesAndClassifiesStartupIdleCancellationAndOutputBounds()
    {
        var start = new ProcessStartInfo("does-not-run");
        Assert.Throws<ArgumentOutOfRangeException>(() => CisAgentProcessRunner.RunLines(start, string.Empty,
            TimeSpan.Zero, _ => { }, null, TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentOutOfRangeException>(() => CisAgentProcessRunner.RunLines(start, string.Empty,
            TimeSpan.FromSeconds(1), _ => { }, null, TestContext.Current.CancellationToken, maximumCharacters: 0));

        var startup = CisAgentProcessRunner.RunLines(SleepProcess(writeFirst: false), string.Empty, TimeSpan.FromSeconds(5),
            _ => { }, null, TestContext.Current.CancellationToken, startupTimeout: TimeSpan.FromMilliseconds(150), idleTimeout: TimeSpan.FromSeconds(2));
        Assert.True(startup.TimedOut);
        Assert.Equal("startup-timeout", startup.TimeoutKind);

        var idle = CisAgentProcessRunner.RunLines(SleepProcess(writeFirst: true), string.Empty, TimeSpan.FromSeconds(5),
            _ => { }, null, TestContext.Current.CancellationToken, startupTimeout: TimeSpan.FromSeconds(2), idleTimeout: TimeSpan.FromMilliseconds(150));
        Assert.True(idle.TimedOut);
        Assert.Equal("idle-timeout", idle.TimeoutKind);

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.CancelAfter(TimeSpan.FromMilliseconds(150));
        var cancelled = CisAgentProcessRunner.RunLines(SleepProcess(writeFirst: false), string.Empty, TimeSpan.FromSeconds(5),
            _ => { }, null, cancellation.Token, startupTimeout: TimeSpan.FromSeconds(2), idleTimeout: TimeSpan.FromSeconds(2));
        Assert.True(cancelled.Cancelled);

        var dotnet = new ProcessStartInfo("dotnet"); dotnet.ArgumentList.Add("--info");
        var truncated = CisAgentProcessRunner.RunLines(dotnet, string.Empty, TimeSpan.FromSeconds(10), _ => { }, null,
            TestContext.Current.CancellationToken, maximumCharacters: 1, startupTimeout: TimeSpan.FromSeconds(5), idleTimeout: TimeSpan.FromSeconds(5));
        Assert.True(truncated.OutputTruncated);
    }

    [Fact(DisplayName = "TC-AGENT-018-001 credentials and provider output are redacted")]
    public void Run_RedactsRawProviderSecretsAndPassesOnlyAllowlistedEnvironment()
    {
        using var repository = AgentRepository.Create();
        repository.AddEligibleChange();
        var provider = new FakeProvider(rawSecret: true);
        var service = new AgentService(new CisRepositoryContextResolver(), [provider], clock: Clock);

        var run = service.Run(repository.Path, "CIS-0001", "WORK-090", "fake", CisAgentRunModes.Review,
            CisAgentPermissions.ReadOnly, null, null, 60, false, "Andrew Spiteri", TestContext.Current.CancellationToken);

        Assert.Equal(0, run.ExitCode);
        Assert.DoesNotContain(provider.LastRequest!.Environment.Keys, key => key.Contains("TOKEN", StringComparison.OrdinalIgnoreCase)
            || key.Contains("PASSWORD", StringComparison.OrdinalIgnoreCase) || key.Contains("API_KEY", StringComparison.OrdinalIgnoreCase));
        var events = File.ReadAllText(System.IO.Path.Combine(repository.Path, AgentService.RootPath.Replace('/', System.IO.Path.DirectorySeparatorChar),
            "runs", run.Run!.Manifest.RunId, "events.jsonl"));
        Assert.DoesNotContain("super-secret-value", events, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", events, StringComparison.Ordinal);
    }

    private static CisAgentExecutionRequest Request(string workingDirectory, bool approve) => new(
        "RUN-1", 1, "codex", "app-server", CisAgentRunModes.Implement, CisAgentPermissions.WorkspaceWrite,
        workingDirectory, "prompt", TimeSpan.FromMinutes(1), null, approve, "Andrew Spiteri",
        new Dictionary<string, string>());

    private static ProcessStartInfo SleepProcess(bool writeFirst)
    {
        if (OperatingSystem.IsWindows())
        {
            var start = new ProcessStartInfo("cmd.exe");
            start.ArgumentList.Add("/d"); start.ArgumentList.Add("/c");
            start.ArgumentList.Add(writeFirst ? "echo ready & ping -n 20 127.0.0.1 >nul" : "ping -n 20 127.0.0.1 >nul");
            return start;
        }
        var shell = new ProcessStartInfo("/bin/sh"); shell.ArgumentList.Add("-c"); shell.ArgumentList.Add(writeFirst ? "echo ready; sleep 20" : "sleep 20");
        return shell;
    }

    private static DateTimeOffset Clock() => DateTimeOffset.Parse("2026-08-28T12:00:00Z");

    private static string? FrontMatter(string value, string key) => value.Split('\n')
        .Select(line => line.TrimEnd('\r'))
        .Where(line => line.StartsWith(key + ":", StringComparison.Ordinal))
        .Select(line => line[(key.Length + 1)..].Trim())
        .FirstOrDefault();

    private sealed class FakeProvider(bool malformed = false, bool writeFile = false, bool throwDiagnosis = false,
        bool throwExecution = false, bool rawSecret = false) : ICisAgentProvider
    {
        public int ExecuteCalls { get; private set; }
        public CisAgentExecutionRequest? LastRequest { get; private set; }
        public CisAgentProviderDescriptor Descriptor { get; } = new("fake", "Fake", "test", true,
            ["fake-json"], [CisAgentRunModes.Plan, CisAgentRunModes.Implement, CisAgentRunModes.Review],
            [CisAgentPermissions.ReadOnly, CisAgentPermissions.WorkspaceWrite], true, false, "Test provider");
        public CisAgentProviderDiagnosis Diagnose(string repositoryPath)
        {
            if (throwDiagnosis) throw new InvalidOperationException("diagnosis failed");
            return new("fake", "ready", true, "fake", "1.0.0", true, ["structured-events", "resume"], []);
        }
        public CisAgentProviderExecutionResult Execute(CisAgentExecutionRequest request, Action<CisAgentProviderEvent> onEvent, CancellationToken cancellationToken)
        {
            ExecuteCalls++;
            LastRequest = request;
            if (throwExecution) throw new InvalidOperationException("execution failed");
            cancellationToken.ThrowIfCancellationRequested();
            onEvent(new("provider-event", "Halfway", "fake/progress", "fake-session"));
            if (rawSecret) onEvent(new("provider-event", "Secret-shaped structured event", "fake/raw", "fake-session",
                "{\"token\":\"super-secret-value\"}"));
            if (writeFile) File.WriteAllText(System.IO.Path.Combine(request.WorkingDirectory, "generated.txt"), "generated\n");
            var summary = malformed ? "finished" : JsonSerializer.Serialize(new
            {
                summary = "Completed bounded fake work.",
                changedFiles = writeFile ? new[] { "generated.txt" } : Array.Empty<string>(),
                validations = new[] { "fake-validation" },
                evidence = new[] { "fake-evidence" },
            });
            return new(CisAgentRunStates.Succeeded, 0, "fake-session", summary, [], [], [], 10, 5, 0m, null, []);
        }
    }

    private sealed class FakeProviderModule : ICisModule
    {
        public string Name => "fake-agent-provider";
        public string Description => "Registers a deterministic fake agent provider.";
        public void RegisterServices(IServiceCollection services) => services.AddSingleton<ICisAgentProvider, FakeProvider>();
        public void RegisterCommands(ICisCommandRegistry commands, IServiceProvider services) { }
    }

    private sealed class AgentRepository : IDisposable
    {
        public string Path { get; }
        private AgentRepository(string path) => Path = path;
        public static AgentRepository Create(bool git = false)
        {
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cis-agent-tests", Guid.NewGuid().ToString("N"));
            var repository = new AgentRepository(path);
            repository.Write(".cis/repository.yml", "schema_version: 1\nrepository:\n  id: agent-fixture\ndocumentation_root: docs/cis\n");
            repository.Write("docs/cis/catalog.yml", "schema_version: 1\nrepository: agent-fixture\ndocuments: []\n");
            repository.Write("docs/cis/references/agent-provider-profile.md", "| direct-dirty-working-tree | denied | test |\n");
            repository.Write(".gitignore", ".cis/local/\n");
            if (git)
            {
                repository.Git("init");
                repository.Git("config", "user.email", "test@example.test");
                repository.Git("config", "user.name", "CIS Tests");
                repository.CommitAll("baseline");
            }
            return repository;
        }
        public void AddEligibleChange(string planStatus = "Approved")
        {
            Write("docs/cis/changes/CIS-0001/plan.md", $"---\nstatus: {planStatus}\nfeature_spec_frontend: false\n---\n# Plan\n");
            Write("docs/cis/changes/CIS-0001/impact.md", "---\nstatus: Accepted\n---\n# Impact\n| Finding | Status |\n|---|---|\n| IMPACT-1 | accepted |\n");
            Write("docs/cis/changes/CIS-0001/agent-tasks/WORK-090.md", "---\ntask_status: Ready\ntargets: [\"agent-fixture\"]\n---\n# Backend\nImplement the bounded behavior.\n");
        }
        public void Write(string relative, string content)
        {
            var file = System.IO.Path.Combine(Path, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            File.WriteAllText(file, content);
        }
        public string Read(string relative) => File.ReadAllText(System.IO.Path.Combine(Path, relative.Replace('/', System.IO.Path.DirectorySeparatorChar)));
        public void CommitAll(string message) { Git("add", "."); Git("commit", "-m", message); }
        private string Git(params string[] arguments)
        {
            using var process = new Process { StartInfo = new("git") { WorkingDirectory = Path, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true } };
            foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);
            process.Start(); var output = process.StandardOutput.ReadToEnd(); var error = process.StandardError.ReadToEnd(); process.WaitForExit();
            if (process.ExitCode != 0) throw new InvalidOperationException(error); return output;
        }
        public void Dispose()
        {
            try
            {
                if (Directory.Exists(System.IO.Path.Combine(Path, ".git")))
                    Git("worktree", "prune", "--expire", "now");
                Directory.Delete(Path, true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
