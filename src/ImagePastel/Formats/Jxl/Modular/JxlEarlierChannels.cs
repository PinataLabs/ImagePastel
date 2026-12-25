// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Formats.Jxl.Modular;

/// <summary>
/// The finished channels of a stream, as the reference properties of later channels see them. It keeps what depends on a
/// finished channel only, so that it is found once and not for each later channel.
/// </summary>
/// <remarks>
/// Use one for each decode of a stream. The transforms change the samples only after all its channels are decoded.
/// </remarks>
internal sealed class JxlEarlierChannels
{
    // The last channel of each shape, but for the shape of the last channel so far.
    private readonly Dictionary<(int W, int H, int HShift, int VShift), JxlEarlierChannel> lastOfShape = new();
    private readonly JxlEarlierChannel[] channels;
    private int count;

    /// <summary>Initializes a new instance of the <see cref="JxlEarlierChannels"/> class.</summary>
    /// <param name="image">The image that the stream fills.</param>
    public JxlEarlierChannels(JxlModularImage image)
    {
        this.Image = image;
        this.channels = new JxlEarlierChannel[image.Channel.Count];
    }

    /// <summary>Gets the image that the stream fills.</summary>
    public JxlModularImage Image { get; }

    /// <summary>
    /// Finds the channels that <see cref="JxlModularPredict.PrecomputeReferences"/> uses, in its order: the nearest ones with
    /// the size and shifts of the channel.
    /// </summary>
    /// <param name="chan">The index of the channel.</param>
    /// <param name="sources">The channels to fill, empty or filled by this method. Those that do not exist become <see langword="null"/>.</param>
    public void FindSources(int chan, JxlEarlierChannel[] sources)
    {
        for (; this.count <= chan; this.count++)
        {
            JxlModularChannel channel = this.Image.Channel[this.count];
            JxlEarlierChannel previous = this.count > 0 ? this.channels[this.count - 1] : null;
            if (previous != null && Shape(previous.Channel) != Shape(channel))
            {
                this.lastOfShape[Shape(previous.Channel)] = previous;
                this.lastOfShape.TryGetValue(Shape(channel), out previous);
            }

            this.channels[this.count] = new JxlEarlierChannel(channel, previous);
        }

        JxlEarlierChannel source = this.channels[chan];
        if (sources.Length > 0 && sources[0] != null && sources[0] == source.Previous?.Previous)
        {
            // They are those of the channel before.
            Array.Copy(sources, 0, sources, 1, sources.Length - 1);
            sources[0] = source.Previous;
            return;
        }

        for (int i = 0; i < sources.Length; i++)
        {
            source = source?.Previous;
            sources[i] = source;
        }
    }

    private static (int W, int H, int HShift, int VShift) Shape(JxlModularChannel channel)
        => (channel.W, channel.H, channel.HShift, channel.VShift);
}
