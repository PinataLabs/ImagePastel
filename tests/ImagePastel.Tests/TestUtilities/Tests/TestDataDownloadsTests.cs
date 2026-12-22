// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.TestUtilities.Tests;

public class TestDataDownloadsTests
{
    private static readonly byte[] Content = { 1, 2, 3, 4, 5, 6, 7, 8 };

    private static readonly string ContentSha256 = Convert.ToHexStringLower(SHA256.HashData(Content));

    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(3);

    [Fact]
    public async Task DownloadAsync_FirstAttemptTimesOut_RetriesAndCachesOnlyTheSecondBody()
    {
        using StallingHandler handler = new(stalledRequests: 1);
        string directory = CacheDirectory();

        await DownloadAsync(handler, directory, ContentSha256);

        Assert.Equal(2, handler.Requests);
        string path = TestDataDownloads.GetCachePath(directory, "file", ContentSha256);
        Assert.Equal(Content, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal(new[] { path }, Directory.GetFiles(directory, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task DownloadAsync_BothAttemptsTimeOut_FailsAndCachesNothing()
    {
        using StallingHandler handler = new(stalledRequests: int.MaxValue);
        string directory = CacheDirectory();

        await Assert.ThrowsAsync<TimeoutException>(() => DownloadAsync(handler, directory, ContentSha256));

        Assert.Equal(2, handler.Requests);
        Assert.Empty(Directory.GetFiles(directory, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task DownloadAsync_WrongHash_FailsWithoutARetry()
    {
        using StallingHandler handler = new(stalledRequests: 0);
        string directory = CacheDirectory();

        await Assert.ThrowsAsync<InvalidDataException>(() => DownloadAsync(handler, directory, new string('0', 64)));

        Assert.Equal(1, handler.Requests);
        Assert.Empty(Directory.GetFiles(directory, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task DownloadAsync_Cancelled_IsNotRetried()
    {
        int fetches = 0;
        string directory = CacheDirectory();
        Task Fetch(Stream file, CancellationToken token)
        {
            fetches++;
            return Task.FromCanceled(new CancellationToken(canceled: true));
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => TestDataDownloads.DownloadAsync(directory, "file", ContentSha256, "fake", Fetch, AttemptTimeout, TestContext.Current.CancellationToken));

        Assert.Equal(1, fetches);
        Assert.Empty(Directory.GetFiles(directory, "*", SearchOption.AllDirectories));
    }

    // The wait is bounded so that a download without a timeout fails the test rather than hanging it.
    private static async Task DownloadAsync(StallingHandler handler, string directory, string sha256)
    {
        using HttpClient http = new(handler, disposeHandler: false);
        using CancellationTokenSource wait = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        wait.CancelAfter(TimeSpan.FromSeconds(30));
        await TestDataDownloads.DownloadAsync(
            directory,
            "file",
            sha256,
            "fake",
            (file, token) => TestDataDownloads.FetchAsync(http, "http://test.invalid/file", file, token),
            AttemptTimeout,
            wait.Token);
    }

    private static string CacheDirectory()
    {
        string directory = Path.Combine(TestEnvironment.CreateOutputDirectory("TestUtilities", nameof(TestDataDownloadsTests)), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    // Answers the headers at once, and for the first requests stops halfway through the body.
    private sealed class StallingHandler(int stalledRequests) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Requests++;
            HttpContent content = this.Requests <= stalledRequests ? new StalledContent() : new ByteArrayContent(Content);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    private sealed class StalledContent : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext context)
            => this.SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext context, CancellationToken cancellationToken)
        {
            await stream.WriteAsync(Content.AsMemory(0, 3), cancellationToken);
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = Content.Length;
            return true;
        }
    }
}
