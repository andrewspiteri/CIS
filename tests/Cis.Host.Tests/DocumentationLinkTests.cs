using System.Diagnostics;
using System.Text.Json;
using Cis.Abstractions;
using Cis.Host;
using Cis.Modules.Docs;
using Cis.Modules.References;
using Cis.Modules.Repository;

namespace Cis.Host.Tests;

public sealed partial class CisHostBuilderTests
{
    [Fact]
    public void DocumentationCheckValidatesCatalogedManualsNavigationAndIncomingLinks()
    {
        var root = Directory.CreateTempSubdirectory("cis-docs-links-").FullName;
        try
        {
            Write(".cis/repository.yml", "schema_version: 1\nrepository:\n  id: example\ndocumentation_root: docs\n");
            Write("docs/catalog.yml", """
                schema_version: 1
                repository: example
                documents:
                  - id: example:manual:guide
                    path: docs/guide.md
                    type: manual
                    status: active
                    authority: canonical
                  - id: example:docs:root
                    path: docs/README.md
                    type: navigation
                    status: active
                    authority: routing
                  - id: example:manual:recovery
                    path: docs/recovery.md
                    type: manual
                    status: active
                    authority: canonical
                  - id: example:docs:unrelated
                    path: docs/unrelated.md
                    type: manual
                    status: active
                    authority: canonical
                  - id: example:manual:version
                    path: docs/guide(v2).md
                    type: manual
                    status: active
                    authority: canonical
                """);
            Write("docs/guide.md", Document("example:manual:guide", """
                [Recovery procedure](recovery.md#steps)

                ![Process diagram][diagram]

                [Version](guide\(v2\).md#steps)

                [Version by reference][version]

                [diagram]: <assets/process diagram.svg>
                [version]: guide\(v2\).md
                """));
            Write("docs/README.md", Document("example:docs:root", "[Guide](guide.md)\n\n[Missing page](missing-page.md)", "navigation"));
            Write("docs/recovery.md", Document("example:manual:recovery", "Recovery\n========\n\n## Steps\n\n[Broken manual link](missing-runbook.md)"));
            Write("docs/unrelated.md", Document("example:docs:unrelated", "[Reference site](https://example.invalid/guide)\n\n`[Example](not-a-link.md)`"));
            Write("docs/guide(v2).md", Document("example:manual:version", "## Steps"));
            Write("docs/assets/process diagram.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\"/>");

            var probe = new CaptureProbeModule();
            using var application = new CisHostBuilder()
                .AddModule(new RepositoryModule())
                .AddModule(new ReferencesModule())
                .AddModule(new DocsModule())
                .AddModule(probe)
                .Build();

            var full = Check();
            Assert.Equal(5, full.ExitCode);
            AssertLinkDiagnostic(full, "docs/recovery.md", "missing-runbook.md");
            AssertLinkDiagnostic(full, "docs/README.md", "missing-page.md");
            Assert.DoesNotContain("not-a-link.md", full.StandardOutput, StringComparison.Ordinal);
            Assert.DoesNotContain("guide(v2).md", full.StandardOutput, StringComparison.Ordinal);
            Assert.DoesNotContain(@"guide\(v2\).md", full.StandardOutput, StringComparison.Ordinal);

            Git("init");
            Git("add", ".");
            Git("-c", "user.name=CIS Tests", "-c", "user.email=tests@cis.local", "commit", "-m", "baseline");
            var unchangedScope = Check("--base", "HEAD");
            Assert.Equal(0, unchangedScope.ExitCode);

            File.Delete(Path.Combine(root, "docs/assets/process diagram.svg"));
            var deletedTarget = Check("--base", "HEAD");
            Assert.Equal(5, deletedTarget.ExitCode);
            AssertLinkDiagnostic(deletedTarget, "docs/guide.md", "assets/process diagram.svg");
            Assert.DoesNotContain("missing-page.md", deletedTarget.StandardOutput, StringComparison.Ordinal);

            Write("docs/assets/process diagram.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\"/>");
            Write("docs/recovery.md", Document("example:manual:recovery", "## New procedure"));
            var renamedHeading = Check("--base", "HEAD");
            Assert.Equal(5, renamedHeading.ExitCode);
            AssertLinkDiagnostic(renamedHeading, "docs/guide.md", "recovery.md#steps");

            File.Delete(Path.Combine(root, "docs/guide(v2).md"));
            AssertLinkDiagnostic(Check("--base", "HEAD"), "docs/guide.md", "guide(v2).md");

            CisCommandCapture Check(params string[] args) =>
                probe.Dispatcher!.Capture(["docs", "refresh", "--repo", root, "--check", .. args, "--format", "json"]);

            void Write(string relative, string content)
            {
                var path = Path.Combine(root, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, content);
            }

            void Git(params string[] args)
            {
                var command = new ProcessStartInfo("git") { WorkingDirectory = root };
                foreach (var argument in args) command.ArgumentList.Add(argument);
                var result = CisProcessSafety.Run(command, TimeSpan.FromSeconds(15), cancellationToken: TestContext.Current.CancellationToken);
                Assert.True(result.ExitCode == 0 && !result.TimedOut && !result.OutputTruncated, result.StandardError);
            }
        }
        finally { DeleteTemporaryRepository(root); }

        static string Document(string id, string body, string type = "manual") =>
            $"---\ntitle: Guide\ntype: {type}\nstatus: Active\ncis:\n  stable_id: {id}\n---\n\n{body}\n";

        static void AssertLinkDiagnostic(CisCommandCapture check, string artifact, string target)
        {
            using var report = JsonDocument.Parse(check.StandardOutput);
            Assert.Contains(report.RootElement.GetProperty("diagnostics").EnumerateArray(), diagnostic =>
                diagnostic.GetProperty("code").GetString() == "CIS-DOC-MAINT-008"
                && diagnostic.GetProperty("artifact").GetString() == artifact
                && diagnostic.GetProperty("message").GetString()!.Contains(target, StringComparison.Ordinal));
        }
    }
}
