// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Jxl;
using PinataLabs.ImagePastel.Memory;
using PinataLabs.ImagePastel.Tests.TestUtilities;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jxl;

/// <summary>
/// Slice D14g: libjxl's OSS-Fuzz regression set (the inputs of libjxl <c>tools/djxl_fuzzer_test.cc</c>,
/// in <c>tests/Images/Input/Jxl/libjxl/oss-fuzz/</c>). Issue #112's rule: each input decodes, or throws
/// <see cref="InvalidImageContentException"/>, <see cref="InvalidMemoryOperationException"/> or
/// <see cref="OperationCanceledException"/>, within a budget of work, through <c>Image.Load</c> and
/// <c>Image.Identify</c>. The files are fed as stored: libjxl's fuzzer reads the last 4 bytes as fuzzer
/// flags, but stripping them changes no input's outcome class (D14 probe). <c>Image.Load</c> decodes the
/// inputs that <c>djxl</c> v0.12.0 decodes, and only those.
/// </summary>
[Trait("Format", "Jxl")]
public class JxlOssFuzzTests
{
    // The budget is the bytes that a call allocates, the sample planes included. It does not depend on the
    // speed of the machine, so the tests need no time limit (#491). The most that an input takes is 11 MB,
    // or 391 MB for the two that decode many frames before they fail.
    private const long MaxAllocatedBytes = 32L << 20;

    private const long MaxAllocatedBytesOfManyFrames = 512L << 20;

    private const string Prefix = "clusterfuzz-testcase-minimized-djxl_fuzzer-";

    // The inputs that djxl v0.12.0 decodes. It rejects the other 37.
    private static readonly string[] DjxlDecodes =
    {
        "5112097090961408",
        "5382562858532864",
        "5582808628723712",
        "5685623166468096",
        "5849986531721216",
        "6013780411154432",
        "6329817929220096",
    };

    // The inputs whose header has a preview (D14a). Before D14a, Identify and Load threw
    // NotSupportedException for each. Now each identifies, and Load rejects each, as djxl does.
    private static readonly string[] PreviewInputs =
    {
        "4816304719134720",
        "4848606801166336",
        "5381727462227968",
        "5467620336336896",
        "5914266367557632",
        "6355777170833408",
        "6735607318052864",
        "6748486320652288",
    };

    private static readonly string[] ManyFrames =
    {
        "6277573962760192",
        "6748486320652288",
    };

    private static string InputDirectory => Path.Combine(TestEnvironment.InputImagesDirectoryFullPath, "Jxl", "libjxl", "oss-fuzz");

    // The OSS-Fuzz test case IDs, which name the files.
    public static TheoryData<string> Inputs()
    {
        TheoryData<string> data = new();
        foreach (string file in Directory.GetFiles(InputDirectory).Select(Path.GetFileName).OrderBy(f => f, StringComparer.Ordinal))
        {
            Assert.StartsWith(Prefix, file, StringComparison.Ordinal);
            data.Add(file[Prefix.Length..]);
        }

        return data;
    }

    [Fact]
    public void Inputs_AreTheFortyFourFilesOfTheRegressionSet()
        => Assert.Equal(44, Inputs().Count);

    [Theory]
    [MemberData(nameof(Inputs))]
    public async Task Identify_DecodesOrThrowsAnAllowedExceptionWithinTheBudget(string id)
    {
        bool identified = await RunWithinTheBudget(id, (configuration, stream) =>
        {
            IImageInfo info = Image.Identify(configuration, stream);
            Assert.NotNull(info);
            return $"{info.Width}x{info.Height}";
        });

        Assert.True(identified || !PreviewInputs.Contains(id), $"{id} has a preview, which Identify skips");
    }

    [Theory]
    [MemberData(nameof(Inputs))]
    public async Task Load_DecodesOrThrowsAnAllowedExceptionWithinTheBudget(string id)
    {
        bool decoded = await RunWithinTheBudget(id, (configuration, stream) =>
        {
            using Image image = Image.Load(configuration, stream);
            return $"{image.Width}x{image.Height}, {image.Frames.Count} frames";
        });

        Assert.Equal(DjxlDecodes.Contains(id), decoded);
    }

    // Only the outcome: an async call can change threads, so the allocated bytes of one thread do not cover it.
    [Theory]
    [MemberData(nameof(Inputs))]
    public async Task LoadAsyncAndIdentifyAsync_CompleteOrThrowAnAllowedException(string id)
    {
        byte[] data = await File.ReadAllBytesAsync(Path.Combine(InputDirectory, Prefix + id), TestContext.Current.CancellationToken);
        Configuration configuration = CreateConfiguration();

        bool identified = await HangGuard.WaitAsync(Task.Run(
            () => Completes(async stream => Assert.NotNull(await Image.IdentifyAsync(configuration, stream, TestContext.Current.CancellationToken))),
            TestContext.Current.CancellationToken));
        bool decoded = await HangGuard.WaitAsync(Task.Run(
            () => Completes(async stream => (await Image.LoadAsync(configuration, stream, TestContext.Current.CancellationToken)).Dispose()),
            TestContext.Current.CancellationToken));

        Assert.True(identified || !PreviewInputs.Contains(id), $"{id} has a preview, which Identify skips");
        Assert.Equal(DjxlDecodes.Contains(id), decoded);

        async Task<bool> Completes(Func<Stream, Task> action)
        {
            using MemoryStream stream = new(data);
            try
            {
                await action(stream);
                return true;
            }
            catch (Exception ex) when (ex is InvalidImageContentException or InvalidMemoryOperationException)
            {
                return false;
            }
        }
    }

    // Returns true when the action completes, and false when it throws an allowed exception.
    private static async Task<bool> RunWithinTheBudget(string id, Func<Configuration, Stream, string> action)
    {
        byte[] data = await File.ReadAllBytesAsync(Path.Combine(InputDirectory, Prefix + id), TestContext.Current.CancellationToken);
        Configuration configuration = CreateConfiguration();

        (bool completed, string outcome, long allocated) = await HangGuard.WaitAsync(Task.Run(
            () =>
            {
                using MemoryStream stream = new(data);
                long before = GC.GetAllocatedBytesForCurrentThread();
                bool completed = false;
                string outcome;
                try
                {
                    outcome = action(configuration, stream);
                    completed = true;
                }
                catch (Exception ex) when (ex is InvalidImageContentException or InvalidMemoryOperationException or OperationCanceledException)
                {
                    outcome = $"{ex.GetType().Name}: {ex.Message}";
                }

                return (completed, outcome, GC.GetAllocatedBytesForCurrentThread() - before);
            },
            TestContext.Current.CancellationToken));

        TestContext.Current.TestOutputHelper?.WriteLine($"{outcome} ({allocated} bytes)");
        long budget = ManyFrames.Contains(id) ? MaxAllocatedBytesOfManyFrames : MaxAllocatedBytes;
        Assert.True(allocated <= budget, $"{id}: allocated {allocated} bytes, over the budget of {budget}");
        return completed;
    }

    private static Configuration CreateConfiguration()
    {
        // The allocator takes the sample planes from the managed heap, so the count of allocated bytes includes them.
        Configuration configuration = Configuration.CreateDefaultInstance();
        configuration.MemoryAllocator = new SimpleGcMemoryAllocator();
        configuration.ImageFormatsManager.SetDecoder(JxlFormat.Instance, new JxlDecoder());
        configuration.ImageFormatsManager.AddImageFormatDetector(new JxlImageFormatDetector());
        return configuration;
    }
}
