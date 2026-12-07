using Cis.Abstractions;

namespace Cis.Modules.Graph;

internal sealed class DocumentationGraphRefresh(GraphBuilder repositories, WorkspaceGraphService workspaces) : ICisDocumentationGraphRefresh
{
    public bool Refresh(string path, bool workspace)
        => workspace ? workspaces.Build(path).ExitCode == 0 : repositories.Build(path).ExitCode == 0;
}
