using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Server.Kestrel.Transport.Sockets;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Reflection;

namespace Photino.NET.Server;

/// <summary>
/// The PhotinoServer class enables users to host their web projects in
/// a static, local file server to prevent CORS and other issues.
/// </summary>
public class PhotinoServer
{
    public static WebApplication CreateStaticFileServer(
        string[] args,
        out string baseUrl)
    {
        return CreateStaticFileServer(
            args,
            startPort: 8000,
            portRange: 100,
            webRootFolder: "wwwroot",
            out baseUrl);
    }

    public static WebApplication CreateStaticFileServer(
        string[] args,
        int startPort,
        int portRange,
        string webRootFolder,
        out string baseUrl)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(startPort, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(startPort, IPEndPoint.MaxPort);
        ArgumentOutOfRangeException.ThrowIfNegative(portRange);
        var lastPort = startPort + Math.Min(portRange, IPEndPoint.MaxPort - startPort);
        var builder = WebApplication
            .CreateBuilder(new WebApplicationOptions()
            {
                Args = args,
                WebRootPath = webRootFolder
            });

        var assembly = Assembly.GetEntryAssembly();
        if (assembly?.GetManifestResourceInfo("Microsoft.Extensions.FileProviders.Embedded.Manifest.xml") != null)
        {
            var embeddedRoot = $"Resources/{webRootFolder}";
            var embedded = new ManifestEmbeddedFileProvider(assembly);
            if (embedded.GetDirectoryContents(embeddedRoot).Exists)
                builder.Environment.WebRootFileProvider = new CompositeFileProvider(
                    builder.Environment.WebRootFileProvider, new ManifestEmbeddedFileProvider(assembly, embeddedRoot));
        }

        var reservation = new LoopbackReservation();
        try
        {
            var port = reservation.Bind(startPort, lastPort);
            baseUrl = $"http://localhost:{port}";
            builder.WebHost.UseUrls(baseUrl);
            builder.Services.AddSingleton(_ => reservation);
            builder.Services.Configure<SocketTransportOptions>(options =>
                options.CreateBoundListenSocket = reservation.TakeSocket);

            var app = builder.Build();
            // Resolve through DI so disposal also releases sockets if StartAsync was never called.
            app.Services.GetRequiredService<LoopbackReservation>();
            app.UseDefaultFiles();
            app.UseStaticFiles(new StaticFileOptions { DefaultContentType = "text/plain" });
            return app;
        }
        catch
        {
            reservation.Dispose();
            throw;
        }
    }

    private sealed class LoopbackReservation : IDisposable
    {
        private readonly Dictionary<EndPoint, Socket> _sockets = new();

        public int Bind(int first, int last)
        {
            for (var port = first; port <= last; port++)
            {
                try
                {
                    if (Socket.OSSupportsIPv4) Reserve(IPAddress.Loopback, port);
                    if (Socket.OSSupportsIPv6) Reserve(IPAddress.IPv6Loopback, port);
                    return port;
                }
                catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
                {
                    Dispose();
                }
            }
            throw new InvalidOperationException($"No open port in the range {first} through {last}.");
        }

        private void Reserve(IPAddress address, int port)
        {
            var endpoint = new IPEndPoint(address, port);
            var socket = SocketTransportOptions.CreateDefaultBoundListenSocket(endpoint);
            _sockets.Add(endpoint, socket);
            socket.Listen();
        }

        public Socket TakeSocket(EndPoint endpoint)
        {
            lock (_sockets)
                return _sockets.Remove(endpoint, out var socket)
                    ? socket : SocketTransportOptions.CreateDefaultBoundListenSocket(endpoint);
        }

        public void Dispose()
        {
            lock (_sockets)
            {
                foreach (var socket in _sockets.Values) socket.Dispose();
                _sockets.Clear();
            }
        }
    }
}
