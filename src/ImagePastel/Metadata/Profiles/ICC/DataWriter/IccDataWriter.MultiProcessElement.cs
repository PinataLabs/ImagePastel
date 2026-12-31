// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Metadata.Profiles.Icc;

/// <summary>
/// Provides methods to write ICC data types
/// </summary>
internal sealed partial class IccDataWriter
{
    /// <summary>
    /// Writes a <see cref="IccMultiProcessElement"/> (ICC.1:2022, 10.16.2.1, Table 56)
    /// </summary>
    /// <param name="value">The element to write</param>
    /// <returns>The number of bytes written</returns>
    public int WriteMultiProcessElement(IccMultiProcessElement value)
    {
        int count = this.WriteUInt32((uint)value.Signature);
        count += this.WriteEmpty(4);
        count += this.WriteUInt16((ushort)value.InputChannelCount);
        count += this.WriteUInt16((ushort)value.OutputChannelCount);

        switch (value.Signature)
        {
            case IccMultiProcessElementSignature.CurveSet:
                return count + this.WriteCurveSetProcessElement((IccCurveSetProcessElement)value);
            case IccMultiProcessElementSignature.Matrix:
                return count + this.WriteMatrixProcessElement((IccMatrixProcessElement)value);
            case IccMultiProcessElementSignature.Clut:
                return count + this.WriteClutProcessElement((IccClutProcessElement)value);

            // ICC.1:2022, 10.16.2.5, Tables 64 and 65
            case IccMultiProcessElementSignature.BAcs:
                return count + this.WriteUInt32(((IccBAcsProcessElement)value).ExpansionSignature);
            case IccMultiProcessElementSignature.EAcs:
                return count + this.WriteUInt32(((IccEAcsProcessElement)value).ExpansionSignature);

            default:
                throw new InvalidIccProfileException($"Invalid MultiProcessElement type of {value.Signature}");
        }
    }

    /// <summary>
    /// Writes a CurveSet <see cref="IccMultiProcessElement"/> (ICC.1:2022, 10.16.2.2, Table 57)
    /// </summary>
    /// <param name="value">The element to write</param>
    /// <returns>The number of bytes written</returns>
    public int WriteCurveSetProcessElement(IccCurveSetProcessElement value)
    {
        long start = this.dataStream.Position - 12; // 12 is the element header size

        // Jump over position table
        long tablePosition = this.dataStream.Position;
        this.dataStream.Position += value.Curves.Length * 8;

        int count = 0;
        var positionTable = new IccPositionNumber[value.Curves.Length];
        for (int i = 0; i < value.Curves.Length; i++)
        {
            uint offset = (uint)(this.dataStream.Position - start);
            int size = this.WriteOneDimensionalCurve(value.Curves[i]);
            positionTable[i] = new IccPositionNumber(offset, (uint)size);
            count += size + this.WritePadding();
        }

        long end = this.dataStream.Position;
        this.dataStream.Position = tablePosition;
        foreach (IccPositionNumber position in positionTable)
        {
            count += this.WritePositionNumber(position);
        }

        this.dataStream.Position = end;
        return count;
    }

    /// <summary>
    /// Writes a Matrix <see cref="IccMultiProcessElement"/> (ICC.1:2022, 10.16.2.3, Table 62)
    /// </summary>
    /// <param name="value">The element to write</param>
    /// <returns>The number of bytes written</returns>
    public int WriteMatrixProcessElement(IccMatrixProcessElement value)
    {
        return this.WriteMatrix(value.MatrixIxO, true)
             + this.WriteMatrix(value.MatrixOx1, true);
    }

    /// <summary>
    /// Writes a CLUT <see cref="IccMultiProcessElement"/> (ICC.1:2022, 10.16.2.4, Table 63)
    /// </summary>
    /// <param name="value">The element to write</param>
    /// <returns>The number of bytes written</returns>
    public int WriteClutProcessElement(IccClutProcessElement value)
    {
        return this.WriteClut(value.ClutValue);
    }
}
