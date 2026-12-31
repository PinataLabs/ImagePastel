// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

namespace PinataLabs.ImagePastel.Metadata.Profiles.Icc;

/// <summary>
/// Provides methods to read ICC data types
/// </summary>
internal sealed partial class IccDataReader
{
    /// <summary>
    /// Reads a <see cref="IccMultiProcessElement"/> (ICC.1:2022, 10.16.2.1, Table 56)
    /// </summary>
    /// <returns>The read <see cref="IccMultiProcessElement"/></returns>
    public IccMultiProcessElement ReadMultiProcessElement()
    {
        this.Charge(ElementCost);
        IccMultiProcessElementSignature signature = (IccMultiProcessElementSignature)this.ReadUInt32();
        this.AddIndex(4);   // 4 bytes reserved
        ushort inChannelCount = this.ReadUInt16();
        ushort outChannelCount = this.ReadUInt16();

        switch (signature)
        {
            case IccMultiProcessElementSignature.CurveSet:
                return this.ReadCurveSetProcessElement(inChannelCount, outChannelCount);
            case IccMultiProcessElementSignature.Matrix:
                return this.ReadMatrixProcessElement(inChannelCount, outChannelCount);
            case IccMultiProcessElementSignature.Clut:
                return this.ReadClutProcessElement(inChannelCount, outChannelCount);

            // Currently just placeholders for future ICC expansion (ICC.1:2022, 10.16.2.5, Tables 64 and 65)
            case IccMultiProcessElementSignature.BAcs:
                return new IccBAcsProcessElement(inChannelCount, outChannelCount, this.ReadUInt32());
            case IccMultiProcessElementSignature.EAcs:
                return new IccEAcsProcessElement(inChannelCount, outChannelCount, this.ReadUInt32());

            default:
                throw new InvalidIccProfileException($"Invalid MultiProcessElement type of {signature}");
        }
    }

    /// <summary>
    /// Reads a CurveSet <see cref="IccMultiProcessElement"/> (ICC.1:2022, 10.16.2.2, Table 57)
    /// </summary>
    /// <param name="inChannelCount">Number of input channels</param>
    /// <param name="outChannelCount">Number of output channels</param>
    /// <returns>The read <see cref="IccCurveSetProcessElement"/></returns>
    public IccCurveSetProcessElement ReadCurveSetProcessElement(int inChannelCount, int outChannelCount)
    {
        if (inChannelCount != outChannelCount)
        {
            throw new InvalidIccProfileException($"A curve set has {inChannelCount} input channels, but {outChannelCount} output channels");
        }

        int start = this.currentIndex - 12; // 12 is the element header size
        IccPositionNumber[] positionTable = this.ReadPositionTable((uint)inChannelCount);
        var curves = new IccOneDimensionalCurve[inChannelCount];
        for (int i = 0; i < inChannelCount; i++)
        {
            this.SetPosition(start, positionTable[i]);
            curves[i] = this.ReadOneDimensionalCurve();
        }

        return new IccCurveSetProcessElement(curves);
    }

    /// <summary>
    /// Reads a Matrix <see cref="IccMultiProcessElement"/> (ICC.1:2022, 10.16.2.3, Table 62)
    /// </summary>
    /// <param name="inChannelCount">Number of input channels</param>
    /// <param name="outChannelCount">Number of output channels</param>
    /// <returns>The read <see cref="IccMatrixProcessElement"/></returns>
    public IccMatrixProcessElement ReadMatrixProcessElement(int inChannelCount, int outChannelCount)
    {
        this.CheckElementCount(((ulong)inChannelCount + 1) * (ulong)outChannelCount, 4, "mpet"); // 32-bit floats
        return new IccMatrixProcessElement(
            this.ReadMatrix(inChannelCount, outChannelCount, true),
            this.ReadMatrix(outChannelCount, true));
    }

    /// <summary>
    /// Reads a CLUT <see cref="IccMultiProcessElement"/> (ICC.1:2022, 10.16.2.4, Table 63)
    /// </summary>
    /// <param name="inChannelCount">Number of input channels</param>
    /// <param name="outChannelCount">Number of output channels</param>
    /// <returns>The read <see cref="IccClutProcessElement"/></returns>
    public IccClutProcessElement ReadClutProcessElement(int inChannelCount, int outChannelCount)
    {
        return new IccClutProcessElement(this.ReadClut(inChannelCount, outChannelCount, true));
    }

    /// <summary>
    /// Reads the position table of a multi process elements tag or of a curve set
    /// </summary>
    /// <param name="count">Number of positions</param>
    /// <returns>The positions</returns>
    private IccPositionNumber[] ReadPositionTable(uint count)
    {
        this.CheckElementCount(count, 8, "mpet");
        var positions = new IccPositionNumber[count];
        for (int i = 0; i < positions.Length; i++)
        {
            positions[i] = this.ReadPositionNumber();
        }

        return positions;
    }

    /// <summary>
    /// Sets the reading position to a position of a position table
    /// </summary>
    /// <param name="start">The index that the offset is relative to</param>
    /// <param name="position">The position</param>
    private void SetPosition(int start, IccPositionNumber position)
    {
        long index = start + (long)position.Offset;
        if (index >= this.data.Length)
        {
            throw new InvalidIccProfileException($"The offset {position.Offset} is outside the profile data");
        }

        this.currentIndex = (int)index;
    }
}
