using Contoso.eShop.Hosting;

namespace Contoso.eShop.Web.Models;

public sealed record ExperimentDashboardPage(ExperimentReport Summary, IReadOnlyDictionary<string, bool> Flags, string Persona);
