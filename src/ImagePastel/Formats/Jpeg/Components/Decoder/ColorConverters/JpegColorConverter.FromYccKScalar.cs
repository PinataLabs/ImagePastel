// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

using System;

namespace PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder.ColorConverters;

internal abstract partial class JpegColorConverterBase
{
    internal sealed class FromYccKScalar : JpegColorConverterScalar
    {
        public FromYccKScalar(int precision)
            : base(JpegColorSpace.Ycck, precision)
        {
        }

        public override void ConvertToRgbInplace(in ComponentValues values) =>
            ConvertCoreInplace(values, this.MaximumValue, this.HalfValue);

        internal static void ConvertCoreInplace(in ComponentValues values, float maxValue, float halfValue)
        {
            Span<float> c0 = values.Component0;
            Span<float> c1 = values.Component1;
            Span<float> c2 = values.Component2;
            Span<float> c3 = values.Component3;

            float scale = 1 / (maxValue * maxValue);

            for (int i = 0; i < values.Component0.Length; i++)
            {
                float y = c0[i];
                float cb = c1[i] - halfValue;
                float cr = c2[i] - halfValue;
                float scaledK = c3[i] * scale;

                // Each channel is clamped to the sample range before K weights it, as libjpeg does.
                float r = MathF.Round(y + (FromYCbCrScalar.RCrMult * cr), MidpointRounding.ToEven);
                float g = MathF.Round(y - (FromYCbCrScalar.GCbMult * cb) - (FromYCbCrScalar.GCrMult * cr), MidpointRounding.ToEven);
                float b = MathF.Round(y + (FromYCbCrScalar.BCbMult * cb), MidpointRounding.ToEven);

                c0[i] = (maxValue - Numerics.Clamp(r, 0, maxValue)) * scaledK;
                c1[i] = (maxValue - Numerics.Clamp(g, 0, maxValue)) * scaledK;
                c2[i] = (maxValue - Numerics.Clamp(b, 0, maxValue)) * scaledK;
            }
        }
    }
}
