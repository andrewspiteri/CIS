using Cis.Modules.Graph;

namespace Cis.Modules.Graph.Tests;

public sealed class MarkdownGraphExtractorTests
{
    [Fact]
    public void MixedWorkspaceTablesKeepTheAcceptedSchemaIdentityAndDecodeItsManagedCellsOnce()
    {
        const string markdown = """
            <!-- cis:documentation-maintenance:v1 sha256=test -->

            | Entity | Field | Repository |
            | --- | --- | --- |
            | A&amp;lt;B | Field&#124;Name | warehouse |

            | ID | Name | Repository |
            | --- | --- | --- |
            | reports.record | Record | reporting |

            <!-- cis:documentation-maintenance:end -->
            """;

        var table = MarkdownGraphExtractor.ExtractReferenceTable("workspace-observed-data-dictionary.md", markdown);

        Assert.NotNull(table);
        Assert.Equal(new[] { "Entity", "Field" }, table.Family.IdentityFields);
        Assert.Equal(new[] { "warehouse", "A&lt;B", "Field|Name" },
            MarkdownGraphExtractor.CreateIdentityParts(table.Family, Assert.Single(table.Rows)));
    }
}
