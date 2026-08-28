using System.CommandLine;
using System.Text.Json;
using Cis.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace Cis.Modules.Agent;

public sealed class AgentModule : ICisModule
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    public string Name => "agent";
    public string Description => "Prepare and execute bounded provider-neutral agent tasks and reconcile structured results without granting lifecycle authority.";

    public void RegisterServices(IServiceCollection services)
    {
        services.AddSingleton(serviceProvider => new AgentService(
            serviceProvider.GetRequiredService<ICisRepositoryContextResolver>(),
            serviceProvider.GetServices<ICisAgentProvider>(),
            serviceProvider.GetService<ICisWorkspaceRegistry>()));
        services.AddSingleton<AgentEvidenceService>();
        services.AddSingleton<ICisRepositoryDoctorCheck, AgentProviderDoctorCheck>();
    }

    public void RegisterCommands(ICisCommandRegistry commands, IServiceProvider services)
    {
        var service = services.GetRequiredService<AgentService>();
        var root = new Command(Name, Description);
        root.Subcommands.Add(Simple("providers", "List discovered envelope and direct-execution providers.", service.Providers));
        root.Subcommands.Add(ProviderCommands(service));
        root.Subcommands.Add(Prepare(service));
        root.Subcommands.Add(Run(service));
        root.Subcommands.Add(Runs(service));
        root.Subcommands.Add(Show(service));
        root.Subcommands.Add(Cancel(service));
        root.Subcommands.Add(Recover(service));
        root.Subcommands.Add(Resume(service));
        root.Subcommands.Add(Import(service));
        root.Subcommands.Add(Simple("status", "Report envelopes, runs, and imported results.", service.Status));
        root.Subcommands.Add(Evidence(services.GetRequiredService<AgentEvidenceService>()));
        commands.Add(root);
    }

    private static Command ProviderCommands(AgentService service)
    {
        var provider = new Command("provider", "Inspect one agent provider.");
        var diagnose = new Command("diagnose", "Diagnose executable, version, authentication, transport, and capability availability.");
        var id = new Argument<string>("provider"); var repo = Repo(); var format = Format();
        diagnose.Arguments.Add(id); diagnose.Options.Add(repo); diagnose.Options.Add(format);
        diagnose.SetAction(result => Render(service.Diagnose(result.GetValue(repo)!, result.GetValue(id)!), result.GetValue(format)!));
        provider.Subcommands.Add(diagnose); return provider;
    }

    private static Command Prepare(AgentService service)
    {
        var command = new Command("prepare", "Prepare or refresh a digest-bound task envelope.");
        var change = new Argument<string>("change-id"); var task = new Argument<string>("task-id");
        var provider = new Option<string>("--provider") { DefaultValueFactory = _ => "portable" };
        var repo = Repo(); var format = Format(); command.Arguments.Add(change); command.Arguments.Add(task);
        command.Options.Add(provider); command.Options.Add(repo); command.Options.Add(format);
        command.SetAction(result => Render(service.Prepare(result.GetValue(repo)!, result.GetValue(change)!,
            result.GetValue(task)!, result.GetValue(provider)!), result.GetValue(format)!)); return command;
    }

    private static Command Run(AgentService service)
    {
        var command = new Command("run", "Run an eligible task through a discovered provider in the foreground.");
        var change = new Argument<string>("change-id"); var task = new Argument<string>("task-id");
        var provider = new Option<string>("--provider") { Required = true };
        var mode = new Option<string>("--mode") { Required = true };
        var permission = new Option<string>("--permission") { Required = true };
        var target = new Option<string?>("--target"); var transport = new Option<string?>("--transport");
        var timeout = new Option<int>("--timeout-seconds") { DefaultValueFactory = _ => 3_600 };
        var approve = new Option<bool>("--approve-requests") { Description = "Pre-authorize supported provider requests that remain inside the declared permission ceiling." };
        var actor = new Option<string>("--actor") { Required = true }; var repo = Repo(); var format = Format();
        command.Arguments.Add(change); command.Arguments.Add(task);
        foreach (var option in new Option[] { provider, mode, permission, target, transport, timeout, approve, actor, repo, format }) command.Options.Add(option);
        command.SetAction(result =>
        {
            var outputFormat = result.GetValue(format)!;
            return Render(ExecuteForeground((cancellationToken, progress) => service.Run(
                result.GetValue(repo)!, result.GetValue(change)!, result.GetValue(task)!, result.GetValue(provider)!,
                result.GetValue(mode)!, result.GetValue(permission)!, result.GetValue(target), result.GetValue(transport),
                result.GetValue(timeout), result.GetValue(approve), result.GetValue(actor)!, cancellationToken, progress), outputFormat), outputFormat);
        });
        return command;
    }

    private static Command Runs(AgentService service)
    {
        var command = new Command("runs", "List durable local agent runs.");
        var change = new Option<string?>("--change"); var task = new Option<string?>("--task"); var status = new Option<string?>("--status");
        var repo = Repo(); var format = Format(); command.Options.Add(change); command.Options.Add(task); command.Options.Add(status); command.Options.Add(repo); command.Options.Add(format);
        command.SetAction(result => Render(service.Runs(result.GetValue(repo)!, result.GetValue(change), result.GetValue(task), result.GetValue(status)), result.GetValue(format)!));
        return command;
    }

    private static Command Show(AgentService service)
    {
        var command = new Command("show", "Show one run, its append-only events, permissions, result, and artifacts.");
        var run = new Argument<string>("run-id"); var repo = Repo(); var format = Format(); command.Arguments.Add(run); command.Options.Add(repo); command.Options.Add(format);
        command.SetAction(result => Render(service.Show(result.GetValue(repo)!, result.GetValue(run)!), result.GetValue(format)!)); return command;
    }

    private static Command Cancel(AgentService service)
    {
        var command = new Command("cancel", "Cancel the exact owned process tree of an active local run.");
        var run = new Argument<string>("run-id"); var actor = Required("--actor"); var reason = Required("--reason"); var repo = Repo(); var format = Format();
        command.Arguments.Add(run); command.Options.Add(actor); command.Options.Add(reason); command.Options.Add(repo); command.Options.Add(format);
        command.SetAction(result => Render(service.Cancel(result.GetValue(repo)!, result.GetValue(run)!, result.GetValue(actor)!, result.GetValue(reason)!), result.GetValue(format)!)); return command;
    }

    private static Command Resume(AgentService service)
    {
        var command = new Command("resume", "Create another retained attempt for a terminal run when its provider supports continuation.");
        var run = new Argument<string>("run-id"); var message = new Option<string?>("--message"); var actor = Required("--actor"); var reason = Required("--reason");
        var approve = new Option<bool>("--approve-requests"); var repo = Repo(); var format = Format(); command.Arguments.Add(run);
        command.Options.Add(message); command.Options.Add(actor); command.Options.Add(reason); command.Options.Add(approve); command.Options.Add(repo); command.Options.Add(format);
        command.SetAction(result =>
        {
            var outputFormat = result.GetValue(format)!;
            return Render(ExecuteForeground((cancellationToken, progress) => service.Resume(
                result.GetValue(repo)!, result.GetValue(run)!, result.GetValue(message), result.GetValue(actor)!,
                result.GetValue(reason)!, result.GetValue(approve), cancellationToken, progress), outputFormat), outputFormat);
        });
        return command;
    }

    private static Command Recover(AgentService service)
    {
        var command = new Command("recover", "Mark a proven orphaned non-terminal run interrupted and release only its matching stale task lock.");
        var run = new Argument<string>("run-id"); var actor = Required("--actor"); var reason = Required("--reason"); var repo = Repo(); var format = Format();
        command.Arguments.Add(run); command.Options.Add(actor); command.Options.Add(reason); command.Options.Add(repo); command.Options.Add(format);
        command.SetAction(result => Render(service.Recover(result.GetValue(repo)!, result.GetValue(run)!, result.GetValue(actor)!, result.GetValue(reason)!), result.GetValue(format)!));
        return command;
    }

    private static Command Import(AgentService service)
    {
        var command = new Command("import-result", "Import a structured result against an unchanged envelope without changing task lifecycle.");
        var envelope = new Argument<string>("envelope"); var resultPath = new Option<string>("--result") { Required = true };
        var repo = Repo(); var format = Format(); command.Arguments.Add(envelope); command.Options.Add(resultPath); command.Options.Add(repo); command.Options.Add(format);
        command.SetAction(result => Render(service.ImportResult(result.GetValue(repo)!, result.GetValue(envelope)!, result.GetValue(resultPath)!), result.GetValue(format)!)); return command;
    }

    private static Command Evidence(AgentEvidenceService service)
    {
        var group = new Command("evidence", "Validate CIS tooling evidence for changed files.");
        var validate = new Command("validate", "Validate an evidence or handoff document.");
        var evidence = new Option<string>("--evidence") { Required = true };
        var changed = new Option<string[]>("--changed-file") { Arity = ArgumentArity.ZeroOrMore, AllowMultipleArgumentsPerToken = true };
        var strict = new Option<bool>("--strict"); var repo = Repo(); var format = Format();
        validate.Options.Add(evidence); validate.Options.Add(changed); validate.Options.Add(strict); validate.Options.Add(repo); validate.Options.Add(format);
        validate.SetAction(result => RenderEvidence(service.Validate(result.GetValue(repo)!, result.GetValue(evidence)!, result.GetValue(changed) ?? [], result.GetValue(strict)), result.GetValue(format)!));
        group.Subcommands.Add(validate); return group;
    }

    private static Command Simple(string name, string description, Func<string, AgentResult> action)
    {
        var command = new Command(name, description); var repo = Repo(); var format = Format(); command.Options.Add(repo); command.Options.Add(format);
        command.SetAction(result => Render(action(result.GetValue(repo)!), result.GetValue(format)!)); return command;
    }

    private static int Render(AgentResult result, string format)
    {
        if (format == "json") Console.WriteLine(JsonSerializer.Serialize(result, JsonOptions));
        else if (format == "agent")
        {
            Console.WriteLine($"status={result.Status};exitCode={result.ExitCode};providers={result.Providers.Count};runs={result.Runs.Count};imports={result.Imports.Count};applied={result.Applied.ToString().ToLowerInvariant()}");
            if (result.Envelope is not null) Console.WriteLine($"envelope={result.Envelope.Id}");
            if (result.Run is not null) Console.WriteLine($"run={result.Run.Manifest.RunId};attempt={result.Run.Manifest.Attempt};runStatus={result.Run.Manifest.Status};provider={result.Run.Manifest.Provider}");
            foreach (var diagnosis in result.Diagnoses) Console.WriteLine($"diagnosis={diagnosis.Provider};status={diagnosis.Status};available={diagnosis.Available.ToString().ToLowerInvariant()};version={Safe(diagnosis.Version)}");
            foreach (var diagnostic in result.Diagnostics) Console.WriteLine($"diagnostic={Safe(diagnostic)}");
        }
        else if (format == "human")
        {
            Console.WriteLine($"Agent: {result.Status}; providers={result.Providers.Count}; runs={result.Runs.Count}; imports={result.Imports.Count}");
            foreach (var provider in result.Providers) Console.WriteLine($"- {provider.Id}: {(provider.DirectExecution ? "direct" : "envelope")} [{string.Join(", ", provider.Transports)}]");
            foreach (var diagnosis in result.Diagnoses) Console.WriteLine($"Provider {diagnosis.Provider}: {diagnosis.Status} ({diagnosis.Version ?? "version unavailable"})");
            foreach (var run in result.Runs) Console.WriteLine($"Run {run.RunId}: {run.Status}; {run.ChangeId}/{run.TaskId}; {run.Provider}/{run.Transport}; attempt {run.Attempt}");
            if (result.Run is not null) foreach (var item in result.Run.Events.TakeLast(20)) Console.WriteLine($"  {item.Sequence}. [{item.Kind}] {item.Message}");
            foreach (var diagnostic in result.Diagnostics) Console.WriteLine(diagnostic);
        }
        else return 2;
        return result.ExitCode;
    }

    private static int RenderEvidence(AgentEvidenceResult result, string format)
    {
        if (format == "json") Console.WriteLine(JsonSerializer.Serialize(result, JsonOptions));
        else if (format == "agent") { Console.WriteLine($"status={result.Status};exitCode={result.ExitCode};requirements={result.Requirements.Count};strict={result.Strict.ToString().ToLowerInvariant()}"); foreach (var diagnostic in result.Diagnostics) Console.WriteLine($"diagnostic={Safe(diagnostic)}"); }
        else if (format == "human") { Console.WriteLine($"Agent tooling evidence: {result.Status}"); foreach (var requirement in result.Requirements) Console.WriteLine($"- required: {requirement}"); foreach (var diagnostic in result.Diagnostics) Console.WriteLine(diagnostic); }
        else return 2; return result.ExitCode;
    }

    private static AgentResult ExecuteForeground(
        Func<CancellationToken, Action<CisAgentProviderEvent>, AgentResult> execute,
        string format)
    {
        using var source = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            source.Cancel();
        };
        Console.CancelKeyPress += handler;
        try
        {
            return execute(source.Token, item => RenderProgress(item, format));
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }
    }

    private static void RenderProgress(CisAgentProviderEvent item, string format)
    {
        if (format == "json")
            Console.Error.WriteLine(JsonSerializer.Serialize(new { type = "agent-event", @event = item }, JsonOptions));
        else if (format == "agent")
            Console.Error.WriteLine($"agent-event={Safe(item.Kind)};providerType={Safe(item.ProviderEventType)};message={Safe(item.Message)}");
        else
            Console.Error.WriteLine($"[{item.Kind}] {item.Message}");
    }

    private static string Safe(string? value) => (value ?? string.Empty).Replace(';', ',').Replace('\r', ' ').Replace('\n', ' ').Trim();
    private static Option<string> Repo() => new("--repo") { DefaultValueFactory = _ => Directory.GetCurrentDirectory() };
    private static Option<string> Format() => new("--format") { DefaultValueFactory = _ => "human" };
    private static Option<string> Required(string name) => new(name) { Required = true };
}
