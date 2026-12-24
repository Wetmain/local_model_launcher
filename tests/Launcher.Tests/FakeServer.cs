using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Launcher.Tests;

/// <summary>
/// A tiny stand-in for llama-server used only by the integration tests. It listens on /health,
/// answers 503 for the first two probes, then 200; the root page always answers 200.
/// </summary>
internal static class FakeServer
{
    public static async Task RunAsync(string[] args)
    {
        var port = 0;
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--port" && int.TryParse(args[i + 1], out var parsed))
                port = parsed;
        }
        if (port <= 0) return;

        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        Console.WriteLine($"FAKE_SERVER_READY port={port} args={string.Join(' ', args)}");
        Console.Out.Flush();

        var healthCount = 0;
        while (true)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync();
            }
            catch (SocketException)
            {
                break;
            }
            _ = Task.Run(() => ServeAsync(client, () => Interlocked.Increment(ref healthCount)));
        }
    }

    private static async Task ServeAsync(TcpClient client, Func<int> nextHealthCount)
    {
        try
        {
            using (client)
            using (var stream = client.GetStream())
            {
                using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
                var requestLine = await reader.ReadLineAsync();
                if (string.IsNullOrEmpty(requestLine)) return;
                string? line;
                while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync()))
                {
                    // Drain headers.
                }

                var parts = requestLine.Split(' ');
                var path = parts.Length > 1 ? parts[1] : "/";
                var status = 200;
                var reason = "OK";
                var body = "ok";

                if (path.StartsWith("/health", StringComparison.Ordinal))
                {
                    if (nextHealthCount() <= 2)
                    {
                        status = 503;
                        reason = "Service Unavailable";
                        body = "loading model";
                    }
                    else
                    {
                        body = "{\"status\":\"ok\"}";
                    }
                }
                else if (path == "/")
                {
                    body = "<html><body>fake llama-server</body></html>";
                }
                else
                {
                    status = 404;
                    reason = "Not Found";
                    body = "not found";
                }

                var bodyBytes = Encoding.UTF8.GetBytes(body);
                var headers = $"HTTP/1.1 {status} {reason}\r\n" +
                              "Content-Type: text/plain; charset=utf-8\r\n" +
                              $"Content-Length: {bodyBytes.Length}\r\n" +
                              "Connection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(headers));
                await stream.WriteAsync(bodyBytes);
                await stream.FlushAsync();
            }
        }
        catch
        {
            // The parent test kills the process at the end; a broken socket is expected then.
        }
    }
}
