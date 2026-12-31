using Microsoft.Extensions.Hosting;
using Noetrum.Connectors.Agent;

// Its own directory, not the current one, so nobody can feed it settings from where it happens to be started.
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args, ContentRootPath = AppContext.BaseDirectory });
builder.AddAgent(args);
using var host = builder.Build();
return await AgentCommand.RunAsync(host.Services, args, Console.In);
