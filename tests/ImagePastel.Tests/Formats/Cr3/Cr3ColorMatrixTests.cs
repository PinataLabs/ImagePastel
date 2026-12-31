// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using PinataLabs.ImagePastel.Formats.Canon;
using PinataLabs.ImagePastel.Formats.Raw;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr3;

/// <summary>
/// Checks the choice of colour matrix for each CR3 model.
/// </summary>
[Trait("Format", "Cr3")]
public class Cr3ColorMatrixTests
{
    // The source each of the corpus samples gets, by Exif Model. A model absent here gets the average.
    private static readonly Dictionary<string, CanonColorMatrixSource> SampleSources = new()
    {
        ["eos-r-raw"] = CanonColorMatrixSource.Model,
        ["eos-r-craw"] = CanonColorMatrixSource.Model,
        ["eos-r-dpr-craw"] = CanonColorMatrixSource.Model,
        ["eos-r5-dpr-raw"] = CanonColorMatrixSource.Model,
        ["eos-r5-mark-ii-raw"] = CanonColorMatrixSource.Model,
        ["eos-r5-mark-ii-craw"] = CanonColorMatrixSource.Model,
        ["eos-r6-raw"] = CanonColorMatrixSource.Model,
        ["eos-r6-craw"] = CanonColorMatrixSource.Model,
        ["eos-r8-hdr-raw"] = CanonColorMatrixSource.SensorSibling,
        ["eos-r8-hdr-craw"] = CanonColorMatrixSource.SensorSibling,
    };

    public static TheoryData<string> AllIds => Cr3Corpus.Ids();

    [Theory]
    [InlineData("Canon EOS R", "EOS R", "Model")]
    [InlineData("Canon EOS RP", "EOS RP", "Model")]
    [InlineData("Canon EOS R5", "EOS R5", "Model")]
    [InlineData("Canon EOS R5m2", "EOS R5m2", "Model")]
    [InlineData("Canon EOS R5 Mark II", "EOS R5m2", "Model")]
    [InlineData("Canon EOS R6", "EOS R6", "Model")]
    [InlineData("Canon EOS R6m2", "EOS R6m2", "Model")]
    [InlineData("Canon EOS R6 Mark II", "EOS R6m2", "Model")]
    [InlineData("Canon EOS R10", "EOS R10", "Model")]
    [InlineData("Canon EOS 200D II", "EOS 200D II", "Model")]
    [InlineData("Canon EOS 250D", "EOS 200D II", "Model")]
    [InlineData("Canon EOS Rebel SL3", "EOS 200D II", "Model")]
    [InlineData("Canon EOS Kiss X10", "EOS 200D II", "Model")]
    [InlineData("Canon EOS R8", "EOS R6m2", "SensorSibling")]
    [InlineData("Canon EOS R50", "EOS R10", "SensorSibling")]
    [InlineData("Canon EOS R5 C", "EOS R5", "SensorSibling")]
    public void Resolve_NamedModel_UsesTheTableEntryOrItsSibling(string exifModel, string tableModel, string expectedName)
    {
        RawColorMatrix matrix = CanonColorMatrices.Cr3.Resolve(exifModel, out CanonColorMatrixSource source);

        Assert.Equal(Enum.Parse<CanonColorMatrixSource>(expectedName), source);
        Assert.True(CanonColorMatrices.Cr3.TryGet(tableModel, out RawColorMatrix entry));
        Assert.Equal(entry.ToRowMajor(), matrix.ToRowMajor());
    }

    // The M50 is the EOS Kiss M in Japan: https://global.canon/en/c-museum/product/dslr874.html. Its Mark II is the
    // EOS Kiss M2 there: https://global.canon/en/c-museum/product/dslr897.html.
    [Theory]
    [InlineData("Canon EOS M50")]
    [InlineData("Canon EOS Kiss M")]
    [InlineData("Canon EOS M50 Mark II")]
    [InlineData("Canon EOS Kiss M2")]
    [InlineData("Canon EOS-1D X Mark III")]
    [InlineData("Canon EOS R6 Mark III")]
    [InlineData("Canon EOS R8 Mark II")]
    [InlineData("Canon EOS R50 V")]
    [InlineData("Canon PowerShot SX70 HS")]
    [InlineData("Canon PowerShot V1")]
    [InlineData("")]
    [InlineData(null)]
    public void Resolve_ModelWithoutAMatrix_UsesTheFlaggedCr3Average(string exifModel)
    {
        RawColorMatrix matrix = CanonColorMatrices.Cr3.Resolve(exifModel, out CanonColorMatrixSource source);

        Assert.Equal(CanonColorMatrixSource.Average, source);
        Assert.Equal(CanonColorMatrices.Cr3.Average.ToRowMajor(), matrix.ToRowMajor());
    }

    [Theory]
    [MemberData(nameof(AllIds))]
    public void Sample_ExiftoolModel_GetsItsRecordedSource(string id)
    {
        string model = Cr3Corpus.LoadExpected(Cr3Corpus.Get(id)).Values.Model;

        CanonColorMatrices.Cr3.Resolve(model, out CanonColorMatrixSource source);

        Assert.Equal(SampleSources.GetValueOrDefault(id, CanonColorMatrixSource.Average), source);
    }
}
