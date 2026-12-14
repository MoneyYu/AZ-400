# Contoso eShop foundation

This .NET 10 solution provides the domain, pricing, experiment allocation, and
local or Azure Table-backed `IEshopStore` for the classroom demo. The Web and
Public API applications are not included yet.

The immutable JSON files under `sample-data` are the shared seed. Product edits,
new orders and reviews, and baskets are stored separately and merged with that
seed. The Infrastructure project copies the seed to build and publish output.

## Composition and configuration

An application using the standard .NET host can register the store with:

```csharp
using Contoso.eShop.Infrastructure;

builder.Services.AddEshopInfrastructure(builder.Configuration, builder.Environment);
```

| Configuration key | Meaning |
| --- | --- |
| `EShop:DataPath` | Optional data root containing `sample-data`. Without it, the content root and then the output directory are searched. A configured root without all three seed files fails explicitly. |
| `EShop:StateDataPath` | Optional directory for local mutable state. Defaults to `App_Data` under the configured data root, or under the content root when no data root is configured. Relative paths resolve from the content root. |
| `EShop:Storage:ConnectionString` | Selects Azure Table storage when nonblank; otherwise the local JSON store is used. Supply secrets through the host's secret configuration, not committed files. |

With the standard environment-variable configuration provider, use double
underscores, for example `EShop__StateDataPath` and
`EShop__Storage__ConnectionString`.

The local store writes `eshop-state.json` atomically and rejects malformed or
duplicate state, including review IDs already present in the seed, instead of
overwriting it. Restore the state file from a backup or move the invalid file
aside to start fresh; the seed files are not changed. Its lock coordinates
instances within one process, not multiple processes sharing the same state
directory.

The Azure store creates `products`, `orders`, `reviews`, and `baskets` tables
on demand. Order sequences continue globally across years from the seed and
stop with an explicit error after `9999`; Azure reserves a sequence atomically
when concurrent writers add orders. If an SDK retry reports an existing entity
after a committed response was lost, a per-call token identifies the original
order instead of creating another. A caller-initiated retry is a new call and
is not deduplicated. Leave a new review's ID empty to generate a GUID. Azure
cannot guarantee rejection of simultaneous caller-supplied duplicate review IDs
for different product partitions.

`Contoso.eShop.Core` is independently packable and has no Azure dependencies.
`UseNuGetCorePackage` is defined for later consumers; the package-mode consumer
is not part of this foundation.

## Local validation

From the repository root, using the NuGet source approved for the machine:

```powershell
dotnet restore .\DEMO\ESHOP\Contoso.eShop.sln --source <approved-nuget-source>
dotnet build .\DEMO\ESHOP\Contoso.eShop.sln -c Release --no-restore
dotnet test .\DEMO\ESHOP\Contoso.eShop.sln -c Release --no-build
dotnet pack .\DEMO\ESHOP\src\Contoso.eShop.Core\Contoso.eShop.Core.csproj -c Release --no-build -o .\DEMO\ESHOP\dist\nupkg
```

The tests do not require a live Azure account.
