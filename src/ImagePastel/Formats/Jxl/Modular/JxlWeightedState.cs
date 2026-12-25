// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.
// Ported from libjxl (https://github.com/libjxl/libjxl) at commit ef67fde2:
// lib/jxl/modular/encoding/context_predict.h (namespace weighted: Header, State).
// Copyright (c) the JPEG XL Project Authors. BSD 3-Clause License; see THIRD-PARTY-NOTICES.TXT.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using PinataLabs.ImagePastel.Formats.Jxl.Base;
using PinataLabs.ImagePastel.Formats.Jxl.Fields;

namespace PinataLabs.ImagePastel.Formats.Jxl.Modular;

/// <summary>
/// The state of the self-correcting weighted predictor while it walks a channel: it mixes four
/// sub-predictions, weighted by their recent errors.
/// </summary>
internal sealed class JxlWeightedState
{
    /// <summary>The number of sub-predictors.</summary>
    public const int NumPredictors = 4;

    /// <summary>The number of properties the predictor contributes to the MA tree.</summary>
    public const int NumProperties = 1;

    /// <summary>The number of errors <see cref="UpdateErrors"/> records per sample: one per sub-predictor, and the prediction's.</summary>
    public const int StoredErrorsPerSample = NumPredictors + 1;

    private const int PredExtraBits = 3;

    private const long PredictionRound = ((1 << PredExtraBits) >> 1) - 1;

    private static readonly uint[] DivLookup =
    {
        16777216, 8388608, 5592405, 4194304, 3355443, 2796202, 2396745, 2097152,
        1864135, 1677721, 1525201, 1398101, 1290555, 1198372, 1118481, 1048576,
        986895, 932067, 883011, 838860, 798915, 762600, 729444, 699050,
        671088, 645277, 621378, 599186, 578524, 559240, 541200, 524288,
        508400, 493447, 479349, 466033, 453438, 441505, 430185, 419430,
        409200, 399457, 390167, 381300, 372827, 364722, 356962, 349525,
        342392, 335544, 328965, 322638, 316551, 310689, 305040, 299593,
        294337, 289262, 284359, 279620, 275036, 270600, 266305, 262144,
    };

    // Two rows of xsize + 2 samples: the error of each sub-prediction, and of the prediction. Odd rows use the first.
    private readonly uint[] predErrors;

    private readonly int[] error;

    // The fields of the header, which has no others.
    private readonly uint maxWeight0;
    private readonly uint maxWeight1;
    private readonly uint maxWeight2;
    private readonly uint maxWeight3;
    private readonly long p1C;
    private readonly long p2C;
    private readonly long p3Ca;
    private readonly long p3Cb;
    private readonly long p3Cc;
    private readonly long p3Cd;
    private readonly long p3Ce;

    private long prediction0;
    private long prediction1;
    private long prediction2;
    private long prediction3;

    // The prediction *before* removing the added bits.
    private long pred;

    public JxlWeightedState(JxlWeightedHeader header, int xsize)
    {
        this.maxWeight0 = header.W[0];
        this.maxWeight1 = header.W[1];
        this.maxWeight2 = header.W[2];
        this.maxWeight3 = header.W[3];
        this.p1C = header.P1C;
        this.p2C = header.P2C;
        this.p3Ca = header.P3Ca;
        this.p3Cb = header.P3Cb;
        this.p3Cc = header.P3Cc;
        this.p3Cd = header.P3Cd;
        this.p3Ce = header.P3Ce;
        this.predErrors = new uint[(xsize + 2) * 2 * NumPredictors];
        this.error = new int[(xsize + 2) * 2];
    }

    /// <summary>
    /// Predicts the sample at (<paramref name="x"/>, <paramref name="y"/>) from its neighbours, and
    /// stores the predictor's property at <paramref name="offset"/> if <paramref name="computeProperties"/>.
    /// </summary>
    /// <param name="computeProperties">Whether to compute the property.</param>
    /// <param name="x">The column.</param>
    /// <param name="y">The row.</param>
    /// <param name="xsize">The channel width.</param>
    /// <param name="n">The sample above.</param>
    /// <param name="w">The sample to the left.</param>
    /// <param name="ne">The sample above right.</param>
    /// <param name="nw">The sample above left.</param>
    /// <param name="nn">The sample two rows above.</param>
    /// <param name="properties">The properties.</param>
    /// <param name="offset">The index of the property.</param>
    /// <returns>The prediction.</returns>
    public long Predict(bool computeProperties, int x, int y, int xsize, long n, long w, long ne, long nw, long nn, int[] properties, int offset)
    {
        int curRow = (y & 1) != 0 ? 0 : (xsize + 2);
        int prevRow = (y & 1) != 0 ? (xsize + 2) : 0;
        int posN = prevRow + x;
        int posNE = x < xsize - 1 ? posN + 1 : posN;
        int posNW = x > 0 ? posN - 1 : posN;
        ReadOnlySpan<uint> errorsN = this.predErrors.AsSpan(posN * NumPredictors, NumPredictors);
        ReadOnlySpan<uint> errorsNE = this.predErrors.AsSpan(posNE * NumPredictors, NumPredictors);
        ReadOnlySpan<uint> errorsNW = this.predErrors.AsSpan(posNW * NumPredictors, NumPredictors);
        uint weight0 = ErrorWeight(unchecked(errorsN[0] + errorsNE[0] + errorsNW[0]), this.maxWeight0);
        uint weight1 = ErrorWeight(unchecked(errorsN[1] + errorsNE[1] + errorsNW[1]), this.maxWeight1);
        uint weight2 = ErrorWeight(unchecked(errorsN[2] + errorsNE[2] + errorsNW[2]), this.maxWeight2);
        uint weight3 = ErrorWeight(unchecked(errorsN[3] + errorsNE[3] + errorsNW[3]), this.maxWeight3);

        n = AddBits(n);
        w = AddBits(w);
        ne = AddBits(ne);
        nw = AddBits(nw);
        nn = AddBits(nn);

        long teW = x == 0 ? 0 : this.error[curRow + x - 1];
        long teN = this.error[posN];
        long teNW = this.error[posNW];
        long sumWN = teN + teW;
        long teNE = this.error[posNE];

        if (computeProperties)
        {
            long p = teW;
            if (Math.Abs(teN) > Math.Abs(p))
            {
                p = teN;
            }

            if (Math.Abs(teNW) > Math.Abs(p))
            {
                p = teNW;
            }

            if (Math.Abs(teNE) > Math.Abs(p))
            {
                p = teNE;
            }

            properties[offset] = unchecked((int)p);
        }

        long prediction0;
        long prediction1;
        long prediction2;
        long prediction3;
        unchecked
        {
            prediction0 = w + ne - n;
            prediction1 = n - (((sumWN + teNE) * this.p1C) >> 5);
            prediction2 = w - (((sumWN + teNW) * this.p2C) >> 5);
            prediction3 = n - (((teNW * this.p3Ca) + (teN * this.p3Cb) + (teNE * this.p3Cc) + ((nn - n) * this.p3Cd) + ((nw - w) * this.p3Ce)) >> 5);
        }

        this.prediction0 = prediction0;
        this.prediction1 = prediction1;
        this.prediction2 = prediction2;
        this.prediction3 = prediction3;

        // The average of the sub-predictions. The sum of the weights is at least 4 * 4.
        int logWeight = JxlBits.FloorLog2Nonzero(weight0 + weight1 + weight2 + weight3);
        weight0 >>= logWeight - 4;
        weight1 >>= logWeight - 4;
        weight2 >>= logWeight - 4;
        weight3 >>= logWeight - 4;
        uint weightSum = weight0 + weight1 + weight2 + weight3;

        // For rounding.
        long sum = (weightSum >> 1) - 1;
        sum = unchecked(sum + (prediction0 * weight0) + (prediction1 * weight1) + (prediction2 * weight2) + (prediction3 * weight3));
        long pred = unchecked(sum * DivLookup[weightSum - 1]) >> 24;

        // If all three have the same sign, skip clamping.
        if (((teN ^ teW) | (teN ^ teNW)) > 0)
        {
            this.pred = pred;
            return (pred + PredictionRound) >> PredExtraBits;
        }

        // Otherwise, clamp to min/max of neighbouring pixels (just W, NE, N).
        long mx = Math.Max(w, Math.Max(ne, n));
        long mn = Math.Min(w, Math.Min(ne, n));
        pred = Math.Max(mn, Math.Min(mx, pred));
        this.pred = pred;
        return (pred + PredictionRound) >> PredExtraBits;
    }

    /// <summary>Records the decoded sample <paramref name="val"/> so later predictions see its errors.</summary>
    /// <param name="val">The decoded sample.</param>
    /// <param name="x">The column.</param>
    /// <param name="y">The row.</param>
    /// <param name="xsize">The channel width.</param>
    public void UpdateErrors(long val, int x, int y, int xsize)
    {
        int curRow = (y & 1) != 0 ? 0 : (xsize + 2);
        int prevRow = (y & 1) != 0 ? (xsize + 2) : 0;
        val = AddBits(val);
        this.error[curRow + x] = unchecked((int)(this.pred - val));
        uint err0 = PredictionError(this.prediction0, val);
        uint err1 = PredictionError(this.prediction1, val);
        uint err2 = PredictionError(this.prediction2, val);
        uint err3 = PredictionError(this.prediction3, val);

        Span<uint> errors = this.predErrors.AsSpan((curRow + x) * NumPredictors, NumPredictors);
        errors[3] = err3;
        errors[2] = err2;
        errors[1] = err1;
        errors[0] = err0;

        Span<uint> errorsNE = this.predErrors.AsSpan((prevRow + x + 1) * NumPredictors, NumPredictors);
        unchecked
        {
            errorsNE[3] += err3;
            errorsNE[2] += err2;
            errorsNE[1] += err1;
            errorsNE[0] += err0;
        }
    }

    /// <summary>Copies the errors that row <paramref name="y"/> recorded, and compares them with those it replaces.</summary>
    /// <param name="y">The row, which must be the last one decoded.</param>
    /// <param name="errors">The copy: <see cref="StoredErrorsPerSample"/> values per sample of the row.</param>
    /// <returns><see langword="true"/> if <paramref name="errors"/> held the same values already.</returns>
    public bool StoreErrors(int y, Span<uint> errors)
    {
        int width = errors.Length / StoredErrorsPerSample;
        Span<uint> subPredictions = errors.Slice(0, width * NumPredictors);
        Span<uint> predictions = errors.Slice(width * NumPredictors);
        ReadOnlySpan<uint> subPredictionRow = this.SubPredictionErrorRow(y, width);
        ReadOnlySpan<uint> predictionRow = this.PredictionErrorRow(y, width);
        bool equal = subPredictionRow.SequenceEqual(subPredictions) && predictionRow.SequenceEqual(predictions);
        subPredictionRow.CopyTo(subPredictions);
        predictionRow.CopyTo(predictions);
        return equal;
    }

    /// <summary>Makes <paramref name="errors"/>, from <see cref="StoreErrors"/>, the errors that row <paramref name="y"/> recorded.</summary>
    /// <param name="y">The row above the next one to decode.</param>
    /// <param name="errors">The errors.</param>
    public void RestoreErrors(int y, ReadOnlySpan<uint> errors)
    {
        int width = errors.Length / StoredErrorsPerSample;
        errors.Slice(0, width * NumPredictors).CopyTo(this.SubPredictionErrorRow(y, width));
        errors.Slice(width * NumPredictors).CopyTo(this.PredictionErrorRow(y, width));
    }

    private static int RowStart(int y, int width) => (y & 1) != 0 ? 0 : width + 2;

    [MethodImpl(InliningOptions.ShortMethod)]
    private static long AddBits(long x) => unchecked((long)((ulong)x << PredExtraBits));

    [MethodImpl(InliningOptions.ShortMethod)]
    private static uint ErrorWeight(ulong x, uint maxWeight)
    {
        int shift = JxlBits.FloorLog2Nonzero(x + 1) - 5;
        if (shift < 0)
        {
            shift = 0;
        }

        return 4 + ((maxWeight * DivLookup[x >> shift]) >> shift);
    }

    [MethodImpl(InliningOptions.ShortMethod)]
    private static uint PredictionError(long prediction, long val)
        => unchecked((uint)((Math.Abs(prediction - val) + PredictionRound) >> PredExtraBits));

    private Span<uint> SubPredictionErrorRow(int y, int width)
        => this.predErrors.AsSpan(RowStart(y, width) * NumPredictors, width * NumPredictors);

    private Span<uint> PredictionErrorRow(int y, int width)
        => MemoryMarshal.Cast<int, uint>(this.error.AsSpan(RowStart(y, width), width));
}
