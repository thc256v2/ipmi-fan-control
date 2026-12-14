using IpmiFanControl.Core.Abstractions;
using IpmiFanControl.Core.Models;
using IpmiFanControl.Infrastructure.Ipmi;
using Microsoft.Extensions.DependencyInjection;

namespace IpmiFanControl.Infrastructure.Services;

public sealed class TransportFactory(IServiceProvider sp) : ITransportFactory
{
    public IIpmiTransport Get(TransportMode mode) => mode switch
    {
        TransportMode.Ipmitool => sp.GetRequiredService<IpmitoolTransport>(),
        _ => sp.GetRequiredService<SimulatorIpmiTransport>()
    };
}
