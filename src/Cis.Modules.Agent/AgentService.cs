using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cis.Abstractions;

namespace Cis.Modules.Agent;

public sealed record AgentTaskEnvelope(int SchemaVersion, string Id, string RepositoryId, string ChangeId, string TaskId,
    string Provider, string CanonicalTaskPath, string CanonicalTaskDigest, string PreparedAtUtc, string InstructionMarkdown,
    IReadOnlyList<string> ContextArtifacts, IReadOnlyList<string> Constraints, string? TargetRepositoryId = null,
    string? RepositoryRevision = null, string? WorkingTreeDigest = null, string? Mode = null, string? Permission = null,
    string? AcceptedScopeDigest = null, string? ExpiresAtUtc = null);
public sealed record AgentResultDocument(int SchemaVersion, string EnvelopeId, string Status, string Summary,
    IReadOnlyList<string> ChangedFiles, IReadOnlyList<string> Validations, IReadOnlyList<string> Evidence);
public sealed record AgentImportRecord(string EnvelopeId, string TaskId, string ImportedAtUtc, string ResultDigest,
    string Status, string Summary, IReadOnlyList<string> ChangedFiles, IReadOnlyList<string> Validations, IReadOnlyList<string> Evidence);
public sealed record AgentRunManifest(int SchemaVersion, string RunId, int Attempt, string ChangeId, string TaskId,
    string EnvelopeId, string EnvelopeDigest, string Provider, string Transport, string Mode, string Permission,
    string AuthorityRepositoryId, string TargetRepositoryId, string TargetRepositoryPath, string WorkingDirectory,
    bool IsolatedWorktree, string RepositoryRevision, bool RepositoryDirty, string WorkingTreeDigest, string TaskDigest,
    string AcceptedScopeDigest, string? ProviderVersion, string ProfileDigest, string StartedAtUtc, string UpdatedAtUtc,
    string? CompletedAtUtc, string Status, string? FailureKind, string? ProviderSessionId, int? ProcessId,
    string? ProcessStartedAtUtc, string Actor, int TimeoutSeconds, int StartupTimeoutSeconds = 30,
    int IdleTimeoutSeconds = 300, string? ExecutablePath = null, string? ExecutableDigest = null,
    string? ProviderProtocol = null, string? ContextManifestDigest = null, string? ResultDigest = null);
public sealed record AgentRunEvent(int SchemaVersion, string RunId, int Attempt, long Sequence, string TimestampUtc,
    string Kind, string Message, string? ProviderEventType, string? ProviderSessionId, string? RawJson,
    string? RequestedCapability, string? RequestedTarget, long? InputTokens, long? OutputTokens, decimal? Cost,
    int? ProcessId, string? ProcessStartedAtUtc);
public sealed record AgentPermissionRecord(int SchemaVersion, string RunId, int Attempt, string Provider,
    string Capability, string? Target, string Actor, string Decision, string TimestampUtc, string Rationale);
public sealed record AgentRunArtifact(string Path, string Sha256, bool Valid);
public sealed record AgentRunView(AgentRunManifest Manifest, IReadOnlyList<AgentRunEvent> Events,
    AgentResultDocument? Result, IReadOnlyList<AgentPermissionRecord> Permissions, IReadOnlyList<AgentRunArtifact> Artifacts);
public sealed record AgentResult(string Status, string? RepositoryPath, AgentTaskEnvelope? Envelope,
    IReadOnlyList<CisAgentProviderDescriptor> Providers, IReadOnlyList<CisAgentProviderDiagnosis> Diagnoses,
    IReadOnlyList<AgentImportRecord> Imports, IReadOnlyList<AgentRunManifest> Runs, AgentRunView? Run,
    IReadOnlyList<string> Diagnostics, bool Applied)
{
    public int ExitCode => Diagnostics.Any(item => item.StartsWith("ERROR:", StringComparison.Ordinal))
        || Status is "failed" or "timedout" or "invalid-evidence" or "interrupted" or "recovery-partial" ? 4 : 0;
}
internal sealed record AgentCompletion(string Summary, IReadOnlyList<string> ChangedFiles,
    IReadOnlyList<string> Validations, IReadOnlyList<string> Evidence);

public sealed partial class AgentService
{
    public const string RootPath = ".cis/local/agents";
    private const string PortableProvider = "portable";
    private const int MaximumPersistedMessageCharacters = 64 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    { WriteIndented = true, PropertyNameCaseInsensitive = true };
    private static readonly JsonSerializerOptions JsonLineOptions = new(JsonSerializerDefaults.Web)
    { PropertyNameCaseInsensitive = true };
    private static readonly CisAgentProviderDescriptor PortableDescriptor = new(PortableProvider, "Portable envelope",
        "envelope", false, ["envelope"], [CisAgentRunModes.Plan, CisAgentRunModes.Implement, CisAgentRunModes.Review],
        [CisAgentPermissions.ReadOnly], false, false,
        "Writes a provider-neutral JSON envelope for a human, editor, or external agent.");

    private readonly ICisRepositoryContextResolver _resolver;
    private readonly ICisWorkspaceRegistry? _workspaceRegistry;
    private readonly Func<DateTimeOffset> _clock;
    private readonly IReadOnlyList<ICisAgentProvider> _providers;

    public AgentService(ICisRepositoryContextResolver resolver, Func<DateTimeOffset>? clock = null)
        : this(resolver, [], null, clock) { }
    public AgentService(ICisRepositoryContextResolver resolver, IEnumerable<ICisAgentProvider> providers,
        ICisWorkspaceRegistry? workspaceRegistry = null, Func<DateTimeOffset>? clock = null)
    { _resolver = resolver; _providers = providers.OrderBy(item => item.Descriptor.Id, StringComparer.Ordinal).ToArray(); _workspaceRegistry = workspaceRegistry; _clock = clock ?? (() => DateTimeOffset.UtcNow); }

    public AgentResult Providers(string repositoryPath)
    { var context = Resolve(repositoryPath, out var diagnostics); ValidateProviderRegistration(diagnostics); return New(context, diagnostics.Count == 0 ? "available" : "invalid", diagnostics: diagnostics); }

    public AgentResult Diagnose(string repositoryPath, string providerId)
    {
        var context = Resolve(repositoryPath, out var diagnostics); if (context is null) return New(null, "invalid-repository", diagnostics: diagnostics);
        if (providerId.Equals(PortableProvider, StringComparison.OrdinalIgnoreCase))
            return New(context, "ready", diagnoses: [new(PortableProvider, "ready", true, null, "1", true, ["envelope"], [])], diagnostics: diagnostics);
        var provider = FindProvider(providerId, diagnostics); if (provider is null) return New(context, "invalid-provider", diagnostics: diagnostics);
        var diagnosis = SafeDiagnose(provider, context.RepositoryPath); return New(context, diagnosis.Status, diagnoses: [diagnosis], diagnostics: diagnostics);
    }

    public AgentResult Prepare(string repositoryPath, string changeId, string taskId, string provider)
    {
        var context = Resolve(repositoryPath, out var diagnostics); if (context is null) return New(null, "invalid-repository", diagnostics: diagnostics);
        if (!AllDescriptors().Any(item => item.Id.Equals(provider, StringComparison.OrdinalIgnoreCase))) diagnostics.Add($"ERROR: Unknown agent provider '{provider}'.");
        var task = FindTask(context, changeId, taskId, diagnostics); if (task is null || diagnostics.Count > 0) return New(context, "invalid", diagnostics: diagnostics);
        var text = File.ReadAllText(task); var status = FrontMatter(text, "task_status") ?? FrontMatter(text, "status");
        if (status is not null && status.Equals("Blocked", StringComparison.OrdinalIgnoreCase)) diagnostics.Add("ERROR: A blocked task cannot be prepared for an agent.");
        if (ContainsUnapprovedDesignGate(text) && !IsDesignPreparationTask(text))
            diagnostics.Add("ERROR: Task is behind an unapproved design gate.");
        if (diagnostics.Count > 0) return New(context, "blocked", diagnostics: diagnostics);
        var envelope = CreateEnvelope(context, changeId, taskId, provider, text, task, null, null, null, null);
        var output = EnvelopePath(context, changeId, taskId); WriteAtomic(output, JsonSerializer.Serialize(envelope, JsonOptions));
        return New(context, "prepared", envelope, diagnostics: diagnostics, applied: true);
    }

    public AgentResult Run(string repositoryPath, string changeId, string taskId, string providerId, string mode,
        string permission, string? targetRepositoryId, string? transport, int timeoutSeconds, bool approveWithinCeiling, string actor,
        CancellationToken cancellationToken = default, Action<CisAgentProviderEvent>? progress = null)
    {
        var context = Resolve(repositoryPath, out var diagnostics); if (context is null) return New(null, "invalid-repository", diagnostics: diagnostics);
        var provider = FindProvider(providerId, diagnostics); ValidateExecutionOptions(provider, mode, permission, transport, timeoutSeconds, actor, diagnostics);
        var task = FindTask(context, changeId, taskId, diagnostics); if (task is not null) ValidateTaskEligibility(context, changeId, File.ReadAllText(task), diagnostics);
        if (provider is null || task is null || diagnostics.Count > 0) return New(context, "blocked", diagnostics: diagnostics);
        var target = ResolveTarget(context, File.ReadAllText(task), targetRepositoryId, diagnostics); if (target is null || diagnostics.Count > 0) return New(context, "invalid-target", diagnostics: diagnostics);
        var diagnosis = SafeDiagnose(provider, target.RepositoryPath);
        if (!diagnosis.Available)
        { diagnostics.AddRange(diagnosis.Diagnostics.Select(item => "ERROR: " + item)); if (diagnostics.Count == 0) diagnostics.Add($"ERROR: Provider '{providerId}' is not available."); return New(context, diagnosis.Status, diagnoses: [diagnosis], diagnostics: diagnostics); }
        var selectedTransport = transport ?? provider.Descriptor.Transports[0]; var runId = NewRunId();
        var lockPath = AcquireLock(context, changeId, taskId, target.Id, runId, diagnostics); if (lockPath is null) return New(context, "locked", diagnostics: diagnostics);
        try
        {
            var working = ResolveWorkingDirectory(context, target, runId, permission, diagnostics); if (working is null) return New(context, "invalid-workspace", diagnostics: diagnostics);
            var taskText = File.ReadAllText(task); var snapshot = RepositorySnapshot(target.RepositoryPath);
            var envelope = CreateEnvelope(context, changeId, taskId, providerId, taskText, task, target.Id, target.RepositoryPath, mode, permission);
            var envelopePath = EnvelopePath(context, changeId, taskId); WriteAtomic(envelopePath, JsonSerializer.Serialize(envelope, JsonOptions));
            var executable = ExecutableProvenance(diagnosis.Executable);
            var now = UtcNow(); var manifest = new AgentRunManifest(1, runId, 1, changeId, taskId, envelope.Id, Sha(File.ReadAllText(envelopePath)),
                providerId, selectedTransport, mode, permission, context.RepositoryId, target.Id, target.RepositoryPath, working.Value.Path,
                working.Value.Isolated, snapshot.Revision, snapshot.Dirty, snapshot.Digest, envelope.CanonicalTaskDigest,
                envelope.AcceptedScopeDigest ?? string.Empty, diagnosis.Version, DigestOptional(Path.Combine(context.DocumentationPath, "references", "agent-provider-profile.md")),
                now, now, null, CisAgentRunStates.Prepared, null, null, null, null, actor.Trim(), timeoutSeconds,
                Math.Min(30, timeoutSeconds), Math.Min(300, timeoutSeconds), executable.Path, executable.Digest,
                selectedTransport, envelope.AcceptedScopeDigest);
            InitializeRun(context, manifest);
            return ExecuteRun(context, provider, manifest, envelope, BuildPrompt(envelope), approveWithinCeiling, cancellationToken, diagnostics, diagnosis, progress);
        }
        finally { ReleaseLock(lockPath); }
    }

    public AgentResult Resume(string repositoryPath, string runId, string? message, string actor, string reason, bool approveWithinCeiling,
        CancellationToken cancellationToken = default, Action<CisAgentProviderEvent>? progress = null)
    {
        var context = Resolve(repositoryPath, out var diagnostics); if (context is null) return New(null, "invalid-repository", diagnostics: diagnostics);
        if (string.IsNullOrWhiteSpace(actor) || string.IsNullOrWhiteSpace(reason)) diagnostics.Add("ERROR: Resume actor and reason are required.");
        var view = ReadRun(context, runId, diagnostics); if (view is null) return New(context, "not-found", diagnostics: diagnostics);
        if (!CisAgentRunStates.IsTerminal(view.Manifest.Status)) diagnostics.Add("ERROR: Only a terminal or interrupted run can be resumed.");
        var provider = FindProvider(view.Manifest.Provider, diagnostics); if (provider is not null && !provider.Descriptor.SupportsResume) diagnostics.Add($"ERROR: Provider '{provider.Descriptor.Id}' does not support resume.");
        if (!Directory.Exists(view.Manifest.WorkingDirectory)) diagnostics.Add("ERROR: The recorded run working directory no longer exists.");
        if (provider is null || diagnostics.Count > 0) return New(context, "blocked", runs: ReadRunManifests(context), run: view, diagnostics: diagnostics);
        var envelopePath = EnvelopePath(context, view.Manifest.ChangeId, view.Manifest.TaskId); var envelope = Read<AgentTaskEnvelope>(envelopePath, "envelope", diagnostics);
        if (envelope is null || Sha(File.ReadAllText(envelopePath)) != view.Manifest.EnvelopeDigest) diagnostics.Add("ERROR: The run envelope is missing or changed; prepare a new run instead of resuming.");
        if (envelope?.ExpiresAtUtc is { } expires && (!DateTimeOffset.TryParse(expires, out var expiry) || _clock().ToUniversalTime() > expiry.ToUniversalTime()))
            diagnostics.Add("ERROR: The retained agent envelope expired; prepare a new run instead of resuming.");
        if (diagnostics.Count > 0) return New(context, "blocked", envelope, run: view, diagnostics: diagnostics);
        var lockPath = AcquireLock(context, view.Manifest.ChangeId, view.Manifest.TaskId, view.Manifest.TargetRepositoryId, runId, diagnostics); if (lockPath is null) return New(context, "locked", envelope, run: view, diagnostics: diagnostics);
        try
        {
            var updated = view.Manifest with { Attempt = view.Manifest.Attempt + 1, Status = CisAgentRunStates.Prepared,
                StartedAtUtc = UtcNow(), UpdatedAtUtc = UtcNow(), CompletedAtUtc = null, FailureKind = null,
                ProcessId = null, ProcessStartedAtUtc = null, Actor = actor.Trim() };
            WriteManifest(context, updated); AppendEvent(context, updated, new("resume", Limit(reason), ProviderSessionId: updated.ProviderSessionId));
            var diagnosis = SafeDiagnose(provider, updated.TargetRepositoryPath);
            var continuation = string.IsNullOrWhiteSpace(message)
                ? "Continue the bounded CIS task from the retained provider session and return the required structured completion JSON."
                : message.Trim();
            var prompt = BuildPrompt(envelope!) + "\nContinuation instruction:\n" + continuation + "\n";
            return ExecuteRun(context, provider, updated, envelope!, prompt, approveWithinCeiling, cancellationToken, diagnostics, diagnosis, progress);
        }
        finally { ReleaseLock(lockPath); }
    }

    public AgentResult Cancel(string repositoryPath, string runId, string actor, string reason)
    {
        var context = Resolve(repositoryPath, out var diagnostics); if (context is null) return New(null, "invalid-repository", diagnostics: diagnostics);
        if (string.IsNullOrWhiteSpace(actor) || string.IsNullOrWhiteSpace(reason)) diagnostics.Add("ERROR: Cancellation actor and reason are required.");
        var view = ReadRun(context, runId, diagnostics); if (view is null) return New(context, "not-found", diagnostics: diagnostics);
        if (CisAgentRunStates.IsTerminal(view.Manifest.Status)) diagnostics.Add("ERROR: The run is already terminal.");
        if (view.Manifest.ProcessId is null || view.Manifest.ProcessStartedAtUtc is null) diagnostics.Add("ERROR: The run has no validated owned process identity.");
        if (diagnostics.Count > 0) return New(context, "blocked", run: view, diagnostics: diagnostics);
        var cancelling = view.Manifest with { Status = CisAgentRunStates.Cancelling, UpdatedAtUtc = UtcNow(), Actor = actor.Trim() };
        WriteManifest(context, cancelling); AppendEvent(context, cancelling, new("cancelling", Limit(reason)));
        try
        {
            using var process = Process.GetProcessById(view.Manifest.ProcessId!.Value); var recorded = DateTimeOffset.Parse(view.Manifest.ProcessStartedAtUtc!); var actual = process.StartTime.ToUniversalTime();
            if (Math.Abs((actual - recorded).TotalSeconds) > 2) diagnostics.Add("ERROR: Process identity no longer matches the recorded start time; cancellation was refused.");
            else { process.Kill(entireProcessTree: true); process.WaitForExit(5_000); }
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        { diagnostics.Add("ERROR: Owned provider process could not be cancelled safely: " + Limit(exception.Message)); }
        if (diagnostics.Count > 0) return New(context, "failed", run: view, diagnostics: diagnostics);
        var manifest = view.Manifest with { Status = CisAgentRunStates.Cancelled, FailureKind = "cancellation", UpdatedAtUtc = UtcNow(), CompletedAtUtc = UtcNow(), Actor = actor.Trim() };
        WriteManifest(context, manifest); AppendEvent(context, manifest, new("cancelled", Limit(reason)));
        return New(context, "cancelled", run: ReadRun(context, runId, diagnostics), diagnostics: diagnostics, applied: true);
    }

    public AgentResult Recover(string repositoryPath, string runId, string actor, string reason)
    {
        var context = Resolve(repositoryPath, out var diagnostics); if (context is null) return New(null, "invalid-repository", diagnostics: diagnostics);
        if (string.IsNullOrWhiteSpace(actor) || string.IsNullOrWhiteSpace(reason)) diagnostics.Add("ERROR: Recovery actor and reason are required.");
        var view = ReadRun(context, runId, diagnostics); if (view is null) return New(context, "not-found", diagnostics: diagnostics);
        if (CisAgentRunStates.IsTerminal(view.Manifest.Status)) diagnostics.Add("ERROR: Only a non-terminal orphaned run can be recovered as interrupted.");
        if (view.Manifest.ProcessId is { } processId && ProcessIdentityMatches(processId, view.Manifest.ProcessStartedAtUtc))
            diagnostics.Add("ERROR: The recorded provider process is still active; cancel it instead of recovering the lock.");
        if (view.Manifest.ProcessId is null && DateTimeOffset.TryParse(view.Manifest.UpdatedAtUtc, out var updated)
            && _clock().ToUniversalTime() - updated.ToUniversalTime() < TimeSpan.FromSeconds(30))
            diagnostics.Add("ERROR: The run is still inside the startup recovery grace period.");
        var lockPath = LockPath(context, view.Manifest.ChangeId, view.Manifest.TaskId, view.Manifest.TargetRepositoryId);
        if (File.Exists(lockPath))
        {
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(lockPath));
                var owner = document.RootElement.TryGetProperty("runId", out var id) ? id.GetString() : null;
                if (!string.Equals(owner, runId, StringComparison.Ordinal)) diagnostics.Add("ERROR: The task lock belongs to another run and was not changed.");
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            { diagnostics.Add("ERROR: The task lock could not be validated safely: " + Limit(exception.Message)); }
        }
        if (diagnostics.Count > 0) return New(context, "blocked", run: view, diagnostics: diagnostics);
        var interrupted = view.Manifest with { Status = CisAgentRunStates.Interrupted, FailureKind = "orphaned-process",
            UpdatedAtUtc = UtcNow(), CompletedAtUtc = UtcNow(), Actor = actor.Trim() };
        WriteManifest(context, interrupted); AppendEvent(context, interrupted, new("recovered", Limit(reason)));
        try { if (File.Exists(lockPath)) File.Delete(lockPath); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        { diagnostics.Add("ERROR: The validated stale task lock could not be removed: " + Limit(exception.Message)); }
        return New(context, diagnostics.Count == 0 ? "recovered" : "recovery-partial", run: ReadRun(context, runId, []), diagnostics: diagnostics, applied: true);
    }

    public AgentResult Runs(string repositoryPath, string? changeId = null, string? taskId = null, string? status = null)
    {
        var context = Resolve(repositoryPath, out var diagnostics); if (context is null) return New(null, "invalid-repository", diagnostics: diagnostics);
        var runs = ReadRunManifests(context).Where(item => changeId is null || item.ChangeId.Equals(changeId, StringComparison.OrdinalIgnoreCase))
            .Where(item => taskId is null || item.TaskId.Equals(taskId, StringComparison.OrdinalIgnoreCase))
            .Where(item => status is null || item.Status.Equals(status, StringComparison.OrdinalIgnoreCase)).ToArray();
        return New(context, "listed", runs: runs, diagnostics: diagnostics);
    }
    public AgentResult Show(string repositoryPath, string runId)
    { var context = Resolve(repositoryPath, out var diagnostics); if (context is null) return New(null, "invalid-repository", diagnostics: diagnostics); var run = ReadRun(context, runId, diagnostics); return New(context, run is null ? "not-found" : "found", run: run, diagnostics: diagnostics); }

    public AgentResult ImportResult(string repositoryPath, string envelopePath, string resultPath)
    {
        var context = Resolve(repositoryPath, out var diagnostics); if (context is null) return New(null, "invalid-repository", diagnostics: diagnostics);
        var resolvedEnvelope = ResolveInput(context, envelopePath, diagnostics); var resolvedResult = ResolveInput(context, resultPath, diagnostics);
        var envelope = Read<AgentTaskEnvelope>(resolvedEnvelope, "envelope", diagnostics); var result = Read<AgentResultDocument>(resolvedResult, "result", diagnostics);
        if (envelope is null || result is null) return New(context, "invalid", envelope, diagnostics: diagnostics);
        if (envelope.SchemaVersion is not (1 or 2)) diagnostics.Add("ERROR: Unsupported agent envelope schema version.");
        if (envelope.ExpiresAtUtc is { } expires && (!DateTimeOffset.TryParse(expires, out var expiry) || _clock().ToUniversalTime() > expiry.ToUniversalTime()))
            diagnostics.Add("ERROR: Agent envelope is expired or has an invalid expiry; prepare a fresh envelope.");
        if (result.SchemaVersion != 1) diagnostics.Add("ERROR: Unsupported agent result schema version.");
        if (!result.EnvelopeId.Equals(envelope.Id, StringComparison.Ordinal)) diagnostics.Add("ERROR: Result envelope identity does not match.");
        var task = Path.Combine(context.RepositoryPath, envelope.CanonicalTaskPath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(task) || Sha(File.ReadAllText(task)) != envelope.CanonicalTaskDigest) diagnostics.Add("ERROR: Canonical task changed after envelope preparation; prepare a new envelope.");
        foreach (var file in result.ChangedFiles) if (!SafeChangedFile(context, file)) diagnostics.Add($"ERROR: Changed file must be repository-relative or workspace-qualified as <repository-id>::<relative-path>: {file}");
        if (string.IsNullOrWhiteSpace(result.Summary)) diagnostics.Add("ERROR: Agent result summary is required.");
        if (diagnostics.Count > 0) return New(context, "rejected", envelope, diagnostics: diagnostics);
        var raw = File.ReadAllText(resolvedResult!); var record = new AgentImportRecord(envelope.Id, envelope.TaskId, UtcNow(), Sha(raw), result.Status, result.Summary, result.ChangedFiles, result.Validations, result.Evidence);
        var output = Path.Combine(context.RepositoryPath, RootPath.Replace('/', Path.DirectorySeparatorChar), "results", SafeFile(envelope.ChangeId), SafeFile(envelope.TaskId), record.ResultDigest + ".json");
        WriteAtomic(output, JsonSerializer.Serialize(record, JsonOptions)); AppendCanonicalEvidence(task, record, Relative(context.RepositoryPath, output));
        return New(context, "imported", envelope, diagnostics: diagnostics, applied: true);
    }
    public AgentResult Status(string repositoryPath)
    { var context = Resolve(repositoryPath, out var diagnostics); return New(context, context is null ? "invalid-repository" : "available", diagnostics: diagnostics); }

    private AgentResult ExecuteRun(CisRepositoryContext context, ICisAgentProvider provider, AgentRunManifest manifest,
        AgentTaskEnvelope envelope, string prompt, bool approveWithinCeiling, CancellationToken cancellationToken,
        List<string> diagnostics, CisAgentProviderDiagnosis diagnosis, Action<CisAgentProviderEvent>? progress)
    {
        manifest = manifest with { Status = CisAgentRunStates.Starting, UpdatedAtUtc = UtcNow() }; WriteManifest(context, manifest); AppendEvent(context, manifest, new("state", "Agent run is starting."));
        var request = new CisAgentExecutionRequest(manifest.RunId, manifest.Attempt, manifest.Provider, manifest.Transport, manifest.Mode,
            manifest.Permission, manifest.WorkingDirectory, prompt, TimeSpan.FromSeconds(manifest.TimeoutSeconds), manifest.ProviderSessionId,
            approveWithinCeiling, manifest.Actor, AllowedEnvironment(),
            TimeSpan.FromSeconds(manifest.StartupTimeoutSeconds > 0
                ? manifest.StartupTimeoutSeconds : Math.Min(30, manifest.TimeoutSeconds)),
            TimeSpan.FromSeconds(manifest.IdleTimeoutSeconds > 0
                ? manifest.IdleTimeoutSeconds : Math.Min(300, manifest.TimeoutSeconds)));
        manifest = manifest with { Status = CisAgentRunStates.Running, UpdatedAtUtc = UtcNow() }; WriteManifest(context, manifest); AppendEvent(context, manifest, new("state", "Agent run is running."));
        CisAgentProviderExecutionResult providerResult;
        try
        {
            providerResult = provider.Execute(request, item =>
            {
                var current = ReadManifest(context, manifest.RunId, []) ?? manifest;
                var state = item.Kind == CisAgentRunStates.AwaitingPermission ? CisAgentRunStates.AwaitingPermission : current.Status == CisAgentRunStates.AwaitingPermission ? CisAgentRunStates.Running : current.Status;
                current = current with { Status = state, UpdatedAtUtc = UtcNow(), ProviderSessionId = item.ProviderSessionId ?? current.ProviderSessionId,
                    ProcessId = item.ProcessId ?? current.ProcessId, ProcessStartedAtUtc = item.ProcessStartedAtUtc ?? current.ProcessStartedAtUtc };
                WriteManifest(context, current); AppendEvent(context, current, item); progress?.Invoke(item);
                if (item.RequestedCapability is not null) AppendPermission(context, current, item, item.RequestApproved == true);
            }, cancellationToken);
        }
        catch (Exception exception) when (IsRecoverableProviderException(exception))
        { providerResult = new(CisAgentRunStates.Failed, null, manifest.ProviderSessionId, string.Empty, [], [], [], null, null, null, "runner-infrastructure", [Limit(exception.Message)]); }
        var currentManifest = ReadManifest(context, manifest.RunId, []) ?? manifest; var changedFiles = ChangedFiles(currentManifest.WorkingDirectory);
        var completion = ParseCompletion(providerResult.Summary); var finalState = currentManifest.Status == CisAgentRunStates.Cancelled ? CisAgentRunStates.Cancelled : providerResult.Status;
        if (currentManifest.Status == CisAgentRunStates.Interrupted) finalState = CisAgentRunStates.Interrupted;
        if (finalState == CisAgentRunStates.Succeeded && completion is null) finalState = CisAgentRunStates.InvalidEvidence;
        if (finalState == CisAgentRunStates.Succeeded && currentManifest.Mode == CisAgentRunModes.Implement && completion!.Validations.Count == 0) finalState = CisAgentRunStates.InvalidEvidence;
        if (finalState == CisAgentRunStates.Succeeded && completion is not null && changedFiles.Count > 0 && completion.ChangedFiles.Count == 0) finalState = CisAgentRunStates.InvalidEvidence;
        var result = new AgentResultDocument(1, envelope.Id, finalState, completion?.Summary ?? providerResult.Summary, changedFiles,
            completion?.Validations ?? providerResult.Validations, completion?.Evidence ?? providerResult.Evidence);
        var runRoot = RunPath(context, manifest.RunId); var resultPath = Path.Combine(runRoot, "result.json");
        WriteAtomic(resultPath, JsonSerializer.Serialize(result, JsonOptions));
        currentManifest = currentManifest with { Status = finalState, FailureKind = finalState == CisAgentRunStates.Succeeded ? null : providerResult.FailureKind ?? finalState.ToLowerInvariant(),
            ProviderSessionId = providerResult.SessionId ?? currentManifest.ProviderSessionId, UpdatedAtUtc = UtcNow(), CompletedAtUtc = UtcNow(),
            ResultDigest = ShaFile(resultPath) };
        WriteManifest(context, currentManifest); AppendEvent(context, currentManifest, new("state", $"Agent run completed with status {finalState}.", ProviderSessionId: currentManifest.ProviderSessionId,
            InputTokens: providerResult.InputTokens, OutputTokens: providerResult.OutputTokens, Cost: providerResult.Cost));
        var artifacts = new[] { "manifest.json", "events.jsonl", "permissions.jsonl", "result.json" }.Where(name => File.Exists(Path.Combine(runRoot, name)))
            .Select(name => new { path = name, sha256 = ShaFile(Path.Combine(runRoot, name)) }).ToArray();
        WriteAtomic(Path.Combine(runRoot, "artifacts.json"), JsonSerializer.Serialize(artifacts, JsonOptions));
        diagnostics.AddRange(providerResult.Diagnostics.Select(item => "WARNING: " + Limit(item)));
        if (finalState == CisAgentRunStates.InvalidEvidence) diagnostics.Add("ERROR: Provider execution ended without a readable structured completion containing summary, changedFiles, validations, and evidence.");
        return New(context, finalState.ToLowerInvariant(), envelope, [diagnosis], ReadRunManifests(context), ReadRun(context, manifest.RunId, []), diagnostics, true);
    }

    private AgentTaskEnvelope CreateEnvelope(CisRepositoryContext context, string changeId, string taskId, string provider,
        string taskText, string taskPath, string? target, string? targetRepositoryPath, string? mode, string? permission)
    {
        var relative = Relative(context.RepositoryPath, taskPath); var artifacts = new List<string> { relative };
        foreach (var candidate in new[] { "proposal.md", "impact.md", "plan.md", "decisions.md", "test-cases.md", "verification.md" })
        { var path = Path.Combine(context.DocumentationPath, "changes", changeId, candidate); if (File.Exists(path)) artifacts.Add(Relative(context.RepositoryPath, path)); }
        var planPath = Path.Combine(context.DocumentationPath, "changes", changeId, "plan.md");
        if (File.Exists(planPath) && FrontMatter(File.ReadAllText(planPath), "feature_spec_path") is { } feature
            && CisPathSafety.TryResolveUnderRoot(context.RepositoryPath, feature, out var featurePath) && File.Exists(featurePath))
            artifacts.Add(Relative(context.RepositoryPath, featurePath));
        foreach (var candidate in new[]
        {
            Path.Combine(context.DocumentationPath, "references", "agent-provider-profile.md"),
            Path.Combine(context.DocumentationPath, "references", "repository-profile.md"),
            Path.Combine(context.RepositoryPath, ".github", "skills", "cis-agent-execution", "SKILL.md"),
            Path.Combine(context.RepositoryPath, ".github", "instructions", "cis-agent-execution.instructions.md"),
        })
            if (File.Exists(candidate)) artifacts.Add(Relative(context.RepositoryPath, candidate));
        artifacts = artifacts.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var revision = RepositorySnapshot(targetRepositoryPath ?? context.RepositoryPath);
        var scopeDigest = Sha(string.Join("\n", artifacts.Select(path => path + ":" + DigestOptional(Path.Combine(context.RepositoryPath, path.Replace('/', Path.DirectorySeparatorChar))))));
        var digest = Sha(taskText); var id = $"{context.RepositoryId}:{changeId}:{taskId}:{digest[..12]}";
        return new(target is null ? 1 : 2, id, context.RepositoryId, changeId, taskId, provider, relative, digest, UtcNow(), taskText, artifacts,
            ["Canonical Markdown remains authoritative.", "Do not infer approvals or completion.", "Return a structured final JSON object; do not edit CIS lifecycle evidence directly."],
            target, revision.Revision, revision.Digest, mode, permission, scopeDigest, _clock().AddHours(24).ToUniversalTime().ToString("O"));
    }
    private static string BuildPrompt(AgentTaskEnvelope envelope) => $"Execute only the following digest-bound CIS task and obey every constraint. The task and artifacts below are already the authoritative route; do not invoke repository index or lifecycle commands to rediscover them.\n\nBound context artifacts (inspect only as needed):\n{string.Join("\n", envelope.ContextArtifacts.Select(path => "- " + path))}\n\n{envelope.InstructionMarkdown}\n\nFinal response contract:\nReturn one JSON object with fields summary (string), changedFiles (string array), validations (string array), and evidence (string array). Do not wrap it in a Markdown fence.\n";
    private static AgentCompletion? ParseCompletion(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null; var trimmed = value.Trim();
        if (trimmed.StartsWith("```", StringComparison.Ordinal)) { var first = trimmed.IndexOf('\n'); var last = trimmed.LastIndexOf("```", StringComparison.Ordinal); if (first >= 0 && last > first) trimmed = trimmed[(first + 1)..last].Trim(); }
        try { var completion = JsonSerializer.Deserialize<AgentCompletion>(trimmed, JsonOptions); return completion is not null && !string.IsNullOrWhiteSpace(completion.Summary) ? completion : null; }
        catch (JsonException) { return null; }
    }
    private void ValidateTaskEligibility(CisRepositoryContext context, string changeId, string taskText, List<string> diagnostics)
    {
        var status = FrontMatter(taskText, "task_status") ?? FrontMatter(taskText, "status") ?? string.Empty;
        if (status is not ("Ready" or "InProgress")) diagnostics.Add($"ERROR: Direct execution requires task status Ready or InProgress; current status is '{status}'.");
        var planPath = Path.Combine(context.DocumentationPath, "changes", changeId, "plan.md");
        var planText = File.Exists(planPath) ? File.ReadAllText(planPath) : string.Empty;
        if (!File.Exists(planPath) || !string.Equals(FrontMatter(planText, "status"), "Approved", StringComparison.OrdinalIgnoreCase)) diagnostics.Add("ERROR: Direct execution requires an approved current plan.");
        var featurePath = FrontMatter(planText, "feature_spec_path");
        var approvedFeatureDigest = FrontMatter(planText, "feature_spec_sha256");
        if (featurePath is not null)
        {
            if (!CisPathSafety.TryResolveUnderRoot(context.RepositoryPath, featurePath, out var resolvedFeature) || !File.Exists(resolvedFeature))
                diagnostics.Add("ERROR: The approved plan references a missing or unsafe feature specification.");
            else
            {
                var currentDigest = "sha256:" + ShaFile(resolvedFeature);
                if (!string.Equals(approvedFeatureDigest, currentDigest, StringComparison.OrdinalIgnoreCase))
                    diagnostics.Add("ERROR: The approved feature specification changed after plan approval.");
                var taskFeatureDigest = FrontMatter(taskText, "feature_spec_sha256");
                if (taskFeatureDigest is not null && !string.Equals(taskFeatureDigest, currentDigest, StringComparison.OrdinalIgnoreCase))
                    diagnostics.Add("ERROR: The task feature-specification digest is stale.");
            }
        }
        var impactPath = Path.Combine(context.DocumentationPath, "changes", changeId, "impact.md");
        if (!File.Exists(impactPath) || File.ReadAllText(impactPath).Contains("| proposed |", StringComparison.OrdinalIgnoreCase)) diagnostics.Add("ERROR: Direct execution requires fully dispositioned impact findings.");
        var designPath = Path.Combine(context.DocumentationPath, "changes", changeId, "design.md");
        if (planText.Contains("feature_spec_frontend: true", StringComparison.OrdinalIgnoreCase)
            && !IsDesignPreparationTask(taskText)
            && (!File.Exists(designPath) || !File.ReadAllText(designPath).Contains("approval_status: Approved", StringComparison.OrdinalIgnoreCase)))
            diagnostics.Add("ERROR: Direct execution is blocked by the global design approval barrier.");
    }
    private void ValidateExecutionOptions(ICisAgentProvider? provider, string mode, string permission, string? transport, int timeoutSeconds, string actor, List<string> diagnostics)
    {
        ValidateProviderRegistration(diagnostics); if (!CisAgentRunModes.All.Contains(mode)) diagnostics.Add($"ERROR: Unsupported agent mode '{mode}'.");
        if (!CisAgentPermissions.All.Contains(permission)) diagnostics.Add($"ERROR: Unsupported agent permission '{permission}'.");
        if (timeoutSeconds is < 30 or > 86_400) diagnostics.Add("ERROR: Timeout must be between 30 and 86400 seconds."); if (string.IsNullOrWhiteSpace(actor)) diagnostics.Add("ERROR: Run actor is required.");
        if (provider is not null) { if (!provider.Descriptor.Modes.Contains(mode, StringComparer.Ordinal)) diagnostics.Add($"ERROR: Provider '{provider.Descriptor.Id}' does not support mode '{mode}'.");
            if (!provider.Descriptor.Permissions.Contains(permission, StringComparer.Ordinal)) diagnostics.Add($"ERROR: Provider '{provider.Descriptor.Id}' does not support permission '{permission}'.");
            if (transport is not null && !provider.Descriptor.Transports.Contains(transport, StringComparer.Ordinal)) diagnostics.Add($"ERROR: Provider '{provider.Descriptor.Id}' does not support transport '{transport}'."); }
    }
    private ICisAgentProvider? FindProvider(string id, List<string> diagnostics)
    { var matches = _providers.Where(item => item.Descriptor.Id.Equals(id, StringComparison.OrdinalIgnoreCase)).ToArray(); if (matches.Length == 0) diagnostics.Add($"ERROR: Unknown or non-executable agent provider '{id}'."); if (matches.Length > 1) diagnostics.Add($"ERROR: Duplicate agent provider identifier '{id}'."); return matches.Length == 1 ? matches[0] : null; }
    private void ValidateProviderRegistration(List<string> diagnostics)
    { foreach (var group in _providers.GroupBy(item => item.Descriptor.Id, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1)) diagnostics.Add($"ERROR: Duplicate agent provider identifier '{group.Key}'."); }
    private IReadOnlyList<CisAgentProviderDescriptor> AllDescriptors() => new[] { PortableDescriptor }.Concat(_providers.Select(item => item.Descriptor)).OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();

    private static CisAgentProviderDiagnosis SafeDiagnose(ICisAgentProvider provider, string repositoryPath)
    {
        try { return provider.Diagnose(repositoryPath); }
        catch (Exception exception) when (IsRecoverableProviderException(exception))
        {
            return new(provider.Descriptor.Id, "diagnostic-failure", false, null, null, false, [],
                ["Provider diagnosis failed safely: " + Limit(exception.Message)]);
        }
    }

    private static bool IsRecoverableProviderException(Exception exception)
        => exception is not (OutOfMemoryException or StackOverflowException or AccessViolationException);

    private CisWorkspaceRepository? ResolveTarget(CisRepositoryContext context, string taskText, string? requested, List<string> diagnostics)
    {
        var targets = FrontMatterArray(taskText, "targets"); var id = requested?.Trim();
        if (id is null) { if (targets.Count == 1) id = targets[0]; else if (targets.Count == 0) id = context.RepositoryId; else diagnostics.Add("ERROR: A multi-repository task requires explicit --target selection."); }
        if (id is null) return null; if (targets.Count > 0 && !targets.Contains(id, StringComparer.Ordinal)) diagnostics.Add($"ERROR: Target repository '{id}' is outside the task's declared targets.");
        if (id.Equals(context.RepositoryId, StringComparison.Ordinal)) return new(id, context.RepositoryPath, context.DocumentationRoot, "authority");
        var match = _workspaceRegistry?.Resolve(context.RepositoryPath).Workspace?.Repositories.SingleOrDefault(item => item.Id.Equals(id, StringComparison.Ordinal));
        if (match is null) diagnostics.Add($"ERROR: Target repository '{id}' is not registered in the CIS workspace."); return match;
    }
    private (string Path, bool Isolated)? ResolveWorkingDirectory(CisRepositoryContext authority, CisWorkspaceRepository target, string runId, string permission, List<string> diagnostics)
    {
        if (permission == CisAgentPermissions.ReadOnly) return (target.RepositoryPath, false);
        var gitRepository = IsGitRepository(target.RepositoryPath);
        if (AllowsDirectWorkingTree(authority)) return (target.RepositoryPath, false);
        if (!gitRepository)
        {
            diagnostics.Add("ERROR: Workspace-write execution requires a Git worktree or an explicitly reviewed direct-dirty-working-tree policy.");
            return null;
        }
        var worktree = Path.Combine(authority.RepositoryPath, RootPath.Replace('/', Path.DirectorySeparatorChar), "worktrees", runId, SafeFile(target.Id)); Directory.CreateDirectory(Path.GetDirectoryName(worktree)!);
        var snapshot = RepositorySnapshot(target.RepositoryPath);
        var revision = snapshot.Revision;
        if (snapshot.Dirty)
        {
            revision = CreateIsolatedSnapshot(authority, target, runId, diagnostics);
            if (revision is null) return null;
        }
        var start = new ProcessStartInfo("git") { WorkingDirectory = target.RepositoryPath, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in new[] { "worktree", "add", "--detach", worktree, revision }) start.ArgumentList.Add(argument);
        var result = CisProcessSafety.Run(start, TimeSpan.FromSeconds(30), 64 * 1024); if (result.TimedOut || result.ExitCode != 0) { diagnostics.Add("ERROR: Isolated Git worktree creation failed: " + Limit(result.StandardError)); return null; }
        return (worktree, true);
    }
    private static string? CreateIsolatedSnapshot(CisRepositoryContext authority, CisWorkspaceRepository target, string runId, List<string> diagnostics)
    {
        var root = Path.Combine(authority.RepositoryPath, RootPath.Replace('/', Path.DirectorySeparatorChar), "snapshots", runId);
        Directory.CreateDirectory(root);
        var index = Path.Combine(root, "index");
        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["GIT_INDEX_FILE"] = index,
            ["GIT_AUTHOR_NAME"] = "CIS isolated snapshot",
            ["GIT_AUTHOR_EMAIL"] = "info@andrewspiteri.dev",
            ["GIT_COMMITTER_NAME"] = "CIS isolated snapshot",
            ["GIT_COMMITTER_EMAIL"] = "info@andrewspiteri.dev",
        };
        try
        {
            foreach (var step in new[]
            {
                new[] { "read-tree", "HEAD" },
                new[] { "add", "-A", "--", "." },
            })
            {
                var result = Git(target.RepositoryPath, step, environment);
                if (result.TimedOut || result.ExitCode != 0)
                {
                    diagnostics.Add("ERROR: Dirty working-tree snapshot creation failed: " + Limit(result.StandardError));
                    return null;
                }
            }
            var tree = Git(target.RepositoryPath, ["write-tree"], environment);
            if (tree.TimedOut || tree.ExitCode != 0 || string.IsNullOrWhiteSpace(tree.StandardOutput))
            {
                diagnostics.Add("ERROR: Dirty working-tree snapshot tree could not be written: " + Limit(tree.StandardError));
                return null;
            }
            var commit = Git(target.RepositoryPath,
                ["commit-tree", tree.StandardOutput.Trim(), "-p", "HEAD", "-m", $"CIS isolated snapshot {runId}"], environment);
            if (commit.TimedOut || commit.ExitCode != 0 || string.IsNullOrWhiteSpace(commit.StandardOutput))
            {
                diagnostics.Add("ERROR: Dirty working-tree snapshot commit could not be written: " + Limit(commit.StandardError));
                return null;
            }
            return commit.StandardOutput.Trim();
        }
        finally
        {
            try { if (File.Exists(index)) File.Delete(index); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            try { if (Directory.Exists(root) && !Directory.EnumerateFileSystemEntries(root).Any()) Directory.Delete(root); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
    private static bool AllowsDirectWorkingTree(CisRepositoryContext authority)
    { var profile = Path.Combine(authority.DocumentationPath, "references", "agent-provider-profile.md"); return File.Exists(profile) && Regex.IsMatch(File.ReadAllText(profile), @"(?im)^\|\s*direct-dirty-working-tree\s*\|\s*allowed\s*\|"); }
    private static bool IsGitRepository(string path) => Directory.Exists(Path.Combine(path, ".git")) || Git(path, ["rev-parse", "--is-inside-work-tree"]).ExitCode == 0;
    private static (string Revision, bool Dirty, string Digest) RepositorySnapshot(string path)
    { var revision = Git(path, ["rev-parse", "HEAD"]); var status = Git(path, ["status", "--porcelain=v1", "--untracked-files=all"]); return (revision.ExitCode == 0 ? revision.StandardOutput.Trim() : "non-git", !string.IsNullOrWhiteSpace(status.StandardOutput), Sha(status.StandardOutput)); }
    private static IReadOnlyList<string> ChangedFiles(string path)
    { var status = Git(path, ["status", "--porcelain=v1", "--untracked-files=all"]); if (status.ExitCode != 0) return []; return status.StandardOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
        .Select(line => line.Length > 3 ? line[3..].Trim().Split(" -> ", StringSplitOptions.TrimEntries).Last() : string.Empty).Where(SafeRelative).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(); }
    private static CisProcessResult Git(string path, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string>? environment = null)
    { try { var start = new ProcessStartInfo("git") { WorkingDirectory = path, UseShellExecute = false, CreateNoWindow = true }; foreach (var argument in arguments) start.ArgumentList.Add(argument); if (environment is not null) foreach (var item in environment) start.Environment[item.Key] = item.Value; return CisProcessSafety.Run(start, TimeSpan.FromSeconds(15), 4 * 1024 * 1024); }
      catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException) { return new(null, false, string.Empty, exception.Message, false); } }
    private static IReadOnlyDictionary<string, string> AllowedEnvironment()
    { var names = new[] { "PATH", "PATHEXT", "SystemRoot", "WINDIR", "TEMP", "TMP", "HOME", "USERPROFILE", "CODEX_HOME", "CLAUDE_CONFIG_DIR", "LANG", "LC_ALL" }; return names.Select(name => (name, value: Environment.GetEnvironmentVariable(name))).Where(item => item.value is not null).ToDictionary(item => item.name, item => item.value!, StringComparer.OrdinalIgnoreCase); }

    private string? AcquireLock(CisRepositoryContext context, string change, string task, string target, string runId, List<string> diagnostics)
    {
        var root = Path.Combine(context.RepositoryPath, RootPath.Replace('/', Path.DirectorySeparatorChar), "locks"); Directory.CreateDirectory(root); var path = LockPath(context, change, task, target);
        if (File.Exists(path)) { try { using var document = JsonDocument.Parse(File.ReadAllText(path)); var existing = document.RootElement.TryGetProperty("runId", out var id) ? id.GetString() : null; var manifest = existing is null ? null : ReadManifest(context, existing, []);
                if (manifest is not null && !CisAgentRunStates.IsTerminal(manifest.Status)) { diagnostics.Add($"ERROR: Task and target already have active agent run '{existing}'."); return null; } File.Delete(path); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException) { diagnostics.Add("ERROR: Existing agent lock could not be validated safely: " + Limit(exception.Message)); return null; } }
        try { using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None); JsonSerializer.Serialize(stream, new { runId, createdAtUtc = UtcNow() }, JsonOptions); return path; }
        catch (IOException) { diagnostics.Add("ERROR: Another process acquired the agent task lock."); return null; }
    }
    private static void ReleaseLock(string? path) { if (path is null) return; try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    private static string LockPath(CisRepositoryContext context, string change, string task, string target)
        => Path.Combine(context.RepositoryPath, RootPath.Replace('/', Path.DirectorySeparatorChar), "locks", SafeFile(change + "-" + task + "-" + target) + ".json");
    private static bool ProcessIdentityMatches(int id, string? started)
    {
        if (!DateTimeOffset.TryParse(started, out var expected)) return false;
        try { using var process = Process.GetProcessById(id); return Math.Abs((process.StartTime.ToUniversalTime() - expected).TotalSeconds) <= 2; }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }
    private void InitializeRun(CisRepositoryContext context, AgentRunManifest manifest)
    { Directory.CreateDirectory(Path.Combine(RunPath(context, manifest.RunId), "attempts", manifest.Attempt.ToString(System.Globalization.CultureInfo.InvariantCulture))); WriteManifest(context, manifest); AppendEvent(context, manifest, new("state", "Agent run prepared.")); }
    private void AppendEvent(CisRepositoryContext context, AgentRunManifest manifest, CisAgentProviderEvent providerEvent)
    {
        var path = Path.Combine(RunPath(context, manifest.RunId), "events.jsonl"); var sequence = File.Exists(path) ? File.ReadLines(path).LongCount() + 1 : 1;
        var item = new AgentRunEvent(1, manifest.RunId, manifest.Attempt, sequence, UtcNow(), providerEvent.Kind, Limit(providerEvent.Message), providerEvent.ProviderEventType,
            providerEvent.ProviderSessionId, providerEvent.RawJson is null ? null : Limit(Redact(providerEvent.RawJson)), providerEvent.RequestedCapability, providerEvent.RequestedTarget,
            providerEvent.InputTokens, providerEvent.OutputTokens, providerEvent.Cost, providerEvent.ProcessId, providerEvent.ProcessStartedAtUtc);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.AppendAllText(path, JsonSerializer.Serialize(item, JsonLineOptions) + Environment.NewLine, new UTF8Encoding(false));
    }
    private void AppendPermission(CisRepositoryContext context, AgentRunManifest manifest, CisAgentProviderEvent item, bool approved)
    {
        var record = new AgentPermissionRecord(1, manifest.RunId, manifest.Attempt, manifest.Provider, item.RequestedCapability!, item.RequestedTarget, manifest.Actor,
            approved ? "accepted-within-ceiling" : "denied", UtcNow(), approved ? "Controller pre-authorized requests within the declared ceiling." : "Request exceeded or was not pre-authorized by the declared run policy.");
        File.AppendAllText(Path.Combine(RunPath(context, manifest.RunId), "permissions.jsonl"), JsonSerializer.Serialize(record, JsonLineOptions) + Environment.NewLine, new UTF8Encoding(false));
    }
    private void WriteManifest(CisRepositoryContext context, AgentRunManifest manifest)
    { var root = RunPath(context, manifest.RunId); Directory.CreateDirectory(root); WriteAtomic(Path.Combine(root, "manifest.json"), JsonSerializer.Serialize(manifest, JsonOptions)); var attempt = Path.Combine(root, "attempts", manifest.Attempt.ToString(System.Globalization.CultureInfo.InvariantCulture)); Directory.CreateDirectory(attempt); WriteAtomic(Path.Combine(attempt, "manifest.json"), JsonSerializer.Serialize(manifest, JsonOptions)); }
    private static AgentRunManifest? ReadManifest(CisRepositoryContext context, string runId, List<string> diagnostics) => SafeRunId(runId) ? Read<AgentRunManifest>(Path.Combine(RunPath(context, runId), "manifest.json"), "run manifest", diagnostics) : AddNull<AgentRunManifest>(diagnostics, "ERROR: Run ID is unsafe.");
    private static AgentRunView? ReadRun(CisRepositoryContext context, string runId, List<string> diagnostics)
    { var manifest = ReadManifest(context, runId, diagnostics); if (manifest is null) return null; var root = RunPath(context, runId); return new(manifest,
        ReadJsonLines<AgentRunEvent>(Path.Combine(root, "events.jsonl"), diagnostics), ReadOptional<AgentResultDocument>(Path.Combine(root, "result.json"), diagnostics),
        ReadJsonLines<AgentPermissionRecord>(Path.Combine(root, "permissions.jsonl"), diagnostics), ReadArtifacts(root, diagnostics)); }
    private static IReadOnlyList<AgentRunManifest> ReadRunManifests(CisRepositoryContext context)
    { var root = Path.Combine(context.RepositoryPath, RootPath.Replace('/', Path.DirectorySeparatorChar), "runs"); if (!Directory.Exists(root)) return []; return Directory.EnumerateDirectories(root).Select(path =>
        { try { return JsonSerializer.Deserialize<AgentRunManifest>(File.ReadAllText(Path.Combine(path, "manifest.json")), JsonOptions); } catch (Exception exception) when (exception is IOException or JsonException) { return null; } })
        .Where(item => item is not null).Cast<AgentRunManifest>().OrderByDescending(item => item.UpdatedAtUtc, StringComparer.Ordinal).ToArray(); }
    private static IReadOnlyList<T> ReadJsonLines<T>(string path, List<string> diagnostics)
    { if (!File.Exists(path)) return []; var output = new List<T>(); foreach (var line in File.ReadLines(path)) { try { if (JsonSerializer.Deserialize<T>(line, JsonLineOptions) is { } item) output.Add(item); } catch (JsonException) { diagnostics.Add($"ERROR: Derived JSONL is malformed: {path}"); break; } } return output; }
    private static T? ReadOptional<T>(string path, List<string> diagnostics) => File.Exists(path) ? Read<T>(path, "derived result", diagnostics) : default;
    private static IReadOnlyList<AgentRunArtifact> ReadArtifacts(string root, List<string> diagnostics)
    {
        var inventory = Path.Combine(root, "artifacts.json"); if (!File.Exists(inventory)) return [];
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(inventory)); var output = new List<AgentRunArtifact>();
            foreach (var item in document.RootElement.EnumerateArray())
            {
                var relative = item.TryGetProperty("path", out var pathValue) ? pathValue.GetString() : null;
                var digest = item.TryGetProperty("sha256", out var digestValue) ? digestValue.GetString() : null;
                var absolute = string.Empty;
                var validPath = relative is not null && SafeRelative(relative) && CisPathSafety.TryResolveUnderRoot(root, relative, out absolute) && File.Exists(absolute);
                var valid = validPath && digest is not null && string.Equals(ShaFile(absolute), digest, StringComparison.OrdinalIgnoreCase);
                if (relative is null || digest is null || !valid)
                    diagnostics.Add($"ERROR: Agent run artifact inventory entry is missing, unsafe, or stale: {relative ?? "unknown"}");
                output.Add(new(relative ?? "unknown", digest ?? "missing", valid));
            }
            return output;
        }
        catch (JsonException)
        {
            diagnostics.Add($"ERROR: Agent run artifact inventory is malformed: {inventory}");
            return [];
        }
    }

    private static void AppendCanonicalEvidence(string task, AgentImportRecord record, string path)
    {
        var text = File.ReadAllText(task); const string heading = "## Agent result imports"; var row = $"| {record.ImportedAtUtc} | `{record.EnvelopeId}` | {Escape(record.Status)} | {Escape(record.Summary)} | `{path}` | `{record.ResultDigest}` |";
        if (!text.Contains(heading, StringComparison.Ordinal)) text = text.TrimEnd() + $"\n\n{heading}\n\n| Imported UTC | Envelope | Status | Summary | Local evidence | Digest |\n|---|---|---|---|---|---|\n{row}\n";
        else { var next = text.IndexOf("\n## ", text.IndexOf(heading, StringComparison.Ordinal) + heading.Length, StringComparison.Ordinal); text = next < 0 ? text.TrimEnd() + "\n" + row + "\n" : text.Insert(next, "\n" + row); }
        WriteAtomic(task, text);
    }
    private static string Escape(string value) => value.Replace('|', '/').Replace('\r', ' ').Replace('\n', ' ').Trim();
    private static bool ContainsUnapprovedDesignGate(string text) => text.Contains("global-design-approval", StringComparison.OrdinalIgnoreCase) && !text.Contains("global-design-approval | approved", StringComparison.OrdinalIgnoreCase);
    private static bool IsDesignPreparationTask(string text)
    {
        var category = FrontMatter(text, "category");
        return category is not null && category.Trim().ToLowerInvariant() is "coordination" or "wireframe" or "design";
    }
    private static string? FrontMatter(string text, string key) { var match = Regex.Match(text, $"(?m)^{Regex.Escape(key)}:\\s*(?<v>[^\\r\\n]+)"); return match.Success ? match.Groups["v"].Value.Trim().Trim('\'', '"') : null; }
    private static IReadOnlyList<string> FrontMatterArray(string text, string key)
    { var value = FrontMatter(text, key); if (value is null) return []; value = value.Trim(); if (!value.StartsWith("[", StringComparison.Ordinal) || !value.EndsWith("]", StringComparison.Ordinal)) return []; try { return JsonSerializer.Deserialize<string[]>(value, JsonOptions) ?? []; } catch (JsonException) { return []; } }
    private static string? FindTask(CisRepositoryContext context, string change, string task, List<string> diagnostics)
    { var root = Path.Combine(context.DocumentationPath, "changes", change, "agent-tasks"); if (!Directory.Exists(root)) { diagnostics.Add($"ERROR: Change task directory does not exist: {change}"); return null; }
      var match = Directory.EnumerateFiles(root, "*.md").FirstOrDefault(path => Path.GetFileNameWithoutExtension(path).Equals(task, StringComparison.OrdinalIgnoreCase)); if (match is null) diagnostics.Add($"ERROR: Unknown task '{task}'."); return match; }
    private static string EnvelopePath(CisRepositoryContext context, string change, string task) => Path.Combine(context.RepositoryPath, RootPath.Replace('/', Path.DirectorySeparatorChar), "envelopes", SafeFile(change), SafeFile(task) + ".json");
    private static string RunPath(CisRepositoryContext context, string runId) => Path.Combine(context.RepositoryPath, RootPath.Replace('/', Path.DirectorySeparatorChar), "runs", runId);
    private static string? ResolveInput(CisRepositoryContext context, string path, List<string> diagnostics)
    { string absolute; try { absolute = Path.IsPathRooted(path) ? Path.GetFullPath(path) : Path.GetFullPath(Path.Combine(context.RepositoryPath, path)); }
      catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException) { diagnostics.Add("ERROR: Invalid input path: " + exception.Message); return null; }
      if (!File.Exists(absolute)) { diagnostics.Add($"ERROR: File does not exist: {path}"); return null; } return absolute; }
    private static T? Read<T>(string? path, string label, List<string> diagnostics)
    { if (path is null || !File.Exists(path)) { if (path is not null) diagnostics.Add($"ERROR: Missing {label}: {path}"); return default; }
      try { return JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOptions) ?? throw new JsonException("empty"); }
      catch (Exception exception) when (exception is JsonException or IOException) { diagnostics.Add($"ERROR: Invalid {label}: {exception.Message}"); return default; } }
    private static IReadOnlyList<AgentImportRecord> ReadImports(CisRepositoryContext context)
    { var root = Path.Combine(context.RepositoryPath, RootPath.Replace('/', Path.DirectorySeparatorChar), "results"); if (!Directory.Exists(root)) return []; return CisPathSafety.EnumerateFiles(root, "*.json").Select(path =>
        { try { return JsonSerializer.Deserialize<AgentImportRecord>(File.ReadAllText(path), JsonOptions); } catch (JsonException) { return null; } }).Where(item => item is not null).Cast<AgentImportRecord>().OrderBy(item => item.ImportedAtUtc, StringComparer.Ordinal).ToArray(); }
    private CisRepositoryContext? Resolve(string path, out List<string> diagnostics) { var result = _resolver.Resolve(path); diagnostics = result.Errors.Select(item => "ERROR: " + item).ToList(); return result.Context; }
    private AgentResult New(CisRepositoryContext? context, string status, AgentTaskEnvelope? envelope = null, IReadOnlyList<CisAgentProviderDiagnosis>? diagnoses = null,
        IReadOnlyList<AgentRunManifest>? runs = null, AgentRunView? run = null, IReadOnlyList<string>? diagnostics = null, bool applied = false)
        => new(status, context?.RepositoryPath, envelope, AllDescriptors(), diagnoses ?? [], context is null ? [] : ReadImports(context), runs ?? (context is null ? [] : ReadRunManifests(context)), run, diagnostics ?? [], applied);
    private static bool SafeChangedFile(CisRepositoryContext context, string value)
    { var separator = value.IndexOf("::", StringComparison.Ordinal); if (separator < 0) return SafeRelative(value); if (value.IndexOf("::", separator + 2, StringComparison.Ordinal) >= 0) return false;
      var repositoryId = value[..separator]; var relative = value[(separator + 2)..]; if (repositoryId.Length == 0 || relative.Length == 0 || repositoryId.Any(character => !char.IsLetterOrDigit(character) && character is not '-' and not '_' and not '.')) return false;
      var workspace = Path.Combine(context.RepositoryPath, ".cis", "workspace.yml"); if (!File.Exists(workspace) || !File.ReadLines(workspace).Any(line => Regex.IsMatch(line, $"^\\s*-?\\s*id:\\s*[\\\"']?{Regex.Escape(repositoryId)}[\\\"']?\\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))) return false; return SafeRelative(relative); }
    private static bool SafeRelative(string path) => !string.IsNullOrWhiteSpace(path) && !Path.IsPathRooted(path) && !path.Replace('\\', '/').Split('/').Any(item => item is ".." or "");
    private static bool SafeRunId(string value) => value.Length is > 0 and <= 100 && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');
    private static string SafeFile(string value) => new(value.Select(character => char.IsLetterOrDigit(character) || character is '-' or '_' ? character : '-').ToArray());
    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');
    private static string Sha(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static string ShaFile(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
    private static string DigestOptional(string path) => File.Exists(path) ? ShaFile(path) : "missing";
    private static (string? Path, string? Digest) ExecutableProvenance(string? executable)
    {
        if (string.IsNullOrWhiteSpace(executable)) return (null, null);
        var candidates = new List<string>();
        if (Path.IsPathRooted(executable)) candidates.Add(executable);
        else
        {
            var extensions = OperatingSystem.IsWindows()
                ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT").Split(';', StringSplitOptions.RemoveEmptyEntries)
                : [string.Empty];
            foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                foreach (var extension in extensions.Prepend(string.Empty).Distinct(StringComparer.OrdinalIgnoreCase))
                    candidates.Add(Path.Combine(directory, executable + extension));
        }
        var path = candidates.FirstOrDefault(File.Exists);
        if (path is null) return (executable, "unresolved");
        path = Path.GetFullPath(path);
        return (path, ShaFile(path));
    }
    private string NewRunId() => $"RUN-{_clock().ToUniversalTime():yyyyMMddHHmmss}-{Convert.ToHexString(RandomNumberGenerator.GetBytes(5))}";
    private string UtcNow() => _clock().ToUniversalTime().ToString("O");
    private static string Limit(string value) => value.Length <= MaximumPersistedMessageCharacters ? value : value[..MaximumPersistedMessageCharacters];
    private static string Redact(string value)
    {
        var redacted = Regex.Replace(value,
            "(?i)([\\\"']?(?:api[-_ ]?key|token|authorization|password)[\\\"']?\\s*[:=]\\s*)[^\\r\\n,;}]+",
            "$1[REDACTED]");
        return Regex.Replace(redacted, "(?i)(bearer\\s+)[A-Za-z0-9._~+/-]+=*", "$1[REDACTED]");
    }
    private static void WriteAtomic(string path, string value) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); var temporary = path + ".tmp"; File.WriteAllText(temporary, value, new UTF8Encoding(false)); File.Move(temporary, path, true); }
    private static T? AddNull<T>(List<string> diagnostics, string message) { diagnostics.Add(message); return default; }
}
