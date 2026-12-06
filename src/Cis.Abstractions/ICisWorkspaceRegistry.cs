namespace Cis.Abstractions;

public interface ICisWorkspaceRegistry
{
    CisWorkspaceResolution Resolve(string workspacePath);

    CisWorkspaceResolution ResolveForMaintenance(string workspacePath) => Resolve(workspacePath);
}
