// Copyright (c) Six Labors.
// Licensed under the Apache License, Version 2.0.

#if NETCOREAPP3_0_OR_GREATER
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace PinataLabs.ImagePastel.Formats.Jpeg.Components.Decoder.ColorConverters;

internal abstract partial class JpegColorConverterBase
{
    internal sealed class FromYccKAvx : JpegColorConverterAvx
    {
        public FromYccKAvx(int precision)
            : base(JpegColorSpace.Ycck, precision)
        {
        }

        public override void ConvertToRgbInplace(in ComponentValues values)
        {
            ref Vector256<float> c0Base =
                ref Unsafe.As<float, Vector256<float>>(ref MemoryMarshal.GetReference(values.Component0));
            ref Vector256<float> c1Base =
                ref Unsafe.As<float, Vector256<float>>(ref MemoryMarshal.GetReference(values.Component1));
            ref Vector256<float> c2Base =
                ref Unsafe.As<float, Vector256<float>>(ref MemoryMarshal.GetReference(values.Component2));
            ref Vector256<float> kBase =
                ref Unsafe.As<float, Vector256<float>>(ref MemoryMarshal.GetReference(values.Component3));

            // Used for the color conversion
            var chromaOffset = Vector256.Create(-this.HalfValue);
            var scale = Vector256.Create(1 / (this.MaximumValue * this.MaximumValue));
            var max = Vector256.Create(this.MaximumValue);
            var rCrMult = Vector256.Create(FromYCbCrScalar.RCrMult);
            var gCbMult = Vector256.Create(-FromYCbCrScalar.GCbMult);
            var gCrMult = Vector256.Create(-FromYCbCrScalar.GCrMult);
            var bCbMult = Vector256.Create(FromYCbCrScalar.BCbMult);

            // Walking 8 elements at one step:
            nint n = values.Component0.Length / Vector256<float>.Count;
            for (nint i = 0; i < n; i++)
            {
                // y = yVals[i];
                // cb = cbVals[i] - 128F;
                // cr = crVals[i] - 128F;
                // k = kVals[i] / 256F;
                ref Vector256<float> c0 = ref Unsafe.Add(ref c0Base, i);
                ref Vector256<float> c1 = ref Unsafe.Add(ref c1Base, i);
                ref Vector256<float> c2 = ref Unsafe.Add(ref c2Base, i);
                Vector256<float> y = c0;
                Vector256<float> cb = Avx.Add(c1, chromaOffset);
                Vector256<float> cr = Avx.Add(c2, chromaOffset);
                Vector256<float> scaledK = Avx.Multiply(Unsafe.Add(ref kBase, i), scale);

                // r = y + (1.402F * cr);
                // g = y - (0.344136F * cb) - (0.714136F * cr);
                // b = y + (1.772F * cb);
                // Not FMA: a fused multiply-add rounds once, so the result would depend on the CPU.
                Vector256<float> r = Avx.Add(Avx.Multiply(cr, rCrMult), y);
                Vector256<float> g =
                    Avx.Add(Avx.Multiply(cr, gCrMult), Avx.Add(Avx.Multiply(cb, gCbMult), y));
                Vector256<float> b = Avx.Add(Avx.Multiply(cb, bCbMult), y);

                // Each channel is clamped to the sample range before K weights it, as libjpeg does.
                r = Avx.Subtract(max, Avx.Min(Avx.Max(Avx.RoundToNearestInteger(r), Vector256<float>.Zero), max));
                g = Avx.Subtract(max, Avx.Min(Avx.Max(Avx.RoundToNearestInteger(g), Vector256<float>.Zero), max));
                b = Avx.Subtract(max, Avx.Min(Avx.Max(Avx.RoundToNearestInteger(b), Vector256<float>.Zero), max));

                r = Avx.Multiply(r, scaledK);
                g = Avx.Multiply(g, scaledK);
                b = Avx.Multiply(b, scaledK);

                c0 = r;
                c1 = g;
                c2 = b;
            }
        }
    }
}
#endif
