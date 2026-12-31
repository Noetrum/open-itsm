using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Noetrum.Connectors.Jamf;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddJamfConnector();
await builder.Build().RunAsync();
