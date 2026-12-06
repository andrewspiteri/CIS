using Cis.Abstractions;

namespace Cis.Modules.Repository;

/// <summary>Exposes the existing static TypeORM declaration extractor to reference assessment.</summary>
public static class TypeOrmReferenceDiscovery
{
    public static IReadOnlyList<CisReferenceObservation> Discover(CisReferenceDiscoveryContext context, CisReferenceSourceFile source)
        => RepositoryReferenceSeeder.DiscoverTypeOrm(context, source);
}
