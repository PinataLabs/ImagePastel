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

    // The attempts time out when the test says so, not after a time (#465).
    private readonly ManualDeadline deadline = new();

    [Fact]
    public async Task DownloadAsync_FirstAttemptTimesOut_RetriesAndCachesOnlyTheSecondBody()
    {
        using StallingHandler handler = new(stalledRequests: 1, this.deadline.Expire);
        string directory = CacheDirectory();

        await this.DownloadAsync(handler, directory, ContentSha256);

        Assert.Equal(2, handler.Requests);
        string path = TestDataDownloads.GetCachePath(directory, "file", ContentSha256);
        Assert.Equal(Content, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal(new[] { path }, Directory.GetFiles(directory, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task DownloadAsync_BothAttemptsTimeOut_FailsAndCachesNothing()
    {
        using StallingHandler handler = new(stalledRequests: int.MaxValue, this.deadline.Expire);
        string directory = CacheDirectory();

        await Assert.ThrowsAsync<TimeoutException>(() => this.DownloadAsync(handler, directory, ContentSha256));

        Assert.Equal(2, handler.Requests);
        Assert.Empty(Directory.GetFiles(directory, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task DownloadAsync_WrongHash_FailsWithoutARetry()
    {
        using StallingHandler handler = new(stalledRequests: 0, this.deadline.Expire);
        string directory = CacheDirectory();

        await Assert.ThrowsAsync<InvalidDataException>(() => this.DownloadAsync(handler, directory, new string('0', 64)));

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
            () => HangGuard.WaitAsync(TestDataDownloads.DownloadAsync(directory, "file", ContentSha256, "fake", Fetch, this.deadline, TestContext.Current.CancellationToken)));

        Assert.Equal(1, fetches);
        Assert.Empty(Directory.GetFiles(directory, "*", SearchOption.AllDirectories));
    }

    private async Task DownloadAsync(StallingHandler handler, string directory, string sha256)
    {
        using HttpClient http = new(handler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
        await HangGuard.WaitAsync(TestDataDownloads.DownloadAsync(
            directory,
            "file",
            sha256,
            "fake",
            (file, token) => TestDataDownloads.FetchAsync(http, "http://test.invalid/file", file, token),
            this.deadline,
            TestContext.Current.CancellationToken));
    }

    private static string CacheDirectory()
    {
        string directory = Path.Combine(TestEnvironment.CreateOutputDirectory("TestUtilities", nameof(TestDataDownloadsTests)), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    // Answers the headers at once, and for the first requests stops partway through the body and reports it.
    private sealed class StallingHandler(int stalledRequests, Action stalled) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Requests++;
            HttpContent content = this.Requests <= stalledRequests ? new StalledContent(stalled) : new ByteArrayContent(Content);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    private sealed class StalledContent(Action stalled) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext context)
            => this.SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext context, CancellationToken cancellationToken)
        {
            await stream.WriteAsync(Content.AsMemory(0, 3), cancellationToken);
            stalled();
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = Content.Length;
            return true;
        }
    }
}
