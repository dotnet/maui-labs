// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Maui.Go;

namespace Microsoft.Maui.Go.Server;

/// <summary>
/// Comet Go dev server entry point.
/// Watches project files, compiles deltas, pushes to connected companion apps.
/// </summary>
/// <remarks>
/// Only companion apps that hold this run's session key (delivered in the URL fragment / QR code)
/// can join the session; post-handshake messages are encrypted and authenticated. See <see cref="GoSessionChannel"/>.
/// </remarks>
public static class GoDevServer
{
	const int MaxHandshakeMessageBytes = 16 * 1024;
	const int MaxClientMessageBytes = 64 * 1024;
	static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);

	static readonly List<ClientConnection> _clients = [];
	static readonly Lock _clientsLock = new();
	static DeltaCompiler? _compiler;
	static int _sequence;
	static string? _projectDir;
	static string? _singleFilePath;
	static byte[] _sessionKey = [];

	public static async Task<int> RunAsync(string projectDir, int port, bool showQr, CancellationToken ct)
	{
		_projectDir = Path.GetFullPath(projectDir);
		_singleFilePath = null;

		// Discover project
		var csproj = Directory.GetFiles(_projectDir, "*.csproj").FirstOrDefault();
		if (csproj is null)
		{
			Console.Error.WriteLine($"No .csproj found in {_projectDir}");
			return 1;
		}

		var projectName = Path.GetFileNameWithoutExtension(csproj);

		_compiler = new DeltaCompiler(_projectDir, projectName);
		return await RunCoreAsync(projectName, _projectDir, port, showQr, ct);
	}

	/// <summary>
	/// Runs in single-file mode — watches and compiles a single .cs file.
	/// </summary>
	public static async Task<int> RunSingleFileAsync(string csFilePath, int port, bool showQr, CancellationToken ct)
	{
		var fullPath = Path.GetFullPath(csFilePath);
		if (!File.Exists(fullPath))
		{
			Console.Error.WriteLine($"File not found: {fullPath}");
			return 1;
		}

		_singleFilePath = fullPath;
		_projectDir = Path.GetDirectoryName(fullPath)!;

		var projectName = Path.GetFileNameWithoutExtension(fullPath);

		_compiler = DeltaCompiler.ForSingleFile(fullPath);
		return await RunCoreAsync(projectName, fullPath, port, showQr, ct);
	}

	static async Task<int> RunCoreAsync(string projectName, string displayPath, int port, bool showQr, CancellationToken ct)
	{
		var mode = _singleFilePath is not null ? "single-file" : "project";
		Console.WriteLine();
		Console.WriteLine("╔══════════════════════════════════════════════════════════╗");
		Console.WriteLine("║           Comet Go Dev Server                            ║");
		Console.WriteLine("╚══════════════════════════════════════════════════════════╝");
		Console.WriteLine();
		Console.WriteLine($"  Mode:     {mode}");
		Console.WriteLine($"  Project:  {projectName}");
		Console.WriteLine($"  Path:     {displayPath}");
		Console.WriteLine($"  Port:     {port}");

		// Initialize the incremental compiler
		Console.WriteLine();
		Console.Write("  Compiling initial assembly...");
		var initResult = _compiler!.CompileInitial();

		if (!initResult.Success)
		{
			Console.WriteLine(" FAILED");
			Console.WriteLine();
			foreach (var err in initResult.Errors)
				Console.WriteLine($"  * {err}");
			return 1;
		}

		Console.WriteLine($" OK ({initResult.Pe!.Length} bytes)");

		// Show connection info. The session key travels only in the URL fragment, which
		// clients never send over the network.
		_sessionKey = GoSessionChannel.GenerateSessionKey();
		var localIp = GetLocalIPAddress();
		var serverUrl = GoSessionChannel.BuildConnectUrl($"ws://{localIp}:{port}{GoProtocol.DefaultPath}", _sessionKey);
		Console.WriteLine();
		Console.WriteLine($"  Server:   {serverUrl}");
		Console.WriteLine("            (contains this session's secret key — share it only with your own devices)");

		if (showQr)
		{
			Console.WriteLine();
			PrintQrCode(serverUrl);
		}

		Console.WriteLine();
		Console.WriteLine("  Waiting for connections... (Ctrl+C to stop)");
		Console.WriteLine();

		// Start HTTP + WebSocket listener
		var httpListener = new HttpListener();
		httpListener.Prefixes.Add($"http://+:{port}/");
		try
		{
			httpListener.Start();
		}
		catch (HttpListenerException)
		{
			// Fall back to localhost only
			httpListener = new HttpListener();
			httpListener.Prefixes.Add($"http://localhost:{port}/");
			httpListener.Start();
		}

		// Accept WebSocket connections
		var acceptTask = AcceptClientsAsync(httpListener, projectName, ct);

		// Start file watcher
		var watcherTask = _singleFilePath is not null
			? WatchSingleFileAsync(_singleFilePath, ct)
			: WatchFilesAsync(ct);

		// Keepalive
		var pingTask = PingLoopAsync(ct);

		try
		{
			await Task.WhenAny(acceptTask, watcherTask, pingTask);
		}
		catch (OperationCanceledException) { }

		httpListener.Stop();
		return 0;
	}

	static async Task AcceptClientsAsync(HttpListener listener, string projectName, CancellationToken ct)
	{
		while (!ct.IsCancellationRequested)
		{
			var context = await listener.GetContextAsync().WaitAsync(ct);

			if (!context.Request.IsWebSocketRequest)
			{
				// Serve basic info page for browser requests (no project details: the caller is unauthenticated)
				context.Response.StatusCode = 200;
				context.Response.ContentType = "text/plain";
				var msg = Encoding.UTF8.GetBytes("Comet Go Dev Server\nConnect with the Comet Go companion app.");
				await context.Response.OutputStream.WriteAsync(msg, ct);
				context.Response.Close();
				continue;
			}

			HttpListenerWebSocketContext wsContext;
			try
			{
				wsContext = await context.AcceptWebSocketAsync(null);
			}
			catch (WebSocketException)
			{
				continue;
			}

			// Nothing is sent to the client until it proves it holds the session key.
			_ = HandleClientAsync(wsContext.WebSocket, context.Request.RemoteEndPoint, projectName, ct);
		}
	}

	static async Task HandleClientAsync(WebSocket ws, IPEndPoint? remote, string projectName, CancellationToken ct)
	{
		ClientConnection? client = null;
		try
		{
			using (var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
			{
				handshakeCts.CancelAfter(HandshakeTimeout);
				try
				{
					client = await AuthenticateAsync(ws, handshakeCts.Token);
				}
				catch (OperationCanceledException) when (!ct.IsCancellationRequested)
				{
					client = null;
				}
			}

			if (client is null)
			{
				Console.WriteLine($"  Rejected unauthenticated connection from {remote?.Address.ToString() ?? "unknown"}");
				await CloseQuietlyAsync(ws, WebSocketCloseStatus.PolicyViolation, "Authentication failed");
				return;
			}

			// Hold the send lock while registering, so broadcasts can't overtake the initial assembly.
			await client.SendLock.WaitAsync(ct);
			try
			{
				int count;
				lock (_clientsLock)
				{
					_clients.Add(client);
					count = _clients.Count;
				}
				Console.WriteLine($"  Device connected! ({count} total)");

				var welcome = GoProtocol.EncodeJson(GoMessageType.Welcome, new WelcomeMessage
				{
					ProjectName = projectName,
					AssemblyName = _compiler!.AssemblyName,
					ServerPort = GoProtocol.DefaultPort,
				});
				await client.SendWhileLockedAsync(welcome, ct);

				// Send initial assembly — recompile from current source for reconnecting
				// clients so they get latest code, not stale startup assembly.
				byte[] peToSend, pdbToSend;
				if (_sequence > 0)
				{
					var freshCompiler = _singleFilePath is not null
						? DeltaCompiler.ForSingleFile(_singleFilePath)
						: new DeltaCompiler(_projectDir!, _compiler.AssemblyName);
					var freshResult = freshCompiler.CompileInitial();
					if (freshResult.Success && freshResult.Pe is not null)
					{
						peToSend = freshResult.Pe;
						pdbToSend = freshResult.Pdb!;
						Console.WriteLine($"  Recompiled fresh assembly for reconnect ({peToSend.Length} bytes)");
					}
					else
					{
						peToSend = _compiler.CurrentPe!;
						pdbToSend = _compiler.CurrentPdb!;
					}
				}
				else
				{
					peToSend = _compiler.CurrentPe!;
					pdbToSend = _compiler.CurrentPdb!;
				}
				var initFrame = GoProtocol.EncodeInitialAssembly(
					_compiler.AssemblyName, peToSend, pdbToSend);
				await client.SendWhileLockedAsync(initFrame, ct);
				Console.WriteLine($"  Sent initial assembly ({peToSend.Length} bytes)");
			}
			finally
			{
				client.SendLock.Release();
			}

			// Keep reading (for pong responses, future commands); every message must authenticate.
			while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
			{
				var message = await GoSessionChannel.ReceiveMessageAsync(ws, MaxClientMessageBytes, ct);
				if (message is null)
					break;
				client.Channel.Open(message);
			}
		}
		catch (WebSocketException) { }
		catch (OperationCanceledException) { }
		catch (Exception ex) when (ex is CryptographicException or InvalidDataException)
		{
			Console.WriteLine($"  Dropping device: invalid message ({ex.Message})");
			await CloseQuietlyAsync(ws, WebSocketCloseStatus.PolicyViolation, "Invalid message");
		}
		finally
		{
			if (client is not null)
			{
				int remaining;
				bool removed;
				lock (_clientsLock)
				{
					removed = _clients.Remove(client);
					remaining = _clients.Count;
				}
				if (removed)
					Console.WriteLine($"  Device disconnected ({remaining} remaining)");

				await client.SendLock.WaitAsync();
				client.Channel.Dispose();
				client.SendLock.Release();
			}
			ws.Dispose();
		}
	}

	/// <summary>
	/// Runs the handshake and verifies the client's sealed Hello. Returns null if the client
	/// does not prove knowledge of the session key.
	/// </summary>
	static async Task<ClientConnection?> AuthenticateAsync(WebSocket ws, CancellationToken ct)
	{
		GoSessionChannel? channel = null;
		var authenticated = false;
		try
		{
			var first = await GoSessionChannel.ReceiveMessageAsync(ws, MaxHandshakeMessageBytes, ct);
			if (first is null)
				return null;

			var (type, payload) = GoProtocol.ParseFrame(first);
			if (type != GoMessageType.ClientHandshake)
				return null;

			var clientHandshake = GoProtocol.DecodeJson<ClientHandshakeMessage>(payload.Span);
			if (clientHandshake is null || clientHandshake.ProtocolVersion != GoSessionChannel.ProtocolVersion)
				return null;

			var clientNonce = Convert.FromBase64String(clientHandshake.ClientNonce);
			if (clientNonce.Length != GoSessionChannel.NonceSize)
				return null;

			var serverNonce = GoSessionChannel.GenerateNonce();
			var reply = GoProtocol.EncodeJson(GoMessageType.ServerHandshake, new ServerHandshakeMessage
			{
				ProtocolVersion = GoSessionChannel.ProtocolVersion,
				ServerNonce = Convert.ToBase64String(serverNonce),
			});
			await ws.SendAsync(reply, WebSocketMessageType.Binary, true, ct);

			channel = GoSessionChannel.CreateServer(_sessionKey, clientNonce, serverNonce);

			var sealedHello = await GoSessionChannel.ReceiveMessageAsync(ws, MaxHandshakeMessageBytes, ct);
			if (sealedHello is null)
				return null;

			var helloFrame = channel.Open(sealedHello);
			var (helloType, helloPayload) = GoProtocol.ParseFrame(helloFrame);
			if (helloType != GoMessageType.Hello)
				return null;

			var hello = GoProtocol.DecodeJson<HelloMessage>(helloPayload.Span);
			Console.WriteLine($"  {hello?.DeviceName} ({hello?.Platform}) — MetadataUpdate: {hello?.SupportsMetadataUpdate}");
			authenticated = true;
			return new ClientConnection(ws, channel);
		}
		catch (Exception ex) when (ex is CryptographicException or InvalidDataException or JsonException or FormatException or ArgumentException)
		{
			return null;
		}
		finally
		{
			if (!authenticated)
				channel?.Dispose();
		}
	}

	static async Task CloseQuietlyAsync(WebSocket ws, WebSocketCloseStatus status, string description)
	{
		try
		{
			if (ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
			{
				using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
				await ws.CloseOutputAsync(status, description, cts.Token);
			}
		}
		catch { }
	}

	sealed class ClientConnection(WebSocket socket, GoSessionChannel channel)
	{
		public WebSocket Socket { get; } = socket;
		public GoSessionChannel Channel { get; } = channel;
		public SemaphoreSlim SendLock { get; } = new(1, 1);

		/// <summary>Seal and send a frame. The caller must hold <see cref="SendLock"/>.</summary>
		public Task SendWhileLockedAsync(byte[] innerFrame, CancellationToken ct) =>
			Socket.SendAsync(Channel.Seal(innerFrame), WebSocketMessageType.Binary, true, ct);

		public async Task SendAsync(byte[] innerFrame, CancellationToken ct)
		{
			await SendLock.WaitAsync(ct);
			try
			{
				await SendWhileLockedAsync(innerFrame, ct);
			}
			finally
			{
				SendLock.Release();
			}
		}
	}

	static async Task WatchFilesAsync(CancellationToken ct)
	{
		using var watcher = new FileSystemWatcher(_projectDir!)
		{
			Filter = "*.cs",
			IncludeSubdirectories = true,
			NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName,
			EnableRaisingEvents = true,
		};

		// Debounce: wait for writes to settle
		using var debounceTimer = new System.Timers.Timer(300) { AutoReset = false };
		var pendingFiles = new HashSet<string>();
		var pendingLock = new Lock();

		debounceTimer.Elapsed += async (_, _) =>
		{
			string[] files;
			lock (pendingLock)
			{
				files = [.. pendingFiles];
				pendingFiles.Clear();
			}

			if (files.Length == 0) return;

			await CompileAndPushDelta(files);
		};

		watcher.Changed += (_, e) =>
		{
			if (e.FullPath.Contains("/obj/") || e.FullPath.Contains("/bin/") ||
				e.FullPath.Contains("\\obj\\") || e.FullPath.Contains("\\bin\\"))
				return;

			lock (pendingLock)
				pendingFiles.Add(e.FullPath);
			debounceTimer.Stop();
			debounceTimer.Start();
		};

		watcher.Created += (_, e) =>
		{
			lock (pendingLock)
				pendingFiles.Add(e.FullPath);
			debounceTimer.Stop();
			debounceTimer.Start();
		};

		// Block until cancelled
		await Task.Delay(Timeout.Infinite, ct);
	}

	/// <summary>
	/// Watches a single .cs file for changes. Handles Changed and Renamed events
	/// since many editors save via temp-file + rename.
	/// </summary>
	static async Task WatchSingleFileAsync(string filePath, CancellationToken ct)
	{
		var dir = Path.GetDirectoryName(filePath)!;
		var fileName = Path.GetFileName(filePath);

		using var watcher = new FileSystemWatcher(dir)
		{
			Filter = fileName,
			IncludeSubdirectories = false,
			NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName,
			EnableRaisingEvents = true,
		};

		using var debounceTimer = new System.Timers.Timer(300) { AutoReset = false };

		debounceTimer.Elapsed += async (_, _) =>
		{
			await CompileAndPushDelta([filePath]);
		};

		void OnFileChanged(object sender, FileSystemEventArgs e)
		{
			debounceTimer.Stop();
			debounceTimer.Start();
		}

		watcher.Changed += OnFileChanged;
		watcher.Created += OnFileChanged;
		watcher.Renamed += (_, e) =>
		{
			// Editors save via temp+rename — if the target is our file, trigger
			if (string.Equals(e.Name, fileName, StringComparison.OrdinalIgnoreCase))
			{
				debounceTimer.Stop();
				debounceTimer.Start();
			}
		};

		await Task.Delay(Timeout.Infinite, ct);
	}

	static async Task CompileAndPushDelta(string[] changedFiles)
	{
		var relativePaths = changedFiles
			.Select(f => Path.GetRelativePath(_projectDir!, f))
			.ToArray();

		Console.Write($"  Change detected: {string.Join(", ", relativePaths)}... ");

		var result = _compiler!.CompileDelta();

		if (!result.Success)
		{
			Console.WriteLine("COMPILE ERROR");

			// Send compilation errors to clients
			var errorMsg = GoProtocol.EncodeJson(GoMessageType.CompilationError, new CompilationErrorMessage
			{
				Errors = result.Diagnostics.Count > 0
					? result.Diagnostics
					: result.Errors.Select(e => new CompilationDiagnostic
					{
						Message = e,
						Severity = "Error",
					}).ToList()
			});

			await BroadcastAsync(errorMsg);

			foreach (var err in result.Errors)
				Console.WriteLine($"    * {err}");
			return;
		}

		if (result.MetadataDelta is null)
		{
			if (result.Errors.Count > 0)
			{
				// Unsupported edit — tell the device what happened
				Console.WriteLine("RESTART REQUIRED");
				Console.WriteLine($"    {result.Errors[0]}");
				var restartMsg = GoProtocol.EncodeJson(GoMessageType.RestartRequired, new RestartRequiredMessage
				{
					Reason = result.Errors[0]
				});
				await BroadcastAsync(restartMsg);
			}
			else
			{
				Console.WriteLine("no changes");
			}
			return;
		}

		var seq = Interlocked.Increment(ref _sequence);
		var delta = new DeltaPayload(seq, _compiler.AssemblyName,
			result.MetadataDelta, result.ILDelta!, result.PdbDelta ?? []);

		var frame = GoProtocol.EncodeDelta(delta);
		await BroadcastAsync(frame);

		Console.WriteLine($"OK (delta #{seq}: {result.MetadataDelta.Length + result.ILDelta!.Length} bytes → {_clients.Count} device(s))");
	}

	static async Task BroadcastAsync(byte[] frame)
	{
		ClientConnection[] clients;
		lock (_clientsLock)
			clients = [.. _clients];

		var deadClients = new List<ClientConnection>();

		foreach (var client in clients)
		{
			if (client.Socket.State != WebSocketState.Open)
			{
				deadClients.Add(client);
				continue;
			}
			try { await client.SendAsync(frame, CancellationToken.None); }
			catch (Exception ex) when (ex is WebSocketException or ObjectDisposedException or InvalidOperationException) { deadClients.Add(client); }
		}

		if (deadClients.Count > 0)
		{
			lock (_clientsLock)
				foreach (var client in deadClients)
					_clients.Remove(client);
		}
	}

	static async Task PingLoopAsync(CancellationToken ct)
	{
		var pingFrame = GoProtocol.EncodePingPong(GoMessageType.Ping);
		while (!ct.IsCancellationRequested)
		{
			await Task.Delay(15_000, ct);
			await BroadcastAsync(pingFrame);
		}
	}

	static string GetLocalIPAddress()
	{
		try
		{
			foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
			{
				if (ni.OperationalStatus != OperationalStatus.Up) continue;
				if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

				foreach (var addr in ni.GetIPProperties().UnicastAddresses)
				{
					if (addr.Address.AddressFamily == AddressFamily.InterNetwork)
						return addr.Address.ToString();
				}
			}
		}
		catch { }
		return "localhost";
	}

	static void PrintQrCode(string url)
	{
		try
		{
			var qrGenerator = new QRCoder.QRCodeGenerator();
			// Use M (medium) error correction so partial obstructions / camera glare still scan.
			var qrData = qrGenerator.CreateQrCode(url, QRCoder.QRCodeGenerator.ECCLevel.M);

			// Generate a real PNG with guaranteed-square modules and write it
			// to a temp file. Terminal-rendered ASCII QRs depend on the
			// terminal's character aspect ratio (which varies by font and
			// terminal app) — modules can stretch and become unscannable.
			// A PNG sidesteps the problem entirely.
			var pngBytes = new QRCoder.PngByteQRCode(qrData).GetGraphic(20);
			// The QR encodes the session key: use an unpredictable name and owner-only permissions.
			var pngPath = Path.Combine(Path.GetTempPath(), $"comet-go-qr-{Guid.NewGuid():N}.png");
			var fileOptions = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
			if (!OperatingSystem.IsWindows())
				fileOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
			using (var png = new FileStream(pngPath, fileOptions))
				png.Write(pngBytes);

			Console.WriteLine($"  QR code:  {pngPath}");
			Console.WriteLine();

			// Try to auto-open the PNG with the platform image viewer so the
			// user can scan from screen. If it fails, no harm — they can open
			// the file manually using the path above, or fall back to the
			// ASCII QR below.
			TryOpenInImageViewer(pngPath);

			// Also print an ASCII QR as a fallback (for headless/SSH where the
			// PNG can't be auto-opened). repeatPerModule=2 makes each module
			// 4 chars wide × 2 chars tall — closer to square than 2×1 in
			// most terminal fonts. The tight 1× rendering looks nicer but
			// fails to scan in many terminals (e.g. VS Code's default font).
			var qrCode = new QRCoder.AsciiQRCode(qrData);
			var qrString = qrCode.GetGraphic(2, drawQuietZones: true);
			Console.WriteLine(qrString);
		}
		catch (Exception ex)
		{
			Console.WriteLine($"  (QR generation failed — {ex.Message})");
			Console.WriteLine($"  Connect manually: {url}");
		}
	}

	static void TryOpenInImageViewer(string path)
	{
		try
		{
			string fileName;
			string args;
			if (OperatingSystem.IsMacOS())
			{
				fileName = "open"; args = $"\"{path}\"";
			}
			else if (OperatingSystem.IsWindows())
			{
				fileName = "cmd"; args = $"/c start \"\" \"{path}\"";
			}
			else if (OperatingSystem.IsLinux())
			{
				fileName = "xdg-open"; args = $"\"{path}\"";
			}
			else { return; }

			var psi = new System.Diagnostics.ProcessStartInfo(fileName, args)
			{
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
			};
			using var _ = System.Diagnostics.Process.Start(psi);
		}
		catch
		{
			// Best effort — silently swallow if open command fails.
		}
	}
}
