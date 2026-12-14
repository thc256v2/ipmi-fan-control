using System.Net.Security;
using System.Runtime.Versioning;
using System.Security.Cryptography.X509Certificates;
using IpmiFanControl.Core.Abstractions;
using IpmiFanControl.Core.Options;
using IpmiFanControl.Core.Services;
using IpmiFanControl.Infrastructure.Data;
using IpmiFanControl.Infrastructure.Dell;
using IpmiFanControl.Infrastructure.Ipmi;
using IpmiFanControl.Infrastructure.Security;
using IpmiFanControl.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IpmiFanControl.Infrastructure;

public static class DependencyInjection
{
    [SupportedOSPlatform("windows")]
    public static IServiceCollection AddIpmiFanControl(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<AppOptions>(configuration.GetSection(AppOptions.SectionName));
        var options = configuration.GetSection(AppOptions.SectionName).Get<AppOptions>() ?? new AppOptions();

        var dbPath = options.DatabasePath;
        if (!Path.IsPathRooted(dbPath))
        {
            dbPath = Path.Combine(AppContext.BaseDirectory, dbPath);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);

        services.AddDbContext<AppDbContext>(o => o.UseSqlite($"Data Source={dbPath}"));
        services.AddSingleton<ICredentialStore, DpapiCredentialStore>();
        services.AddSingleton<IpmitoolLocator>();
        services.AddSingleton<SimulatorIpmiTransport>();
        services.AddSingleton<IpmitoolTransport>();
        services.AddSingleton<ITransportFactory, TransportFactory>();
        services.AddSingleton<ServerLockManager>();
        services.AddSingleton<DellIdracRedfishAdapter>();
        services.AddScoped<ServerInventoryService>();
        services.AddSingleton<ProfileChangeService>();
        services.AddHostedService<PollingService>();

        services.AddHttpClient("dell-redfish")
            .ConfigurePrimaryHttpMessageHandler(() =>
            {
                var handler = new HttpClientHandler();
                if (options.Dell.AllowSelfSignedCertificates)
                {
                    handler.ServerCertificateCustomValidationCallback =
                        static (HttpRequestMessage _, X509Certificate2? _, X509Chain? _, SslPolicyErrors _) => true;
                }

                return handler;
            });

        return services;
    }
}
