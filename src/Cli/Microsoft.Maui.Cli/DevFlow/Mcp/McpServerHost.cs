using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using Microsoft.Maui.Cli.DevFlow.Mcp.Tools;
using Microsoft.Maui.DevFlow.Driver;

namespace Microsoft.Maui.Cli.DevFlow.Mcp;

public static class McpServerHost
{
	public static async Task RunAsync()
	{
		var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";

		// DisableDefaults skips the default appsettings.json sources, which register a recursive
		// FileSystemWatcher on the current directory. On macOS that watcher walks the whole tree on
		// every change under it (e.g. IDE/build output) and can grow memory without bound in a
		// long-lived MCP server. This server has no file-based configuration.
		var builder = new HostApplicationBuilder(new HostApplicationBuilderSettings { Args = [], DisableDefaults = true });

		// The MCP server uses stdio transport (stdin/stdout for JSON-RPC).
		// The default console logger writes to stdout, corrupting the protocol stream.
		// Redirect all logging to stderr so diagnostics are preserved without pollution.
		builder.Logging.ClearProviders();
		builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);

		builder.Services.AddSingleton<McpAgentSession>();

		builder.Services
			.AddMcpServer(options =>
			{
				options.ServerInfo = new() { Name = "maui", Version = version };
			})
			.WithStdioServerTransport()
			.WithRequestFilters(filters => filters.AddCallToolFilter(next => async (context, cancellationToken) =>
			{
				// A native (non-MAUI) agent answers 501 for capabilities its backend does not
				// implement. Surface that as an actionable tool error instead of letting the SDK
				// swallow it behind a generic "an error occurred" message.
				try
				{
					return await next(context, cancellationToken);
				}
				catch (NotSupportedByAgentException ex)
				{
					throw new McpException(
						$"{ex.Message} Call maui_capabilities to see what this agent supports.");
				}
				catch (MutationLeaseException ex)
				{
					var guidance = ex.Status.HeldByOther
						? " Call maui_control_status to inspect the current holder, then call maui_take_control with force=true only after the user approves interrupting that session."
						: " Check the broker and agent connection, then retry the mutation.";
					throw new McpException(ex.Message + guidance);
				}
			}))
			.WithTools<ScreenshotTool>()
			.WithTools<TreeTool>()
			.WithTools<LayoutDiagnosticsTool>()
			.WithTools<LogsTool>()
			.WithTools<NetworkTool>()
			.WithTools<InteractionTools>()
			.WithTools<PropertyTools>()
			.WithTools<NavigationTools>()
			.WithTools<QueryTools>()
			.WithTools<AgentTools>()
			.WithTools<CdpTools>()
			.WithTools<AssertTool>()
			.WithTools<RecordingTools>()
			.WithTools<PreferencesTools>()
			.WithTools<PlatformTools>()
			.WithTools<ThemeTools>()
			.WithTools<FoldTools>()
			.WithTools<SensorTools>()
			.WithTools<JobTools>()
			.WithTools<MenuTools>()
			.WithTools<FileTools>()
			.WithTools<BatchTools>()
			.WithTools<InvokeTools>()
			.WithTools<NativeDialogTools>()
			.WithTools<ExtensionTools>()
			.WithTools<MutationLeaseTools>()
			.WithTools<Flows.FlowTools>()
			.WithTools<Flows.FlowRecordTools>()
			.WithTools<ProfilerTools>();

		await builder.Build().RunAsync();
	}
}
