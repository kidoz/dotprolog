using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace DotProlog.Packages.Tests;

public sealed class ArchiveDownloadTests
{
    private const string Body = "archive bytes";

    [Theory]
    [InlineData("success", 1, null)]
    [InlineData("relative", 2, null)]
    [InlineData("other-host", 2, null)]
    [InlineData("scheme-relative", 2, null)]
    [InlineData("downgrade", 1, "HTTPS")]
    [InlineData("other-scheme", 1, "HTTPS")]
    [InlineData("missing-location", 1, "Location")]
    [InlineData("loop", 6, "redirect")]
    public async Task HTTPS_downloads_follow_at_most_five_redirects_that_stay_on_HTTPS(
        string mode,
        int expectedRequests,
        string? failure
    )
    {
        var path = Path.Combine(Path.GetTempPath(), "propack-download-" + Guid.NewGuid().ToString("N"));
        try
        {
            var requests = await WithServer(
                mode,
                async (uri, handler) =>
                {
                    if (failure is null)
                    {
                        await PackageFiles.DownloadArchive(uri, path, handler);
                        Assert.Equal(Body, await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
                    }
                    else
                    {
                        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
                            PackageFiles.DownloadArchive(uri, path, handler)
                        );
                        Assert.Contains(failure, error.Message, StringComparison.Ordinal);
                        Assert.False(File.Exists(path));
                    }
                }
            );
            Assert.Equal(expectedRequests, requests.Count);
            Assert.StartsWith("GET /package.zip ", requests[0], StringComparison.Ordinal);
            if (mode == "relative" || mode == "other-host" || mode == "scheme-relative")
                Assert.StartsWith("GET /final.zip ", requests[1], StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task A_handler_supplied_by_the_caller_stays_usable_after_a_download()
    {
        var path = Path.Combine(Path.GetTempPath(), "propack-download-" + Guid.NewGuid().ToString("N"));
        try
        {
            var requests = await WithServer(
                "success",
                async (uri, handler) =>
                {
                    await PackageFiles.DownloadArchive(uri, path, handler);
                    await PackageFiles.DownloadArchive(uri, path, handler);
                }
            );
            Assert.Equal(2, requests.Count);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task A_handler_that_follows_redirects_by_itself_is_refused()
    {
        // Nothing is requested: the refusal comes before the first hop, so no host is needed.
        using var handler = new HttpClientHandler { AllowAutoRedirect = true };

        var error = await Assert.ThrowsAsync<ArgumentException>(() =>
            PackageFiles.DownloadArchive(
                new Uri("https://127.0.0.1:1/package.zip"),
                Path.Combine(Path.GetTempPath(), "propack-unreachable.zip"),
                handler
            )
        );

        Assert.Contains("automatic redirects", error.Message, StringComparison.Ordinal);
    }

    private static async Task<List<string>> WithServer(string mode, Func<Uri, HttpClientHandler, Task> action)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(1));
        const string password = "propack-test";
        using var serverCertificate = X509CertificateLoader.LoadPkcs12(
            certificate.Export(X509ContentType.Pfx, password),
            password,
            X509KeyStorageFlags.Exportable
        );
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        stop.CancelAfter(TimeSpan.FromSeconds(15));
        var requests = new List<string>();
        var server = Serve();
        try
        {
            // The download follows redirects itself and leaves a supplied handler's settings alone.
            using var handler = new HttpClientHandler
            {
                UseProxy = false,
                AllowAutoRedirect = false,
                ServerCertificateCustomValidationCallback = (_, presented, _, _) =>
                    presented?.Thumbprint == serverCertificate.Thumbprint,
            };
            await action(new Uri($"https://127.0.0.1:{port}/package.zip"), handler);
            return requests;
        }
        finally
        {
            await stop.CancelAsync();
            await server;
        }

        async Task Serve()
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    using var client = await listener.AcceptTcpClientAsync(stop.Token);
                    using var tls = new SslStream(client.GetStream());
                    await tls.AuthenticateAsServerAsync(
                        new SslServerAuthenticationOptions { ServerCertificate = serverCertificate },
                        stop.Token
                    );
                    using var reader = new StreamReader(tls, Encoding.ASCII, leaveOpen: true);
                    var line = await reader.ReadLineAsync(stop.Token) ?? "";
                    while (await reader.ReadLineAsync(stop.Token) is { Length: > 0 }) { }
                    var count = requests.Count + 1;
                    requests.Add(line);
                    var redirect = mode == "loop" || (count == 1 && mode != "success");
                    var location = mode switch
                    {
                        "relative" => "final.zip",
                        "other-host" => $"https://localhost:{port}/final.zip",
                        "scheme-relative" => $"//127.0.0.1:{port}/final.zip",
                        "downgrade" => $"http://127.0.0.1:{port}/final.zip",
                        "other-scheme" => "ftp://127.0.0.1/final.zip",
                        "loop" => $"https://127.0.0.1:{port}/hop-{count}.zip",
                        _ => null,
                    };
                    var response = redirect
                        ? "HTTP/1.1 302 Found\r\n"
                            + (location is null ? "" : $"Location: {location}\r\n")
                            + "Content-Length: 0\r\nConnection: close\r\n\r\n"
                        : $"HTTP/1.1 200 OK\r\nContent-Length: {Body.Length}\r\nConnection: close\r\n\r\n{Body}";
                    await tls.WriteAsync(Encoding.ASCII.GetBytes(response), stop.Token);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        }
    }
}
