using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Noetrum.Connectors.Intune;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddIntuneConnector();
await builder.Build().RunAsync();
