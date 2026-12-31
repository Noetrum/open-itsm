using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Noetrum.Connectors.VMware;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddVMwareConnector();
await builder.Build().RunAsync();
