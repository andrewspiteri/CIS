using System.CommandLine;
using Cis.Abstractions;

namespace Cis.Modules.Docs;

public sealed partial class DocsModule
{
    private static Command CreateRefreshCommand(DocumentationMaintenanceService service)
    {
        var command = new Command("refresh", "Preview, apply, or read-only check documentation maintenance.");
        var repository = new Option<string>("--repo") { Description = "Select a repository. Defaults to the current directory." };
        var workspace = new Option<string>("--workspace") { Description = "Select a workspace and its owned repositories." };
        var revision = new Option<string>("--base") { Description = "Compare a Git commit with this repository's effective working tree." };
        var change = new Option<string>("--change") { Description = "Use an existing change's declared scope and evidence." };
        var participant = new Option<string>("--participant") { Description = "Select one owned participant retained by the workspace change." };
        var resolutions = new Option<string>("--resolutions") { Description = "Read version-1 JSON decisions for the selected change in preview or apply mode." };
        var hash = new Option<string>("--plan-hash") { Description = "Exact hash reported by preview. Requires --yes." };
        var yes = new Option<bool>("--yes") { Description = "Apply the previously previewed plan." };
        var check = new Option<bool>("--check") { Description = "Check readiness without writing files." };
        var dryRun = new Option<bool>("--dry-run") { Description = "Preview changes without writing files. This is the default mode." };
        var format = CreateFormatOption();

        foreach (var option in new Option[] { repository, workspace, revision, change, participant, resolutions, hash, yes, check, dryRun, format })
            command.Options.Add(option);
        command.SetAction(parsed =>
        {
            var outputFormat = GetFormat(parsed, format);
            if (outputFormat is null) return 2;
            var repo = parsed.GetValue(repository);
            var ws = parsed.GetValue(workspace);
            var basis = parsed.GetValue(revision);
            var changeId = parsed.GetValue(change);
            var participantId = parsed.GetValue(participant);
            var resolutionInput = parsed.GetValue(resolutions);
            var expectedHash = parsed.GetValue(hash);
            var apply = parsed.GetValue(yes);
            var verify = parsed.GetValue(check);
            var preview = parsed.GetValue(dryRun);

            if ((repo is not null || basis is not null) && ws is not null)
                return InvalidRefresh("Use --workspace without --repo or --base.");
            if (participantId is not null && (string.IsNullOrWhiteSpace(ws) || string.IsNullOrWhiteSpace(changeId)))
                return InvalidRefresh("--participant requires --workspace and --change.");
            if (verify && (apply || preview || expectedHash is not null) || preview && (apply || expectedHash is not null))
                return InvalidRefresh("Select one mode: --check, --dry-run, or --yes with --plan-hash.");
            if (apply != (expectedHash is not null))
                return InvalidRefresh("--yes and --plan-hash must be supplied together.");
            if (resolutionInput is not null && (verify || changeId is null))
                return InvalidRefresh("--resolutions requires --change and preview or apply mode.");

            var mode = verify ? "check" : apply ? "apply" : "preview";
            var report = service.Run(new(ws ?? repo ?? Directory.GetCurrentDirectory(), ws is not null, mode,
                basis, changeId, expectedHash, resolutionInput, RepositoryIds: participantId is null ? null : [participantId],
                StoryOutputs: participantId is null ? null : [], ParticipantOnly: participantId is not null));
            RenderRefresh(report, outputFormat);
            return report.ExitCode;
        });
        return command;
    }

    private static int InvalidRefresh(string message)
    {
        Console.Error.WriteLine(message);
        return 2;
    }

    private static void RenderRefresh(CisDocumentationMaintenanceReport report, string format)
    {
        if (format == "json")
        {
            RenderJson(report);
            return;
        }

        if (format == "agent")
        {
            Console.WriteLine($"status={report.Operation};mode={report.Mode};exitCode={report.ExitCode};scope={report.Scope};"
                + $"comprehensive={report.Comprehensive.ToString().ToLowerInvariant()};"
                + $"documentationReady={report.DocumentationReady.ToString().ToLowerInvariant()};planHash={report.PlanHash}");
        }
        else
        {
            Console.WriteLine($"Documentation maintenance {report.Operation} for {report.Scope} ({(report.Comprehensive ? "comprehensive" : "scoped")}).");
            Console.WriteLine(report.DocumentationReady ? "Required documentation is ready." : "Required documentation readiness is incomplete.");
            if (report.PlanHash is not null) Console.WriteLine($"Plan hash {report.PlanHash}");
        }

        foreach (var basis in report.SelectedGitBases)
            Console.WriteLine(format == "agent" ? $"base={basis.Value};repository={basis.Key}" : $"Git base for {basis.Key} is {basis.Value}.");

        foreach (var item in report.Obligations)
        {
            if (format == "agent")
                Console.WriteLine($"obligation={item.Id};repository={item.RepositoryId};artifact={item.Artifact};applicability={item.Applicability};"
                    + $"coverage={item.Coverage};currency={item.Currency};lifecycle={item.Lifecycle};facts={item.Facts};sources={item.Sources.Count};"
                    + $"semanticDigest={item.SemanticDigest};sourceDigest={item.SourceDigest};examined={item.ExaminedSources};reused={item.ReusedSources}");
            else
                Console.WriteLine($"{item.RepositoryId}/{item.Id}  {item.Applicability}, {item.Coverage} coverage, {item.Currency}, "
                    + $"{item.Facts} facts from {item.Sources.Count} sources.");
        }
        foreach (var file in report.PlannedFiles)
            Console.WriteLine(format == "agent" ? $"planned={file.Action};repository={file.RepositoryId};path={file.Path}" : $"Plan {file.Action} {file.Path}");
        foreach (var file in report.AppliedFiles)
            Console.WriteLine(format == "agent" ? $"applied={file.Action};repository={file.RepositoryId};path={file.Path}" : $"Applied {file.Action} {file.Path}");
        const int diagnosticDisplayLimit = 50;
        foreach (var diagnostic in report.Diagnostics.OrderByDescending(item => item.Blocking).Take(diagnosticDisplayLimit))
            Console.WriteLine(format == "agent"
                ? $"diagnostic={diagnostic.Code};blocking={diagnostic.Blocking};repository={diagnostic.RepositoryId};artifact={diagnostic.Artifact};message={diagnostic.Message};action={diagnostic.Remediation}"
                : $"{diagnostic.Code} {(diagnostic.Blocking ? "Required" : "Advisory")} {diagnostic.Artifact}. {diagnostic.Message} {diagnostic.Remediation}");
        if (report.Diagnostics.Count > diagnosticDisplayLimit)
            Console.WriteLine(format == "agent"
                ? $"diagnosticsDisplayed={diagnosticDisplayLimit};diagnosticsTotal={report.Diagnostics.Count};completeFormat=json"
                : $"Showing {diagnosticDisplayLimit} of {report.Diagnostics.Count} diagnostics. Use --format json for the complete report.");
    }
}
