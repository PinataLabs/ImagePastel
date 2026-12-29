// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Cr3;
using PinataLabs.ImagePastel.Tests.TestUtilities;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr3;

[Trait("Format", "Cr3")]
public class Cr3DetectionTests
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static TheoryData<string> AllIds => Cr3Corpus.Ids();

    [Theory]
    [MemberData(nameof(AllIds))]
    public async Task DetectFormat_Sample_IsCr3AmongTheDefaultFormats(string id)
    {
        string path = await Cr3Corpus.GetFileAsync(Cr3Corpus.Get(id), CancellationToken);
        using FileStream stream = File.OpenRead(path);

        Assert.Same(Cr3Format.Instance, Image.DetectFormat(Configuration.CreateDefaultInstance(), stream));
    }

    [Fact]
    public void Detector_EveryOtherTestImage_IsNotCr3()
    {
        var detector = new Cr3ImageFormatDetector();
        string[] files = Directory.GetFiles(TestEnvironment.InputImagesDirectoryFullPath, "*", SearchOption.AllDirectories)
            .Where(f => !f.StartsWith(Cr3Corpus.DirectoryPath, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Assert.NotEmpty(files);

        byte[] header = new byte[12];
        Assert.All(files, path =>
        {
            using FileStream stream = File.OpenRead(path);
            int length = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
            Assert.Null(detector.DetectFormat(header.AsSpan(0, length)));
        });
    }

    [Theory]
    [InlineData("\0\0\0\u0018ftypcrx")]
    [InlineData("\0\0\0\u0018ftypisom")]
    [InlineData("\0\0\0\u0018ftypheic")]
    [InlineData("\0\0\0\u001cftypavif")]
    [InlineData("\0\0\0\u0018ftypmp42")]
    [InlineData("\0\0\0\u0014ftypjxl ")]
    [InlineData("\0\0\0\u000cjP  \r\n\u0087\n")]
    [InlineData("\0\0\0\u0018ftypcr3 ")]
    [InlineData("\0\0\0\u0018moovcrx ")]
    [InlineData("\0\0\0\u000cJXL \r\n\u0087\n")]
    public void Detector_OtherHeader_IsNotCr3(string header)
        => Assert.Null(new Cr3ImageFormatDetector().DetectFormat(header.Select(c => (byte)c).ToArray()));
}
