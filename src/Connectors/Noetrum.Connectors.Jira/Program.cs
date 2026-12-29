using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Noetrum.Connectors.Jira;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddJiraConnector();
await builder.Build().RunAsync();
