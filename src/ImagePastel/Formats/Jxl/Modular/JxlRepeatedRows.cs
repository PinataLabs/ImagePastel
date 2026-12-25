// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Formats.Jxl.Modular;

/// <summary>
/// Tells, while a Modular channel is decoded, when the next row must come out equal to the row above it, so that
/// it can be copied. A few bytes can code a flat image of any size, and decoding each of its samples through the
/// MA tree would cost far more than the file.
/// </summary>
/// <remarks>
/// A departure from libjxl, which decodes every sample. A row is a function of the two rows above it, of the errors
/// that the weighted predictor stored for the row above, of the properties taken from earlier channels, of the
/// side of each split on y that it is on, and of the values it reads. When all of these are what they were for the
/// row above, so are its samples and the errors it would store. The caller checks the values it reads
/// (<see cref="Entropy.JxlAnsSymbolReader.TryRepeat"/>); this class checks the rest.
/// </remarks>
internal sealed class JxlRepeatedRows
{
    // Rows 0, 1 and 2 take some neighbours from elsewhere, because the rows above them do not exist.
    private const int FirstRegularRow = 2;

    private readonly HashSet<int> ySplits;
    private readonly JxlWeightedState wpState;
    private readonly uint[] storedErrors;

    // The number of rows up to the last one that equal the row above them, without a gap.
    private int equalRows;
    private bool hasStoredErrors;
    private bool errorsAreEqual;
    private bool lastRowWasCopied;

    /// <summary>Initializes a new instance of the <see cref="JxlRepeatedRows"/> class for one channel.</summary>
    /// <param name="ySplits">The values of the splits on y of the channel's tree.</param>
    /// <param name="wpState">The weighted predictor's state, or <see langword="null"/> if the tree does not use it.</param>
    /// <param name="width">The width of the channel.</param>
    public JxlRepeatedRows(HashSet<int> ySplits, JxlWeightedState wpState, int width)
    {
        this.ySplits = ySplits;
        this.wpState = wpState;
        this.storedErrors = wpState == null ? Array.Empty<uint>() : new uint[JxlWeightedState.StoredErrorsPerSample * width];
    }

    /// <summary>Returns whether row <paramref name="y"/> equals the row above it if it reads the same values.</summary>
    /// <param name="y">The row, which is the one after the last <see cref="RowDone"/>.</param>
    /// <param name="references">The reference properties, with the row started.</param>
    /// <returns><see langword="true"/> if the row above can be copied.</returns>
    public bool HasInputsOfRowAbove(int y, JxlReferenceProperties references)
        => y > FirstRegularRow
            && this.equalRows >= 2
            && (this.wpState == null || this.errorsAreEqual)
            && !this.ySplits.Contains(y - 1)
            && references.EqualsRowAbove();

    /// <summary>Prepares the weighted predictor for decoding row <paramref name="y"/>, if the row above was copied.</summary>
    /// <param name="y">The row.</param>
    public void BeforeDecodedRow(int y)
    {
        if (this.lastRowWasCopied)
        {
            this.wpState?.RestoreErrors(y - 1, this.storedErrors);
        }
    }

    /// <summary>Records a finished row.</summary>
    /// <param name="y">The row.</param>
    /// <param name="row">Its samples.</param>
    /// <param name="above">The samples of the row above, or empty for row 0.</param>
    /// <param name="copied">Whether the row was copied from the row above.</param>
    public void RowDone(int y, ReadOnlySpan<int> row, ReadOnlySpan<int> above, bool copied)
    {
        this.lastRowWasCopied = copied;
        if (copied)
        {
            return;
        }

        if (y == 0 || !row.SequenceEqual(above))
        {
            this.equalRows = 0;
            this.hasStoredErrors = false;
            this.errorsAreEqual = false;
            return;
        }

        this.equalRows++;
        if (this.wpState != null)
        {
            this.errorsAreEqual = this.wpState.StoreErrors(y, this.storedErrors) && this.hasStoredErrors;
            this.hasStoredErrors = true;
        }
    }
}
