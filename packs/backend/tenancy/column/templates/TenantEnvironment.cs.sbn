using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;

namespace Aspire.Hosting;

/// <summary>The tenants staff may write for (ForTenant()), given to the host as Tenancy:Tenants, one entry each.</summary>
internal static class TenantEnvironment
{
    extension(IResourceBuilder<DotnetProjectResource> project)
    {
        public IResourceBuilder<DotnetProjectResource> WithTenants(IReadOnlyList<string> tenants)
        {
            for (var index = 0; index < tenants.Count; index++)
            {
                project.WithEnvironment($"Tenancy__Tenants__{index}", tenants[index]);
            }

            return project;
        }
    }
}
