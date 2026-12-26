// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using PinataLabs.ImagePastel.Formats.Jxl.Modular;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jxl;

[Trait("Format", "Jxl")]
public class JxlTreeSamplesTests
{
    // Each growth copies every sample so far, so growing for each channel takes time that is quadratic in the
    // number of channels. The spare room is limited too, as the samples take most of the memory of an encode.
    [Fact]
    public void PrepareForSamples_ManyChannels_GrowsRarelyWithLittleSpareRoom()
    {
        const int channels = 200;
        const int samplesPerChannel = 100;
        JxlModularOptions options = new();
        JxlTreeSamples samples = new();
        samples.SetPredictor(JxlPredictor.Variable, options.WpTreeMode);
        samples.SetProperties(new List<uint> { (uint)JxlModularPredict.GradientProp }, options.WpTreeMode);
        samples.PreQuantizeProperties(default, new List<JxlModularMultiplierInfo>(), new List<uint> { 1 }, new List<uint> { 1 }, new List<int> { 0 }, new List<int> { 0 }, options.MaxPropertyValues);

        Random random = new(1);
        int[] properties = new int[JxlModularPredict.NumNonrefProperties];
        long[] predictions = new long[JxlModularPredict.NumModularPredictors];
        int growths = 0;
        int capacity = 0;
        for (int c = 0; c < channels; c++)
        {
            samples.PrepareForSamples(samplesPerChannel, CancellationToken.None);
            List<JxlTreeSamples.ResidualToken> tokens = samples.RTokens(0);
            Assert.InRange(tokens.Capacity, tokens.Count + samplesPerChannel, (tokens.Count + samplesPerChannel) * 5 / 4);
            if (tokens.Capacity != capacity)
            {
                growths++;
                capacity = tokens.Capacity;
            }

            for (int i = 0; i < samplesPerChannel; i++)
            {
                for (int p = 0; p < predictions.Length; p++)
                {
                    predictions[p] = random.Next(1 << 20);
                }

                samples.AddSample(0, properties, predictions);
            }
        }

        // Equal samples are merged, so the random predictions have to make them differ.
        Assert.Equal(channels * samplesPerChannel, samples.NumDistinctSamples);
        Assert.InRange(growths, 1, 30);
    }
}
