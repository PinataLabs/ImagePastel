// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Formats.Webp.Lossy;

/// <summary>
/// Filter information.
/// </summary>
internal class Vp8FilterInfo
{
    private byte limit;

    private byte innerLevel;

    private byte highEdgeVarianceThreshold;

    /// <summary>
    /// Gets or sets the filter limit in [3..189], or 0 if no filtering.
    /// </summary>
    public byte Limit
    {
        get => this.limit;
        set
        {
            Guard.MustBeBetweenOrEqualTo(value, (byte)0, (byte)189, nameof(this.Limit));
            this.limit = value;
        }
    }

    /// <summary>
    /// Gets or sets the inner limit in [1..63], or 0 if no filtering.
    /// </summary>
    public byte InnerLevel
    {
        get => this.innerLevel;
        set
        {
            Guard.MustBeBetweenOrEqualTo(value, (byte)0, (byte)63, nameof(this.InnerLevel));
            this.innerLevel = value;
        }
    }

    /// <summary>
    /// Gets or sets a value indicating whether to do inner filtering.
    /// </summary>
    public bool UseInnerFiltering { get; set; }

    /// <summary>
    /// Gets or sets the high edge variance threshold in [0..2].
    /// </summary>
    public byte HighEdgeVarianceThreshold
    {
        get => this.highEdgeVarianceThreshold;
        set
        {
            Guard.MustBeBetweenOrEqualTo(value, (byte)0, (byte)2, nameof(this.HighEdgeVarianceThreshold));
            this.highEdgeVarianceThreshold = value;
        }
    }

    /// <summary>
    /// Copies the values of another filter info.
    /// </summary>
    /// <param name="other">The filter info to copy from.</param>
    public void CopyFrom(Vp8FilterInfo other)
    {
        this.limit = other.limit;
        this.innerLevel = other.innerLevel;
        this.highEdgeVarianceThreshold = other.highEdgeVarianceThreshold;
        this.UseInnerFiltering = other.UseInnerFiltering;
    }
}
