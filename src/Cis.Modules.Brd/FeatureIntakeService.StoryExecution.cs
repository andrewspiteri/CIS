using System.Text.Json;
using Cis.Abstractions;

namespace Cis.Modules.Brd;

public sealed partial class FeatureIntakeService
{
    public CisFeatureStoryResult ExecuteStoryTask(string workspacePath, string slug, string storyId, string taskId,
        bool execute = false, string? expectedPlanHash = null, string? expectedRevision = null, string? expectedExecutionHash = null,
        string actor = "", bool allowRemote = false, CancellationToken cancellation = default, Action<CisAgentProviderEvent>? progress = null,
        CisLocalStoryReviewRequest? localCandidate = null)
    {
        try
        {
            if (storyExecutor is null) throw new InvalidDataException("No story task execution service is loaded.");
            var state = ReadWizard(workspacePath, slug);
            var result = Story(workspacePath, slug, storyId, false);
            if (result.Errors.Count > 0) return result;
            var task = result.Tasks.SingleOrDefault(item => item.Id == taskId) ?? throw new InvalidDataException("Select a task in this story.");
            var taskProgress = result.TaskProgress.Single(item => item.Id == taskId);
            if (!taskProgress.CanExecute) return result with { Errors = [taskProgress.BlockedReason ?? "This task is not available for execution."] };
            var input = ReadDeliveryInput(state, false);
            var findings = StoryReadinessFindings(state, input, storyId, "execution", task);
            if (findings.Count > 0) return result with { Errors = findings };
            var executionBasis = StoryExecutionBasis(state, input, storyId, task);
            var work = StoryWork(state, input, result, task, actor, previous: taskProgress.Execution,
                responses: (taskProgress.ReviewFeedback ?? []).Where(answer => !string.IsNullOrWhiteSpace(answer.Answer)).ToArray(),
                includeScopedReviewAnswers: localCandidate is not null) with
                { LocalCandidate = localCandidate };
            if (localCandidate is not null && (allowRemote || executionBasis is null))
                throw new InvalidDataException("Retained local candidate review requires approved scoped work and local-only execution.");
            if (StoryTaskSensitive(task) || new[] { result.Definition, work.Direction, work.Constraints }.Concat(result.Story!.Requirements).Any(DeliverySensitive))
                throw new InvalidDataException("The selected task context may contain credentials. Remove them before execution.");
            if (work.ReviewResponses.Any(answer => DeliverySensitive(answer.Answer!)))
                throw new InvalidDataException("A review answer may contain credentials. Remove them before execution.");
            var selection = storyExecutor.SelectModels(work);
            selection = selection with { Work = selection.Work ?? taskProgress.Work };
            result = result with { ExecutionPlan = selection };
            if (!execute) return result with { Errors = selection.Errors };
            if (selection.Errors.Count > 0) return result with { Errors = selection.Errors };
            if (expectedPlanHash != result.PlanHash || expectedRevision != result.Revision || expectedExecutionHash != selection.Hash)
                throw new InvalidDataException("The task, progress or model selection changed. Refresh before execution.");
            if (!SingleLine(actor, 200)) throw new InvalidDataException("Provide the person starting this task.");
            if (localCandidate is not null && (selection.Implementation is not null || selection.Review?.IsLocal != true))
                throw new InvalidDataException("Retained candidate review accepts a local reviewer and no implementation model.");
            if (localCandidate is null && !allowRemote && (selection.Implementation?.IsLocal != true || selection.Review?.IsLocal != true))
                throw new InvalidDataException("Authorize sending task and repository context to the implementation and review models.");
            var lockPath = Path.Combine(state.Authority.RepositoryPath, ".cis/local/feature-stories", slug, storyId + ".json.lock");
            if (!SafeAbsolutePath(lockPath)) throw new InvalidDataException("The story execution lock uses an unsafe path.");
            Directory.CreateDirectory(Path.GetDirectoryName(lockPath)!);
            using var held = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
            var current = Story(workspacePath, slug, storyId, false);
            bool ScopeStillCurrent()
            {
                if (executionBasis is null) return true;
                var latest = ReadWizard(workspacePath, slug);
                return StoryReadinessFindings(latest, input, storyId, "execution", task).Count == 0
                    && StoryExecutionBasis(latest, input, storyId, task) == executionBasis;
            }
            if (current.PlanHash != expectedPlanHash || current.Revision != expectedRevision
                || !current.TaskProgress.Single(item => item.Id == taskId).CanExecute || !ScopeStillCurrent())
                throw new InvalidDataException("Task progress changed before execution. Refresh and retry.");
            var path = StoryRecordPath(state, storyId);
            var record = ReadStoryRecord(state, storyId)!;
            var scopedContract = executionBasis is null ? null : CisStoryEngineeringContract.Digest(work);
            var requestNote = localCandidate is null ? "Agent execution requested." : "Retained local candidate review requested.";
            record = record with
            {
                Events = record.Events.Append(new StoryTaskEvent(taskId, "InProgress", actor.Trim(), DateTimeOffset.UtcNow.ToString("O"), requestNote)
                {
                    Execution = localCandidate is not null && work.PreviousExecution is { Applied: false } retained
                        ? retained with { Status = "running", Selection = selection, Errors = [] }
                        : new("running", selection, [], [], [], [], false),
                    NeedsVerificationRenewal = taskProgress.NeedsVerificationRenewal,
                    ScopedExecutionBasis = executionBasis, ScopedContractDigest = scopedContract
                }).ToArray()
            };
            SaveStoryExecutionRecord(path, record);
            var runRevision = StoryRevision(record);
            if (executionBasis is not null)
                work = work with { ScopedExecution = new(slug, storyId, taskId, work.PlanHash, runRevision, executionBasis, scopedContract!) };
            bool StillCurrent()
            {
                var read = Story(workspacePath, slug, storyId, false);
                return read.Errors.Count == 0 && read.PlanHash == expectedPlanHash && read.Revision == runRevision
                    && read.PlanState == "Approved" && ScopeStillCurrent();
            }
            CisStoryExecutionResult executed;
            try { executed = storyExecutor.Execute(work, selection, allowRemote, StillCurrent, cancellation, progress); }
            catch (OperationCanceledException) { executed = Interrupted("cancelled", "Task execution cancelled."); }
            catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
            { executed = Interrupted("failed", error.Message); }
            CisStoryExecutionResult Interrupted(string status, string message)
                => localCandidate is not null && work.PreviousExecution is { Applied: false } retained
                    ? retained with { Status = status, Selection = selection, Errors = [message] }
                    : new(status, selection, [], [], [], [message], false);
            var outcomeNote = !executed.Applied ? "Execution outcome: " + executed.Status
                : localCandidate is null ? "Implementation and secondary review finished; reviewed changes applied. Human completion remains pending."
                : "Independent local review accepted the retained candidate; reviewed changes applied. Completion remains pending.";
            record = record with
            {
                Events = record.Events.Append(new StoryTaskEvent(taskId, "InProgress", actor.Trim(), DateTimeOffset.UtcNow.ToString("O"),
                outcomeNote)
                { Execution = executed, NeedsVerificationRenewal = taskProgress.NeedsVerificationRenewal && !executed.Applied, ScopedExecutionBasis = executionBasis }).ToArray()
            };
            SaveStoryExecutionRecord(path, record);
            return Story(workspacePath, slug, storyId, false) with { Errors = executed.Errors };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or ArgumentException)
        { return new("failed", slug, storyId, null, "", "", null, [], [], [error.Message]); }
    }

    IReadOnlyList<string> ICisScopedStoryVerification.Validate(string authorityPath, CisScopedStoryExecution execution,
        CisStoryWorkBinding owner, string targetRepositoryId)
    {
        try
        {
            var state = ReadWizard(authorityPath, execution.Slug);
            if (!SamePath(state.Authority.RepositoryPath, authorityPath))
                return ["Scoped native verification requires the recorded feature authority."];
            var record = ReadStoryRecord(state, execution.StoryId);
            if (record is null || StoryRevision(record) != execution.StoryRevision
                || StoryApprovalHash(record.ScopeHash, record.Plan) != execution.PlanHash)
                return ["The scoped story approval or execution changed. Resume through its current story task."];
            var task = record.Plan.Tasks.SingleOrDefault(item => item.Id == execution.TaskId);
            var running = record.Events.LastOrDefault(item => item.TaskId == execution.TaskId);
            if (task is null || !task.RepositoryIds.Contains(targetRepositoryId, StringComparer.Ordinal)
                || running?.Execution?.Status != "running" || running.ScopedExecutionBasis != execution.ExecutionBasis
                || running.ScopedContractDigest != execution.ContractDigest)
                return ["Scoped native verification must match the running approved task and its exact repository."];

            var input = ReadDeliveryInput(state, false);
            if (StoryScopedRequirementIds(input, execution.StoryId, task) is not { Count: > 0 })
                return ["The running story task no longer has current scoped requirements."];
            var binding = StoryCanonicalBinding(state, input, execution.StoryId, task, record);
            if (binding is null || !binding.ChangeId.Equals(owner.ChangeId, StringComparison.OrdinalIgnoreCase)
                || !binding.WorkOwnerTaskId.Equals(owner.WorkOwnerTaskId, StringComparison.OrdinalIgnoreCase))
                return ["The scoped story's canonical change or task owner no longer matches the running execution."];
            var findings = StoryReadinessFindings(state, input, execution.StoryId, "execution", task);
            if (findings.Count > 0) return findings;
            if (!StoryScopeMatches(record, state, input, execution.StoryId)
                || StoryExecutionBasis(state, input, execution.StoryId, task) != execution.ExecutionBasis)
                return ["The scoped story's approved prerequisites changed. Review the affected work before native verification."];
            var draft = input.Drafts.Single(item => item.Id == execution.StoryId);
            var evaluation = new StoryCompletionEvaluation();
            if (draft.StoryDependencies.Any(id => !StoryOutcomeComplete(state, input, id, evaluation))
                || task.DependsOn.Concat(draft.SharedPrerequisiteTaskIds).Distinct(StringComparer.Ordinal)
                    .Any(id => !StoryTaskDependencyComplete(state, input, execution.StoryId, record, id, evaluation)))
                return ["Complete the current story and task predecessors before scoped native verification."];
            return [];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or ArgumentException)
        { return ["Scoped story authority could not be verified: " + error.Message]; }
    }

    private static void SaveStoryExecutionRecord(string path, StoryPlanRecord record)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temporary, JsonSerializer.Serialize(record, Json)); File.Move(temporary, path, true); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
