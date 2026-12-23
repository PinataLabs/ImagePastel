// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.TestUtilities;

/// <summary>
/// Downloads test data into a cache. A file is checked against its sha256 before it lands there and is never
/// re-hashed afterwards, so the sha256 is part of its path: a re-pinned file cannot reuse stale bytes.
/// <c>build/cr2-corpus.py</c> builds the same path.
/// </summary>
internal static class TestDataDownloads
{
    private const int Attempts = 2;

    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromMinutes(10);

    // Each attempt brings its own deadline: HttpClient.Timeout stops at the response headers here.
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    private static readonly ConcurrentDictionary<string, Lazy<Task<string>>> InFlightDownloads = new(StringComparer.OrdinalIgnoreCase);

    public static string GetCachePath(string directory, string fileName, string sha256) => Path.Combine(directory, sha256, fileName);

    public static async Task<string> GetOrDownloadAsync(string directory, string fileName, string url, string sha256, string requiredVariable, CancellationToken cancellationToken)
    {
        string path = GetCachePath(directory, fileName, sha256);
        if (File.Exists(path))
        {
            return path;
        }

        if (Environment.GetEnvironmentVariable(requiredVariable) != "1")
        {
            Assert.Skip($"Test data is not cached ({Path.GetFileName(path)}). Set {requiredVariable}=1 to download it.");
        }

        return await DownloadAsync(directory, fileName, sha256, url, (file, token) => FetchAsync(Http, url, file, token), TimeProvider.System, cancellationToken);
    }

    internal static async Task<string> DownloadAsync(string directory, string fileName, string sha256, string source, Func<Stream, CancellationToken, Task> fetch, TimeProvider timeProvider, CancellationToken waitCancellationToken)
    {
        string path = GetCachePath(directory, fileName, sha256);
        Lazy<Task<string>> download = InFlightDownloads.GetOrAdd(path, _ => new Lazy<Task<string>>(() => DownloadOnceAsync(path, sha256, source, fetch, timeProvider)));
        try
        {
            return await download.Value.WaitAsync(waitCancellationToken);
        }
        finally
        {
            if (download.Value.IsCompleted)
            {
                InFlightDownloads.TryRemove(new KeyValuePair<string, Lazy<Task<string>>>(path, download));
            }
        }
    }

    public static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken)
    {
        await using FileStream stream = File.OpenRead(path);
        byte[] hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexStringLower(hash);
    }

    private static async Task<string> DownloadOnceAsync(string path, string sha256, string source, Func<Stream, CancellationToken, Task> fetch, TimeProvider timeProvider)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await FetchWithRetryAsync(temp, source, fetch, timeProvider);

            string actual = await ComputeSha256Async(temp, CancellationToken.None);
            if (!string.Equals(actual, sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Downloaded {source} has sha256 {actual}, expected {sha256}.");
            }

            MoveUnlessAlreadyCached(temp, path);
            return path;
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    private static async Task FetchWithRetryAsync(string temp, string source, Func<Stream, CancellationToken, Task> fetch, TimeProvider timeProvider)
    {
        for (int attempt = 1; ; attempt++)
        {
            using CancellationTokenSource deadline = new(AttemptTimeout, timeProvider);
            try
            {
                await using FileStream file = File.Create(temp);
                await fetch(file, deadline.Token);
                return;
            }
            catch (OperationCanceledException ex) when (deadline.IsCancellationRequested)
            {
                if (attempt == Attempts)
                {
                    throw new TimeoutException($"Downloading {source} timed out {Attempts} times, after {AttemptTimeout} each.", ex);
                }
            }
        }
    }

    private static void MoveUnlessAlreadyCached(string temp, string path)
    {
        try
        {
            File.Move(temp, path, overwrite: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && File.Exists(path))
        {
        }
    }

    internal static async Task FetchAsync(HttpClient http, string url, Stream file, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        await response.Content.CopyToAsync(file, cancellationToken);
    }
}
