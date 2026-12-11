using System.Net;
using System.Net.Sockets;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace Photino.NET.Server.Tests;

[TestClass]
public class StaticFileServerTests
{
    [TestMethod]
    public async Task UnstartedServersReserveDistinctPortsAndReleaseOnDisposal()
    {
        var startPort = 24000 + Environment.Version.Major * 100;
        await using var first = PhotinoServer.CreateStaticFileServer([], startPort, 99, ".", out var firstUrl);
        string secondUrl;
        await using (var second = PhotinoServer.CreateStaticFileServer([], startPort, 99, ".", out secondUrl))
            Assert.AreNotEqual(firstUrl, secondUrl);
        await using var replacement = PhotinoServer.CreateStaticFileServer([], new Uri(secondUrl).Port, 0, ".", out var reused);
        Assert.AreEqual(secondUrl, reused);
    }

    [TestMethod]
    public void OccupiedSinglePortExhaustsRange()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Assert.ThrowsExactly<InvalidOperationException>(() =>
            PhotinoServer.CreateStaticFileServer([], port, 0, "wwwroot", out _));
    }

    [TestMethod]
    [DataRow(0, 0)]
    [DataRow(65536, 1)]
    [DataRow(8000, -1)]
    public void InvalidRangesAreRejected(int port, int range)
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            PhotinoServer.CreateStaticFileServer([], port, range, "wwwroot", out _));
    }

    [TestMethod]
    public async Task ServesPhysicalIndexWithoutAnEmbeddedManifest()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "index.html"), "Photino index");
            await using var app = PhotinoServer.CreateStaticFileServer([], 18000, 100, root.FullName, out var url);
            await app.StartAsync();
            using var client = new HttpClient();
            Assert.AreEqual("Photino index", await client.GetStringAsync(url));
            await app.StopAsync();
        }
        finally { root.Delete(true); }
    }
}
