using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Noetrum.Connectors.Gcp;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddGcpConnector();
await builder.Build().RunAsync();
