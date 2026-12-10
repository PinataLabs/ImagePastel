// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000.Color;

/// <summary>
/// Decides, from a file's colour boxes and its component count alone, which channels are colour and which is
/// opacity, and what colour space the colour channels are in. The samples play no part, so
/// <c>Identify</c> uses it too.
/// </summary>
internal sealed class Jpeg2000ColorLayout
{
    private const uint Cmyk = 12;
    private const uint SRgb = 16;
    private const uint Grayscale = 17;
    private const uint SYcc = 18;

    private Jpeg2000ColorLayout(
        Source[] channels,
        int[] colorChannels,
        int opacityChannel,
        bool isPremultiplied,
        Jpeg2000ColorKind kind,
        IccProfile profile)
    {
        this.Channels = channels;
        this.ColorChannels = colorChannels;
        this.OpacityChannel = opacityChannel;
        this.IsPremultiplied = isPremultiplied;
        this.Kind = kind;
        this.Profile = profile;
    }

    /// <summary>Gets every channel: a component, or a component through a palette column.</summary>
    public Source[] Channels { get; }

    /// <summary>Gets the indices into <see cref="Channels"/> of the colour channels, in the colour space's order.</summary>
    public int[] ColorChannels { get; }

    /// <summary>Gets the index into <see cref="Channels"/> of the opacity channel, or -1.</summary>
    public int OpacityChannel { get; }

    /// <summary>Gets a value indicating whether the colour channels are premultiplied by the opacity channel.</summary>
    public bool IsPremultiplied { get; }

    /// <summary>Gets the colour space the colour channels are in, which is never <see cref="Jpeg2000ColorKind.Unknown"/>.</summary>
    public Jpeg2000ColorKind Kind { get; }

    /// <summary>Gets the valid ICC profile that the chosen colour specification holds, or <see langword="null"/>.</summary>
    public IccProfile Profile { get; }

    /// <summary>Gets a value indicating whether the image is grey.</summary>
    public bool IsGray => this.Kind == Jpeg2000ColorKind.Gray;

    /// <summary>Gets a value indicating whether the image has an opacity channel.</summary>
    public bool HasAlpha => this.OpacityChannel >= 0;

    /// <summary>Gets the number of channels the image has before colour conversion: its colour channels and its opacity channel.</summary>
    public int UsedChannelCount => this.ColorChannels.Length + (this.HasAlpha ? 1 : 0);

    /// <summary>Works out the layout of an image with this many components.</summary>
    /// <param name="metadata">The colour boxes.</param>
    /// <param name="componentCount">The number of codestream components.</param>
    /// <returns>The layout.</returns>
    /// <exception cref="InvalidImageContentException">A component mapping names a component the codestream does not have.</exception>
    public static Jpeg2000ColorLayout Create(Jpeg2000ColorMetadata metadata, int componentCount)
    {
        Source[] channels = GetChannels(metadata, componentCount);
        (Jpeg2000ColorKind kind, IccProfile profile) = SelectColor(metadata);

        int[] color = null;
        int opacity = -1;
        bool premultiplied = false;
        if (metadata.ChannelDefinitions.Count > 0)
        {
            color = FromDefinitions(metadata.ChannelDefinitions, channels.Length, ref kind, out opacity, out premultiplied);
        }

        if (color is null)
        {
            kind = ResolveKind(kind, channels.Length);
            int count = kind == Jpeg2000ColorKind.Gray ? 1 : kind == Jpeg2000ColorKind.Cmyk ? 4 : 3;
            color = new int[count];
            for (int i = 0; i < count; i++)
            {
                color[i] = i;
            }

            opacity = channels.Length > count ? count : -1;
            premultiplied = false;
        }

        return new Jpeg2000ColorLayout(channels, color, opacity, premultiplied, kind, profile);
    }

    private static Source[] GetChannels(Jpeg2000ColorMetadata metadata, int componentCount)
    {
        List<Source> channels = [];
        Jpeg2000Palette palette = metadata.Palette;
        if (metadata.ComponentMappings.Count > 0)
        {
            foreach (Jpeg2000ComponentMapping mapping in metadata.ComponentMappings)
            {
                if (mapping.Component >= componentCount)
                {
                    throw new InvalidImageContentException("A component mapping names a component that the codestream does not have.");
                }

                channels.Add(new Source(mapping.Component, mapping.IsPaletteMapped ? mapping.PaletteColumn : -1));
            }
        }
        else if (palette is not null && componentCount > 0)
        {
            for (int column = 0; column < palette.ColumnCount; column++)
            {
                channels.Add(new Source(0, column));
            }
        }
        else
        {
            for (int c = 0; c < componentCount; c++)
            {
                channels.Add(new Source(c, -1));
            }
        }

        if (channels.Count == 0)
        {
            throw new InvalidImageContentException("The image has no channels.");
        }

        return channels.ToArray();
    }

    // JPX readers pick the colour specification with the highest precedence that they can use; ties keep file order.
    private static (Jpeg2000ColorKind Kind, IccProfile Profile) SelectColor(Jpeg2000ColorMetadata metadata)
    {
        IReadOnlyList<Jpeg2000ColorSpecification> specifications = metadata.ColorSpecifications;
        bool[] tried = new bool[specifications.Count];
        for (int round = 0; round < specifications.Count; round++)
        {
            int best = -1;
            for (int i = 0; i < specifications.Count; i++)
            {
                if (!tried[i] && (best < 0 || specifications[i].Precedence > specifications[best].Precedence))
                {
                    best = i;
                }
            }

            tried[best] = true;
            Jpeg2000ColorSpecification specification = specifications[best];
            switch (specification.Method)
            {
                case Jpeg2000ColorMethod.Enumerated:
                    Jpeg2000ColorKind kind = EnumeratedKind(specification.EnumeratedColorSpace);
                    if (kind != Jpeg2000ColorKind.Unknown)
                    {
                        return (kind, null);
                    }

                    break;
                case Jpeg2000ColorMethod.RestrictedIcc:
                case Jpeg2000ColorMethod.AnyIcc:
                    IccProfile profile = new(specification.Data.ToArray());
                    if (profile.CheckIsValid())
                    {
                        return (profile.DataColorSpace switch
                        {
                            IccColorSpaceType.Gray => Jpeg2000ColorKind.Gray,
                            IccColorSpaceType.Rgb => Jpeg2000ColorKind.Rgb,
                            IccColorSpaceType.Cmyk => Jpeg2000ColorKind.Cmyk,
                            _ => Jpeg2000ColorKind.Unknown,
                        }, profile);
                    }

                    break;
            }
        }

        return (Jpeg2000ColorKind.Unknown, null);
    }

    private static Jpeg2000ColorKind EnumeratedKind(uint colorSpace) => colorSpace switch
    {
        SRgb => Jpeg2000ColorKind.Rgb,
        Grayscale => Jpeg2000ColorKind.Gray,
        SYcc => Jpeg2000ColorKind.Ycc,
        Cmyk => Jpeg2000ColorKind.Cmyk,
        _ => Jpeg2000ColorKind.Unknown,
    };

    // The colour space the channel count supports: a space with more colour channels than the image has falls
    // back to RGB, then grey, and an unknown space is read as its channel count implies.
    private static Jpeg2000ColorKind ResolveKind(Jpeg2000ColorKind kind, int channelCount)
    {
        switch (kind)
        {
            case Jpeg2000ColorKind.Gray:
                return kind;
            case Jpeg2000ColorKind.Cmyk when channelCount >= 4:
                return kind;
            case Jpeg2000ColorKind.Rgb or Jpeg2000ColorKind.Ycc when channelCount >= 3:
                return kind;
            default:
                return channelCount >= 3 ? Jpeg2000ColorKind.Rgb : Jpeg2000ColorKind.Gray;
        }
    }

    // Returns null when the definitions do not name every colour channel of the colour space, and the
    // layout then ignores them.
    private static int[] FromDefinitions(IReadOnlyList<Jpeg2000ChannelDefinition> definitions, int channelCount, ref Jpeg2000ColorKind kind, out int opacity, out bool premultiplied)
    {
        int[] byAssociation = [-1, -1, -1, -1];
        opacity = -1;
        premultiplied = false;
        bool opacityIsWholeImage = false;
        foreach (Jpeg2000ChannelDefinition definition in definitions)
        {
            if (definition.Channel >= channelCount)
            {
                continue;
            }

            switch (definition.Type)
            {
                case Jpeg2000ChannelType.Color:
                    if (definition.Association is >= 1 and <= 4 && byAssociation[definition.Association - 1] < 0)
                    {
                        byAssociation[definition.Association - 1] = definition.Channel;
                    }

                    break;
                case Jpeg2000ChannelType.Opacity:
                case Jpeg2000ChannelType.PremultipliedOpacity:
                    bool whole = definition.Association == 0;
                    if (opacity < 0 || (whole && !opacityIsWholeImage))
                    {
                        opacity = definition.Channel;
                        premultiplied = definition.Type == Jpeg2000ChannelType.PremultipliedOpacity;
                        opacityIsWholeImage = whole;
                    }

                    break;
            }
        }

        int present = 0;
        while (present < 4 && byAssociation[present] >= 0)
        {
            present++;
        }

        int needed = kind switch
        {
            Jpeg2000ColorKind.Gray => 1,
            Jpeg2000ColorKind.Rgb or Jpeg2000ColorKind.Ycc => 3,
            Jpeg2000ColorKind.Cmyk => 4,
            _ => present >= 3 ? 3 : 1,
        };

        if (present < needed)
        {
            opacity = -1;
            premultiplied = false;
            return null;
        }

        if (kind == Jpeg2000ColorKind.Unknown)
        {
            kind = needed == 3 ? Jpeg2000ColorKind.Rgb : Jpeg2000ColorKind.Gray;
        }

        int[] color = new int[needed];
        System.Array.Copy(byAssociation, color, needed);
        return color;
    }

    /// <summary>Where a channel's values come from.</summary>
    internal readonly struct Source
    {
        public Source(int component, int paletteColumn)
        {
            this.Component = component;
            this.PaletteColumn = paletteColumn;
        }

        /// <summary>Gets the codestream component.</summary>
        public int Component { get; }

        /// <summary>Gets the palette column that maps the component's values, or -1 when the channel is the component.</summary>
        public int PaletteColumn { get; }
    }
}
