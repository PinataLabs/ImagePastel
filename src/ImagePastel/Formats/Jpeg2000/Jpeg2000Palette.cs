// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Formats.Jpeg2000;

/// <summary>The palette (<c>pclr</c>) box: a table that maps one index component to several output columns.</summary>
public sealed class Jpeg2000Palette
{
    internal Jpeg2000Palette(int entryCount, int[] bitDepths, bool[] isSigned, int[] entries)
    {
        this.EntryCount = entryCount;
        this.BitDepths = bitDepths;
        this.IsSigned = isSigned;
        this.Entries = entries;
    }

    /// <summary>Gets the number of entries (rows).</summary>
    public int EntryCount { get; }

    /// <summary>Gets the number of columns.</summary>
    public int ColumnCount => this.BitDepths.Count;

    /// <summary>Gets each column's bit depth, from 1 to 38.</summary>
    public IReadOnlyList<int> BitDepths { get; }

    /// <summary>Gets whether each column is signed.</summary>
    public IReadOnlyList<bool> IsSigned { get; }

    /// <summary>Gets the entries, <see cref="ColumnCount"/> per row, row 0 first. Columns deeper than 31 bits keep their top 31 bits.</summary>
    public ReadOnlyMemory<int> Entries { get; }
}
