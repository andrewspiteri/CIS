using System.CommandLine;
using System.Text.Json;
using Cis.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace Cis.Modules.Testing;

public sealed partial class TestingModule : ICisModule
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    public string Name => "test";
    public string Description => "Inventory test suites, reconcile native results, and prove executed feature traceability.";

    public void RegisterServices(IServiceCollection services)
    {
        services.AddSingleton<ICisTestResultAdapter, JUnitTestResultAdapter>();
        services.AddSingleton<ICisTestResultAdapter, CucumberJUnitTestResultAdapter>();
        services.AddSingleton<ICisTestResultAdapter, VitestJsonResultAdapter>();
        services.AddSingleton<ICisTestResultAdapter, PlaywrightJsonResultAdapter>();
        services.AddSingleton<ICisTestResultAdapter, TrxTestResultAdapter>();
        services.AddSingleton<ICisTestResultAdapter, StrykerJsonResultAdapter>();
        services.AddSingleton<TestingService>();
        services.AddSingleton<MutationRunService>();
        services.AddSingleton<IncrementalTestService>();
    }

    public void RegisterCommands(ICisCommandRegistry commands, IServiceProvider services)
    {
        var service = services.GetRequiredService<TestingService>();
        var root = new Command(Name, Description);
        root.Subcommands.Add(Simple("inventory", "Discover and persist the registered suite inventory.", service.Inventory));
        root.Subcommands.Add(Validate(service));
        root.Subcommands.Add(Reconcile(service));
        root.Subcommands.Add(Trace(service));
        root.Subcommands.Add(Status(service));
        root.Subcommands.Add(Mutation(services));
        root.Subcommands.Add(Incremental(services));
        commands.Add(root);
    }

    private static Command Simple(string name, string description, Func<string, TestingResult> action)
    {
        var command = new Command(name, description); var repository = Repo(); var format = Format();
        command.Options.Add(repository); command.Options.Add(format);
        command.SetAction(parse => Render(action(parse.GetValue(repository)!), parse.GetValue(format)!));
        return command;
    }

    private static Command Validate(TestingService service)
    {
        var command = new Command("validate", "Validate the canonical suite profile and result contracts.");
        var repository = Repo(); var format = Format(); var strict = new Option<bool>("--strict");
        command.Options.Add(repository); command.Options.Add(format); command.Options.Add(strict);
        command.SetAction(parse => Render(service.Validate(parse.GetValue(repository)!, parse.GetValue(strict)), parse.GetValue(format)!));
        return command;
    }

    private static Command Reconcile(TestingService service)
    {
        var command = new Command("reconcile", "Parse one workflow run into typed local test evidence.");
        var repository = Repo(); var format = Format(); var run = Required("--run");
        var suites = new Option<string[]>("--suite")
        {
            Arity = ArgumentArity.OneOrMore,
            AllowMultipleArgumentsPerToken = true,
            Description = "Explicit selected-suite evidence; repeat for each canonical suite. Omitted suites are not assessed."
        };
        command.Options.Add(repository); command.Options.Add(format); command.Options.Add(run);
        command.Options.Add(suites);
        command.SetAction(parse => Render(parse.GetValue(suites) is { Length: > 0 } selected
            ? service.Reconcile(parse.GetValue(repository)!, parse.GetValue(run)!, selected)
            : service.Reconcile(parse.GetValue(repository)!, parse.GetValue(run)!), parse.GetValue(format)!));
        return command;
    }

    private static Command Trace(TestingService service)
    {
        var command = new Command("trace", "Prove generated manual cases executed and passed in a reconciled run.");
        var change = new Argument<string>("change-id"); var repository = Repo(); var format = Format(); var run = Required("--run");
        command.Arguments.Add(change); command.Options.Add(repository); command.Options.Add(format); command.Options.Add(run);
        command.SetAction(parse => Render(service.Trace(parse.GetValue(repository)!, parse.GetValue(change)!, parse.GetValue(run)!), parse.GetValue(format)!));
        return command;
    }

    private static Command Status(TestingService service)
    {
        var command = new Command("status", "Report test traceability for a change using an exact or latest run.");
        var change = new Argument<string>("change-id"); var repository = Repo(); var format = Format(); var run = new Option<string?>("--run");
        command.Arguments.Add(change); command.Options.Add(repository); command.Options.Add(format); command.Options.Add(run);
        command.SetAction(parse => Render(service.Status(parse.GetValue(repository)!, parse.GetValue(change)!, parse.GetValue(run)), parse.GetValue(format)!));
        return command;
    }

    private static Command Mutation(IServiceProvider services)
    {
        var mutation = new Command("mutation", "Run bounded native mutation profiles and assess their unchanged reports.");
        var assess = new Command("assess", "Calculate conservative and native scores for the reported mutants.");
        var repository = Repo(); var format = Format(); var report = Required("--report");
        var threshold = new Option<double>("--break") { Required = true, Description = "Conservative score required, from 0 through 100." };
        assess.Options.Add(repository); assess.Options.Add(format); assess.Options.Add(report); assess.Options.Add(threshold);
        assess.SetAction(parse => AssessMutation(parse.GetValue(repository)!, parse.GetValue(report)!,
            parse.GetValue(threshold), parse.GetValue(format)!));
        mutation.Subcommands.Add(assess);
        var run = new Command("run", "Execute one reusable native mutation profile with time and storage limits.");
        var runRepository = Repo(); var runFormat = Format(); var profile = Required("--profile");
        var kind = new Option<string>("--kind")
        {
            DefaultValueFactory = _ => "diagnostic",
            Description = "canary, diagnostic, or qualification; diagnostic results do not qualify the complete scope."
        };
        run.Options.Add(runRepository); run.Options.Add(runFormat); run.Options.Add(profile); run.Options.Add(kind);
        var work = NativeAssociation(run);
        var maximum = new Option<int>("--max-seconds")
        {
            DefaultValueFactory = _ => 3600,
            Description = "Outer native work ceiling within the existing owner/parent allowance; does not allocate time."
        };
        run.Options.Add(maximum);
        run.SetAction(parse => RunMutation(new(parse.GetValue(runRepository)!, parse.GetValue(profile)!,
            parse.GetValue(kind)!)
        {
            MaximumSeconds = parse.GetValue(maximum),
            Work = new(parse.GetValue(work.Change),
                parse.GetValue(work.Task), parse.GetValue(work.Parent), parse.GetValue(work.Authority), parse.GetValue(work.Actor))
            { RecoveryOfExecutionId = parse.GetValue(work.Recovery) }
        },
            parse.GetValue(runFormat)!, services));
        mutation.Subcommands.Add(run);
        return mutation;
    }

    private static Command Incremental(IServiceProvider services)
    {
        var root = new Command("incremental", "Plan and run graph-guided unit and mutation batches with reusable results.");
        foreach (var operation in new[] { "plan", "run", "status" })
        {
            var command = new Command(operation, operation == "run" ? "Execute bounded pending batches and save each completed result." : "Inspect current and pending batches without executing tests.");
            var repository = Repo(); var format = Format(); var profile = Required("--profile");
            var summary = new Option<bool>("--summary") { Description = "Return a bounded operational summary; omit for complete legacy output." };
            var layer = new Option<string>("--layer") { DefaultValueFactory = _ => "all", Description = "unit, mutation, or all." };
            var batches = new Option<int>("--max-batches") { DefaultValueFactory = _ => 4 };
            var seconds = new Option<int>("--max-seconds") { DefaultValueFactory = _ => 1200 };
            var force = new Option<bool>("--force") { Description = "Rerun current results as well as pending work." };
            var nativeTimeout = new Option<int>("--native-timeout-seconds") { DefaultValueFactory = _ => 0, Description = "Invocation guard override, 1-3600 seconds; zero uses the profile. Does not change native per-mutant timeouts." };
            command.Options.Add(repository); command.Options.Add(format); command.Options.Add(profile);
            command.Options.Add(summary);
            command.Options.Add(layer); command.Options.Add(batches); command.Options.Add(seconds); command.Options.Add(force);
            if (operation == "run") command.Options.Add(nativeTimeout);
            var work = NativeAssociation(command);
            command.SetAction(parse =>
            {
                var output = parse.GetValue(format)!;
                if (output is not ("human" or "agent" or "json")) return 2;
                var reader = services.GetService<ICisGraphSnapshotReader>();
                if (reader is null) return RenderIncremental(new("missing-graph-module", 2) { Diagnostics = ["The installed graph module is required."] }, output, parse.GetValue(summary));
                var service = new IncrementalTestService(reader, services.GetService<ICisNativeWorkController>(), services.GetService<ICisOwnedStorageController>());
                var options = new IncrementalTestOptions(parse.GetValue(repository)!, parse.GetValue(profile)!, parse.GetValue(layer)!,
                    parse.GetValue(batches), parse.GetValue(seconds), parse.GetValue(force))
                {
                    Work = new(parse.GetValue(work.Change), parse.GetValue(work.Task), parse.GetValue(work.Parent), parse.GetValue(work.Authority), parse.GetValue(work.Actor))
                    { RecoveryOfExecutionId = parse.GetValue(work.Recovery) }
                };
                return RenderIncremental(operation == "run" ? WithNativeCancellation(token => service.Run(options, parse.GetValue(nativeTimeout), token)) : service.Plan(options), output, parse.GetValue(summary));
            });
            root.Subcommands.Add(command);
        }
        var revalidate = new Command("revalidate", "Recheck completed caches after a reviewed compatible testing-module update without executing native tests.");
        var revalidateRepository = Repo(); var revalidateFormat = Format(); var revalidateProfile = Required("--profile");
        var revalidateLayer = new Option<string>("--layer") { DefaultValueFactory = _ => "all", Description = "unit or all declared evidence." };
        var previous = new Option<string?>("--previous-testing-assembly")
        { Description = "Optional original producer for proving an unversioned legacy result. Versioned results do not need an obsolete installation." };
        var reason = Required("--reason");
        var legacySession = new Option<bool>("--legacy-session-environment") { Description = "Reconstruct pre-normalization cache identity from the original inherited environment. Requires compatibility review." };
        revalidate.Options.Add(revalidateRepository); revalidate.Options.Add(revalidateFormat); revalidate.Options.Add(revalidateProfile);
        revalidate.Options.Add(previous); revalidate.Options.Add(reason); revalidate.Options.Add(revalidateLayer);
        revalidate.Options.Add(legacySession);
        var revalidateWork = NativeAssociation(revalidate);
        revalidate.SetAction(parse =>
        {
            var output = parse.GetValue(revalidateFormat)!;
            if (output is not ("human" or "agent" or "json")) return 2;
            var reader = services.GetService<ICisGraphSnapshotReader>();
            if (reader is null) return RenderIncremental(new("missing-graph-module", 2), output);
            return RenderIncremental(new IncrementalTestService(reader, services.GetService<ICisNativeWorkController>(),
                services.GetService<ICisOwnedStorageController>()).Revalidate(new(parse.GetValue(revalidateRepository)!, parse.GetValue(revalidateProfile)!, parse.GetValue(revalidateLayer)!)
                {
                    Work = new(parse.GetValue(revalidateWork.Change), parse.GetValue(revalidateWork.Task), parse.GetValue(revalidateWork.Parent),
                        parse.GetValue(revalidateWork.Authority), parse.GetValue(revalidateWork.Actor))
                    { RecoveryOfExecutionId = parse.GetValue(revalidateWork.Recovery) }
                },
                parse.GetValue(previous) ?? "", parse.GetValue(reason)!, parse.GetValue(legacySession)), output);
        });
        root.Subcommands.Add(revalidate);
        var refine = new Command("refine", "Verify completed native timeout reruns and save a separate source-bound attestation without executing tests.");
        var refineRepository = Repo(); var refineFormat = Format(); var refineProfile = Required("--profile");
        var rerunProfile = Required("--rerun-profile"); var refinementReason = Required("--reason");
        refine.Options.Add(refineRepository); refine.Options.Add(refineFormat); refine.Options.Add(refineProfile);
        refine.Options.Add(rerunProfile); refine.Options.Add(refinementReason);
        var refineWork = NativeAssociation(refine);
        refine.SetAction(parse =>
        {
            var output = parse.GetValue(refineFormat)!;
            if (output is not ("human" or "agent" or "json")) return 2;
            var reader = services.GetService<ICisGraphSnapshotReader>();
            if (reader is null) return RenderRefinement(new("missing-graph-module", 2), output);
            return RenderRefinement(new IncrementalTestService(reader, services.GetService<ICisNativeWorkController>(),
                services.GetService<ICisOwnedStorageController>()).Refine(new(parse.GetValue(refineRepository)!,
                parse.GetValue(refineProfile)!, parse.GetValue(rerunProfile)!, parse.GetValue(refinementReason)!)
                {
                    Work = new(parse.GetValue(refineWork.Change), parse.GetValue(refineWork.Task), parse.GetValue(refineWork.Parent),
                        parse.GetValue(refineWork.Authority), parse.GetValue(refineWork.Actor))
                    { RecoveryOfExecutionId = parse.GetValue(refineWork.Recovery) }
                }), output);
        });
        root.Subcommands.Add(refine);
        var verify = new Command("verify", "Verify current saved unit and mutation evidence without executing or changing the cache.");
        var verifyRepository = Repo(); var verifyFormat = Format(); var verifyProfile = Required("--profile");
        var verifySummary = new Option<bool>("--summary") { Description = "Return a bounded current-evidence summary instead of the complete receipt." };
        var verifyLayer = new Option<string>("--layer") { DefaultValueFactory = _ => "all", Description = "unit or all declared evidence." };
        var refinementProfiles = new Option<string[]>("--refinement-profile")
        {
            Description = "Explicit native timeout rerun profiles to reverify. May be repeated; saved sidecar claims are not trusted.",
        };
        verify.Options.Add(verifyRepository); verify.Options.Add(verifyFormat); verify.Options.Add(verifyProfile); verify.Options.Add(refinementProfiles); verify.Options.Add(verifyLayer);
        verify.Options.Add(verifySummary);
        verify.SetAction(parse =>
        {
            var output = parse.GetValue(verifyFormat)!;
            if (output is not ("human" or "agent" or "json")) return 2;
            var reader = services.GetService<ICisGraphSnapshotReader>();
            if (reader is null) return RenderEvidence(new("missing-graph-module", 2), output, parse.GetValue(verifySummary));
            return RenderEvidence(new IncrementalTestService(reader, services.GetService<ICisNativeWorkController>(),
                services.GetService<ICisOwnedStorageController>()).Verify(new(parse.GetValue(verifyRepository)!,
                parse.GetValue(verifyProfile)!, parse.GetValue(refinementProfiles))
                { Layer = parse.GetValue(verifyLayer)! }), output, parse.GetValue(verifySummary));
        });
        root.Subcommands.Add(verify);
        root.Subcommands.Add(SourceVariant(services));
        return root;
    }

    private static int RenderEvidence(IncrementalEvidenceResult result, string format, bool summary = false)
    {
        if (summary) return RenderIncrementalSummary(result);
        if (format == "json") Console.WriteLine(JsonSerializer.Serialize(result, JsonOptions));
        else if (format == "agent")
        {
            Console.WriteLine($"status={result.Status};exitCode={result.ExitCode};qualified=false;scopeComplete={result.ScopeComplete.ToString().ToLowerInvariant()};sources={result.Batches.Count};credits={result.Credits.Count}");
            Console.WriteLine(FormattableString.Invariant($"rawKilled={result.Raw?.Killed};rawScore={result.Raw?.Score};effectiveKilled={result.Effective?.Killed};effectiveScore={result.Effective?.Score};denominator={result.Raw?.Denominator}"));
            foreach (var diagnostic in result.Diagnostics) Console.WriteLine($"diagnostic={diagnostic.Replace(';', ',')}");
        }
        else
        {
            Console.WriteLine($"Saved evidence: {result.Status}; {result.Batches.Count} current source batches, {result.Credits.Count} verified native timeout kills.");
            if (result.Raw is { } raw && result.Effective is { } effective)
                Console.WriteLine(FormattableString.Invariant($"Raw score: {raw.Score:F6}% ({raw.Killed}/{raw.Denominator}); effective score: {effective.Score:F6}% ({effective.Killed}/{effective.Denominator})."));
            foreach (var diagnostic in result.Diagnostics) Console.WriteLine(diagnostic);
        }
        if (format != "json")
            foreach (var pair in result.ReuseReasons)
                RenderReuseReasons(pair.Key, "evidence", pair.Value, format == "agent");
        return result.ExitCode;
    }

    private static int RenderRefinement(IncrementalRefinementResult result, string format)
    {
        if (format == "json") Console.WriteLine(JsonSerializer.Serialize(result, JsonOptions));
        else if (format == "agent")
        {
            Console.WriteLine($"status={result.Status};exitCode={result.ExitCode};qualified=false;requiresBaseline={result.RequiresBaseline.ToString().ToLowerInvariant()};credits={result.Credits.Count};sidecar={result.SidecarPath}");
            RenderNativeWork(result.WorkCoverage, result.WorkReference, result.WorkControl);
            Console.WriteLine(FormattableString.Invariant($"rawKilled={result.Raw?.Killed};rawTimedOut={result.Raw?.TimedOut};rawScore={result.Raw?.Score};effectiveKilled={result.Effective?.Killed};effectiveTimedOut={result.Effective?.TimedOut};effectiveScore={result.Effective?.Score};denominator={result.Raw?.Denominator}"));
            foreach (var diagnostic in result.Diagnostics) Console.WriteLine($"diagnostic={diagnostic.Replace(';', ',')}");
        }
        else
        {
            Console.WriteLine($"Native rerun verification: {result.Status}; {result.Credits.Count} verified timeout kills.");
            Console.WriteLine($"Work accounting: {result.WorkCoverage}; owner {result.WorkReference?.ChangeId}/{result.WorkReference?.OwnerTaskId}.");
            if (result.Raw is { } raw && result.Effective is { } effective)
                Console.WriteLine(FormattableString.Invariant($"Raw score: {raw.Score:F6}% ({raw.Killed}/{raw.Denominator}); effective score: {effective.Score:F6}% ({effective.Killed}/{effective.Denominator})."));
            foreach (var diagnostic in result.Diagnostics) Console.WriteLine(diagnostic);
            if (result.SidecarPath is not null) Console.WriteLine("Attestation: " + result.SidecarPath);
        }
        return result.ExitCode;
    }

    private static int RenderIncremental(IncrementalTestResult result, string format, bool summary = false)
    {
        if (summary) return RenderIncrementalSummary(result);
        if (format == "json") Console.WriteLine(JsonSerializer.Serialize(result, JsonOptions));
        else if (format == "agent")
        {
            Console.WriteLine($"status={result.Status};exitCode={result.ExitCode};profile={result.ProfileId};layer={result.Layer};scopeComplete={result.ScopeComplete.ToString().ToLowerInvariant()};qualified=false");
            RenderNativeWork(result.WorkCoverage, result.WorkReference, result.WorkControl);
            RenderPilot(result.Pilot, agent: true);
            Console.WriteLine($"executedUnitBatches={result.ExecutedUnitBatches};executedMutationBatches={result.ExecutedMutationBatches};reusedUnitBatches={result.ReusedUnitBatches};reusedMutationBatches={result.ReusedMutationBatches};pendingUnitBatches={result.PendingUnitBatches};pendingMutationBatches={result.PendingMutationBatches}");
            Console.WriteLine(FormattableString.Invariant($"knownScore={result.KnownScore};completeScopeScore={result.CompleteScopeScore};killed={result.Killed};knownDenominator={result.KnownDenominator};durationMilliseconds={result.DurationMilliseconds};retainedBytes={result.RetainedBytes}"));
            foreach (var batch in result.Batches) Console.WriteLine($"source={batch.SourceFile};selection={batch.Selection};unitCurrent={batch.UnitCurrent.ToString().ToLowerInvariant()};mutationCurrent={batch.MutationCurrent.ToString().ToLowerInvariant()}");
            foreach (var diagnostic in result.Diagnostics) Console.WriteLine($"diagnostic={diagnostic.Replace(';', ',')}");
        }
        else
        {
            Console.WriteLine($"Incremental {result.Layer}: {result.Status}; {result.PendingUnitBatches} unit batches and {result.PendingMutationBatches} mutation batches pending.");
            Console.WriteLine($"Work accounting: {result.WorkCoverage}; owner {result.WorkReference?.ChangeId}/{result.WorkReference?.OwnerTaskId}.");
            RenderNativeCapacity(result.WorkControl, agent: false);
            RenderPilot(result.Pilot, agent: false);
            Console.WriteLine($"Executed: {result.ExecutedUnitBatches} unit, {result.ExecutedMutationBatches} mutation. Reused: {result.ReusedUnitBatches} unit, {result.ReusedMutationBatches} mutation.");
            if (result.CompleteScopeScore is { } score) Console.WriteLine(FormattableString.Invariant($"Current declared-scope mutation score: {score:F6}% ({result.Killed}/{result.KnownDenominator})."));
            else if (result.KnownScore is { } known) Console.WriteLine(FormattableString.Invariant($"Completed batches only: {known:F6}% ({result.Killed}/{result.KnownDenominator}); full scope remains incomplete."));
            foreach (var diagnostic in result.Diagnostics) Console.WriteLine(diagnostic);
            Console.WriteLine("Development feedback only; release qualification remains separate.");
        }
        if (format != "json")
            foreach (var batch in result.Batches)
            {
                RenderReuseReasons(batch.SourceFile, "unit", batch.UnitReasons, format == "agent");
                if (result.Layer != "unit") RenderReuseReasons(batch.SourceFile, "mutation", batch.MutationReasons, format == "agent");
            }
        return result.ExitCode;
    }

    private static void RenderReuseReasons(string source, string layer, IEnumerable<IncrementalReuseReason> reasons, bool agent)
    {
        static string SafeReason(string text) => text.Replace(';', ',').Replace('\r', ' ').Replace('\n', ' ');
        foreach (var reason in reasons)
            Console.WriteLine(agent
                ? $"reuseReason={SafeReason(reason.Category)};source={SafeReason(source)};layer={layer};input={SafeReason(reason.Input)};change={SafeReason(reason.Change)}"
                : $"{source} ({layer}): {reason.Category}; {reason.Input}: {reason.Change}.");
    }

    private static int RunMutation(MutationRunOptions options, string format, IServiceProvider services)
    {
        if (format is not ("json" or "agent" or "human"))
        {
            Console.Error.WriteLine("Unsupported format. Use human, json, or agent.");
            return 2;
        }
        var result = WithNativeCancellation(token => new MutationRunService(services.GetService<ICisNativeWorkController>(),
            services.GetService<ICisOwnedStorageController>(), services.GetService<ICisNativeArtifactRetention>()).Run(options, token));
        if (format == "json") Console.WriteLine(JsonSerializer.Serialize(result, JsonOptions));
        else if (format == "agent")
        {
            Console.WriteLine($"status={result.Status};exitCode={result.ExitCode};profile={result.ProfileId ?? "none"};runId={result.RunId ?? "none"};kind={result.Kind};partial={result.Partial.ToString().ToLowerInvariant()};qualified={result.Qualified.ToString().ToLowerInvariant()}");
            RenderNativeWork(result.WorkCoverage, result.WorkReference, result.WorkControl);
            RenderPilot(result.Pilot, agent: true);
            if (result.Assessment?.Mutation is { } mutation)
                Console.WriteLine(FormattableString.Invariant($"validEvidence={mutation.ValidEvidence.ToString().ToLowerInvariant()};thresholdMet={(mutation.ThresholdMet is { } threshold ? threshold.ToString().ToLowerInvariant() : "unknown")};qualified={result.Qualified.ToString().ToLowerInvariant()};conservativeScore={mutation.Score};nativeScore={mutation.NativeScore};killed={mutation.Killed};denominator={mutation.Denominator};report={result.ReportPath}"));
            foreach (var diagnostic in result.Diagnostics) Console.WriteLine($"diagnostic={diagnostic.Replace(';', ',')}");
        }
        else
        {
            Console.WriteLine($"Mutation {result.Kind}: {result.Status} ({result.ProfileId ?? "invalid profile"}).");
            Console.WriteLine($"Work accounting: {result.WorkCoverage}; owner {result.WorkReference?.ChangeId}/{result.WorkReference?.OwnerTaskId}.");
            RenderNativeCapacity(result.WorkControl, agent: false);
            RenderPilot(result.Pilot, agent: false);
            if (result.Assessment?.Mutation is { } mutation)
            {
                Console.WriteLine($"Native evidence valid: {mutation.ValidEvidence.ToString().ToLowerInvariant()}; threshold met: {(mutation.ThresholdMet is { } threshold ? threshold.ToString().ToLowerInvariant() : "unknown")}; qualified: {result.Qualified.ToString().ToLowerInvariant()}.");
                Console.WriteLine(FormattableString.Invariant($"Conservative score: {mutation.Score:F6}% ({mutation.Killed}/{mutation.Denominator}); native score: {mutation.NativeScore:F6}%."));
            }
            if (result.SummaryPath is { } summary) Console.WriteLine($"Run summary: {summary}");
            foreach (var diagnostic in result.Diagnostics) Console.WriteLine(diagnostic);
            Console.WriteLine("Qualification applies to the declared profile scope; project release requirements remain separate.");
        }
        return result.ExitCode;
    }

    private static (Option<string?> Change, Option<string?> Task, Option<string?> Parent, Option<string?> Authority, Option<string?> Actor, Option<string?> Recovery)
        NativeAssociation(Command command)
    {
        var change = new Option<string?>("--change") { Description = "Existing approved containing change; no new allocation." };
        var task = new Option<string?>("--task") { Description = "Existing canonical accounting task/owner." };
        var parent = new Option<string?>("--parent-execution") { Description = "Existing live governed parent, also inherited from verified CIS context." };
        var authority = new Option<string?>("--authority") { Description = "Owning authority repository for a linked owned target." };
        var actor = new Option<string?>("--actor") { Description = "Already authorized controller identity." };
        var recovery = new Option<string?>("--recovery-of") { Description = "Only restore one retained native execution using its unchanged pinned recipe; never broadens test execution." };
        command.Options.Add(change); command.Options.Add(task); command.Options.Add(parent); command.Options.Add(authority); command.Options.Add(actor);
        command.Options.Add(recovery);
        return (change, task, parent, authority, actor, recovery);
    }

    private static T WithNativeCancellation<T>(Func<CancellationToken, T> action)
    {
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, item) => { item.Cancel = true; cancellation.Cancel(); };
        Console.CancelKeyPress += handler;
        try { return action(cancellation.Token); }
        finally { Console.CancelKeyPress -= handler; }
    }

    private static void RenderNativeWork(string coverage, CisAgentWorkReference? reference, CisAgentWorkResult? control)
    {
        Console.WriteLine($"workCoverage={coverage.Replace(';', ',').Replace('\r', ' ').Replace('\n', ' ')};change={reference?.ChangeId};task={reference?.TaskId};owner={reference?.OwnerTaskId};execution={reference?.ExecutionId};logicalAttempt={reference?.LogicalAttemptId};parentExecution={reference?.ParentExecutionId}");
        RenderNativeCapacity(control, agent: true);
    }

    private static void RenderNativeCapacity(CisAgentWorkResult? control, bool agent)
    {
        static string Number(long? value) => value?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown";
        var work = control?.Work;
        var task = work?.Task;
        if (agent)
            Console.WriteLine($"consumedMilliseconds={Number(task?.ConsumedMilliseconds)};reservedMilliseconds={Number(task?.ReservedMilliseconds)};remainingMilliseconds={Number(task?.RemainingMilliseconds)};restorationMilliseconds={Number(task?.RestorationMilliseconds)};usedAttempts={Number(task?.UsedAttempts)};remainingAttempts={Number(task?.RemainingAttempts)};changeConsumedMilliseconds={Number(work?.Change.ConsumedMilliseconds)};changeReservedMilliseconds={Number(work?.Change.ReservedMilliseconds)};changeRemainingMilliseconds={Number(work?.Change.RemainingMilliseconds)};changeRestorationMilliseconds={Number(work?.Change.RestorationMilliseconds)};changeUsedAttempts={Number(work?.Change.UsedAttempts)};changeRemainingAttempts={Number(work?.Change.RemainingAttempts)};nextAction={work?.NextAction.Replace(';', ',').Replace('\r', ' ').Replace('\n', ' ') ?? "unknown"}");
        else if (work is null)
            Console.WriteLine("Work capacity: unknown; no governed allowance observation.");
        else
        {
            Console.WriteLine($"Task work milliseconds: consumed {Number(task?.ConsumedMilliseconds)}, reserved {Number(task?.ReservedMilliseconds)}, remaining {Number(task?.RemainingMilliseconds)}, restoration {Number(task?.RestorationMilliseconds)}; attempts used {Number(task?.UsedAttempts)}, remaining {Number(task?.RemainingAttempts)}.");
            Console.WriteLine($"Change work milliseconds: consumed {Number(work.Change.ConsumedMilliseconds)}, reserved {Number(work.Change.ReservedMilliseconds)}, remaining {Number(work.Change.RemainingMilliseconds)}, restoration {Number(work.Change.RestorationMilliseconds)}; attempts used {Number(work.Change.UsedAttempts)}, remaining {Number(work.Change.RemainingAttempts)}.");
            Console.WriteLine("Work next action: " + work.NextAction);
        }
    }

    private static void RenderPilot(NativeCorrectnessPilotResult? pilot, bool agent)
    {
        if (pilot is null) return;
        static string Value(string? value) => (value ?? "none").Replace(';', ',').Replace('\r', ' ').Replace('\n', ' ');
        if (agent)
        {
            Console.WriteLine($"pilotStatus={Value(pilot.Status)};pilotReady={pilot.Ready.ToString().ToLowerInvariant()};controllerAssessed={pilot.ControllerAssessed.ToString().ToLowerInvariant()};pilotRestored={pilot.Restored.ToString().ToLowerInvariant()};pilotRecoveryRequired={pilot.RecoveryRequired.ToString().ToLowerInvariant()};pilotEvidenceReference={Value(pilot.EvidenceReference)};pilotNativeCandidate={pilot.NativeReady?.ToString().ToLowerInvariant() ?? "unknown"}");
            Console.WriteLine($"pilotNextAction={Value(pilot.NextAction)}");
        }
        else
        {
            Console.WriteLine($"Representative pilot: {pilot.Status}; controls ready: {pilot.Ready.ToString().ToLowerInvariant()}; controller assessed: {pilot.ControllerAssessed.ToString().ToLowerInvariant()}.");
            Console.WriteLine($"Native controls/restored-health candidate: {pilot.NativeReady?.ToString().ToLowerInvariant() ?? "unknown"}; readiness also requires its original work and storage settlement.");
            Console.WriteLine($"Pilot baseline restored: {pilot.Restored.ToString().ToLowerInvariant()}; recovery required: {pilot.RecoveryRequired.ToString().ToLowerInvariant()}.");
            if (pilot.EvidenceReference is { } reference) Console.WriteLine("Pilot evidence: " + reference);
            Console.WriteLine("Pilot next action: " + pilot.NextAction);
        }
    }

    private static int AssessMutation(string repository, string report, double threshold, string format)
    {
        if (format is not ("json" or "agent" or "human"))
        {
            Console.Error.WriteLine("Unsupported format. Use human, json, or agent.");
            return 2;
        }
        var suite = new TestSuiteProfile("mutation-assessment", "report", "mutation", "stryker", "assess", ".",
            "stryker-json", report, "-", "-", "-", "always", "local", "read-only");
        TestSuiteExecution result;
        try
        {
            repository = Path.GetFullPath(repository);
            var path = Path.GetFullPath(report, repository);
            result = new StrykerJsonResultAdapter().Read(new(repository, suite, path, null, null, threshold));
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException
            or ArgumentException or NotSupportedException)
        {
            result = new(suite.Id, suite.Layer, suite.Framework, "invalid-evidence", TestFailureKind.InvalidEvidence,
                0, 0, 0, 0, 0, [], null, null, [], [$"Mutation report could not be assessed: {error.Message}"]);
        }
        if (format == "json") Console.WriteLine(JsonSerializer.Serialize(result, JsonOptions));
        else if (format == "agent")
        {
            Console.WriteLine(FormattableString.Invariant($"status={result.Status};qualified={result.Mutation?.Qualified.ToString().ToLowerInvariant() ?? "false"};conservativeScore={result.Mutation?.Score};nativeScore={result.Mutation?.NativeScore};denominator={result.Mutation?.Denominator};reportSha256={result.Mutation?.ReportSha256 ?? "none"}"));
            foreach (var diagnostic in result.Diagnostics) Console.WriteLine($"diagnostic={diagnostic.Replace(';', ',')}");
            Console.WriteLine("scope=reported-mutants;sourceFreshnessCertified=false;completeScopeCertified=false;releaseReadinessCertified=false");
        }
        else
        {
            Console.WriteLine($"Mutation assessment: {result.Status}.");
            if (result.Mutation is { } summary)
                Console.WriteLine(FormattableString.Invariant($"Conservative score: {summary.Score:F6}% ({summary.Killed}/{summary.Denominator}); native score: {summary.NativeScore:F6}%."));
            foreach (var diagnostic in result.Diagnostics) Console.WriteLine(diagnostic);
            Console.WriteLine("This assesses the report only; it does not certify source freshness, full scope, or release readiness.");
        }
        return result.Mutation?.Qualified == true ? 0 : 4;
    }

    private static int Render(TestingResult result, string format)
    {
        if (format == "json") Console.WriteLine(JsonSerializer.Serialize(result, JsonOptions));
        else if (format == "agent")
        {
            Console.WriteLine($"status={result.Status};exitCode={result.ExitCode};runId={result.RunId ?? "none"};suites={result.Suites.Count};trace={result.Trace.Count};applied={result.Applied.ToString().ToLowerInvariant()}");
            foreach (var suite in result.Manifest?.Suites ?? []) Console.WriteLine($"suite={suite.SuiteId};layer={suite.Layer};status={suite.Status};total={suite.Total};passed={suite.Passed};failed={suite.Failed};skipped={suite.Skipped};failureKind={suite.FailureKind}");
            foreach (var trace in result.Trace) Console.WriteLine($"case={trace.Id};status={trace.Status};suites={string.Join(',', trace.Suites)}");
            foreach (var diagnostic in result.Diagnostics) Console.WriteLine($"diagnostic={diagnostic.Replace(';', ',')}");
        }
        else if (format == "human")
        {
            Console.WriteLine($"Testing: {result.Status}; run={result.RunId ?? "none"}; suites={result.Suites.Count}");
            foreach (var suite in result.Manifest?.Suites ?? []) Console.WriteLine($"- {suite.SuiteId} [{suite.Layer}]: {suite.Status} ({suite.Passed}/{suite.Total} passed)");
            foreach (var trace in result.Trace) Console.WriteLine($"- {trace.Id}: {trace.Status}");
            foreach (var diagnostic in result.Diagnostics) Console.WriteLine(diagnostic);
        }
        else return 2;
        return result.ExitCode;
    }

    private static Option<string> Required(string name) => new(name) { Required = true };
    private static Option<string> Repo() => new("--repo") { DefaultValueFactory = _ => Directory.GetCurrentDirectory() };
    private static Option<string> Format() => new("--format") { DefaultValueFactory = _ => "human" };
}
