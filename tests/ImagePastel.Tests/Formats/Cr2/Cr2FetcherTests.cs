// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

/// <summary>
/// The fetch of a sample into the cache, against a loopback server so that no test reaches the network.
/// Each test names its own environment variable, so tests that set it cannot race.
/// </summary>
[Trait("Format", "Cr2")]
public class Cr2FetcherTests
{
    private static readonly byte[] Content = { 9, 8, 7, 6, 5, 4, 3, 2, 1 };

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetFileAsync_HashMatches_CachesTheFileAndReturnsIt()
    {
        using LoopbackServer server = new(Content);
        string cache = NewCache();
        string variable = NewVariable("1");

        string path = await Cr2Corpus.GetFileAsync(Sample(server.Url, Sha256(Content)), cache, variable, CancellationToken);

        Assert.Equal(Content, await File.ReadAllBytesAsync(path, CancellationToken));
        Assert.Equal(cache, Path.GetDirectoryName(path));
    }

    [Fact]
    public async Task GetFileAsync_HashDiffers_FailsAndCachesNothing()
    {
        using LoopbackServer server = new(Content);
        string cache = NewCache();
        string variable = NewVariable("1");

        await Assert.ThrowsAsync<InvalidDataException>(() => Cr2Corpus.GetFileAsync(Sample(server.Url, Sha256(new byte[] { 1 })), cache, variable, CancellationToken));

        Assert.Empty(Directory.GetFiles(cache));
    }

    [Fact]
    public async Task GetFileAsync_NotCachedAndVariableUnset_Skips()
    {
        string variable = NewVariable(null);

        // Assert.Throws lets xUnit's skip exception through, so it is caught by hand. xUnit marks it by the
        // start of its message.
        Exception skip = null;
        try
        {
            await Cr2Corpus.GetFileAsync(Sample(UnusedUrl(), Sha256(Content)), NewCache(), variable, CancellationToken);
        }
        catch (Exception ex)
        {
            skip = ex;
        }

        Assert.NotNull(skip);
        Assert.StartsWith("$XunitDynamicSkip$", skip.Message, StringComparison.Ordinal);
    }

    // With CR2_CORPUS=1 a file that cannot be had is a failure, never a skip.
    [Fact]
    public async Task GetFileAsync_NotCachedAndVariableSet_FailsWhenTheDownloadFails()
    {
        string variable = NewVariable("1");

        await Assert.ThrowsAsync<HttpRequestException>(() => Cr2Corpus.GetFileAsync(Sample(UnusedUrl(), Sha256(Content)), NewCache(), variable, CancellationToken));
    }

    [Fact]
    public async Task GetFileAsync_AlreadyCached_NeedsNoVariableAndNoServer()
    {
        string cache = NewCache();
        Cr2Sample sample = Sample(UnusedUrl(), Sha256(Content));
        string cached = Path.Combine(cache, sample.CacheFileName);
        await File.WriteAllBytesAsync(cached, Content, CancellationToken);

        Assert.Equal(cached, await Cr2Corpus.GetFileAsync(sample, cache, NewVariable(null), CancellationToken));
    }

    private static Cr2Sample Sample(string url, string sha256) =>
        new("fake", "fake.cr2", "Fake", new Cr2Variant(Cr2Kind.Raw, false), Cr2Tier.Fetched, url, 0, sha256, "CC0-1.0", "nobody", null, string.Empty);

    private static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static string NewCache()
    {
        string directory = Path.Combine(TestEnvironment.CreateOutputDirectory("Cr2", nameof(Cr2FetcherTests)), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static string NewVariable(string value)
    {
        string name = "CR2_CORPUS_TEST_" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(name, value);
        return name;
    }

    private static int FreePort()
    {
        TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    // Nothing listens here, so a request is refused at once.
    private static string UnusedUrl() => $"http://127.0.0.1:{FreePort()}/sample.cr2";

    private sealed class LoopbackServer : IDisposable
    {
        private readonly HttpListener listener = new();

        public LoopbackServer(byte[] content)
        {
            int port = FreePort();
            this.Url = $"http://localhost:{port}/sample.cr2";
            this.listener.Prefixes.Add($"http://localhost:{port}/");
            this.listener.Start();
            _ = this.ServeAsync(content);
        }

        public string Url { get; }

        public void Dispose() => this.listener.Close();

        private async Task ServeAsync(byte[] content)
        {
            try
            {
                while (true)
                {
                    HttpListenerContext context = await this.listener.GetContextAsync();
                    context.Response.ContentLength64 = content.Length;
                    await context.Response.OutputStream.WriteAsync(content);
                    context.Response.Close();
                }
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                // The test ended and closed the listener.
            }
        }
    }
}
