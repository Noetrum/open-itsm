using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Noetrum.Connectors.Entra;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddEntraConnector();
await builder.Build().RunAsync();
