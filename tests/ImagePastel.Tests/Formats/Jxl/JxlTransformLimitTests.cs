// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using PinataLabs.ImagePastel.Formats.Jxl;
using PinataLabs.ImagePastel.PixelFormats;
using PinataLabs.ImagePastel.Tests.Formats.Jxl.Conformance;
using PinataLabs.ImagePastel.Tests.TestUtilities.ImageComparison;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Formats.Jxl;

/// <summary>
/// A Modular stream has at most 32 transforms. Palettes of one channel without delta entries do not count, up to one
/// for each channel. At most 4 of the transforms are palettes that have delta entries or a predictor.
/// All palettes of a stream have at most 4,096 samples more than its channels.
/// </summary>
[Trait("Format", "Jxl")]
public class JxlTransformLimitTests
{
    private const string Message = "A Modular stream has more than 32 transforms";
    private const string DeltaMessage = "A Modular stream has more than 4 delta palettes";
    private const string PaletteSamplesMessage = "The palettes of a Modular stream have more than 4096 samples over those of its channels";

    // Images of 8 x 8 of one Modular stream, whose tree is one leaf of the gradient predictor and the offset 1.
    // "Colour transforms" are of the default type and cover the same three channels. djxl v0.12.0 decodes them all.
    private const string ColourTransforms32 = "ff0a38000e804808060100d8003ba2b101000084718000000000884311bc03000000000000000000000000000000000000000000000000000000000000000000000000";
    private const string ColourTransforms33 = "ff0a38000e804808060100dc003ba2b101000084718000000000884311fc0300000000000000000000000000000000000000000000000000000000000000000000000000";

    // 40 channels, with a palette of two colours for each.
    private const string PaletteEach = "FF0A38000E8093C0FFFFFFFF97080000000000000000001800000000000000000010007C023BA2B101000084718000000000884311BC45000480100800411000C2200014000240092000140102401920001402024029200014030240392000140402404920001405024059200014060240692000140702407920001408024089200014090240992000140A0240A92000140B0240B92000140C0240C92000140D0240D92000140E0240E92000140F0240F9200024002000A400200024012000A401200000";
    private const string PaletteEachAnd32 = "FF0A38000E8093C0FFFFFFFF97080000000000000000001800000000000000000010003C033BA2B101000084718000000000884311BC4D000480100800411000C2200014000240092000140102401920001402024029200014030240392000140402404920001405024059200014060240692000140702407920001408024089200014090240992000140A0240A92000140B0240B92000140C0240C92000140D0240D92000140E0240E92000140F0240F9200024002000A400200024012000A401200010088110088110088110088110088110088110088110088110088110088110088110088110088110088110088110088100";
    private const string PaletteEachAnd33 = "FF0A38000E8093C0FFFFFFFF970800000000000000000018000000000000000000100040033BA2B101000084718000000000884311FC4D000480100800411000C2200014000240092000140102401920001402024029200014030240392000140402404920001405024059200014060240692000140702407920001408024089200014090240992000140A0240A92000140B0240B92000140C0240C92000140D0240D92000140E0240E92000140F0240F9200024002000A400200024012000A40120001008811008811008811008811008811008811008811008811008811008811008811008811008811008811008811008811008";

    // Three channels, with palettes that all cover the first: three may be left out of the count.
    private const string FirstChannel35Times = "FF0A38000E80480806010028023BA2B1010000847180000000008843117C44000480080800211000622000044100888200100601200E024001200054000240092000D400024011200054010240192000D401024021200054020240292000D402024031200054030240392000D403024041200054040240492000D404024051200054050240592000D40502406120005406024069200000";
    private const string FirstChannel36Times = "FF0A38000E80480806010034023BA2B101000084718000000000884311BC44000480080800211000622000044100888200100601200E024001200054000240092000D400024011200054010240192000D401024021200054020240292000D402024031200054030240392000D403024041200054040240492000D404024051200054050240592000D405024061200054060240692000D4060200";

    // 40 channels, with a palette of 65 colours for each.
    private const string ManyColoursEach = "FF0A38000E8093C0FFFFFFFF97080000000000000000001800000000000000000010007C023BA2B101000084718000000000884311BC45008280100401410802C2100414004140091004140141401910041402414029100414034140391004140441404910041405414059100414064140691004140741407910041408414089100414094140991004140A4140A91004140B4140B91004140C4140C91004140D4140D91004140E4140E91004140F4140F9100424001004A400100424011004A401100400";

    // Palettes of the first of three channels, each with the weighted predictor (in a tree that gives indices below zero,
    // which select built-in delta entries) or with one delta entry. "Plain" ones have neither, and "And" adds colour transforms.
    private const string Predictor4 = "FF0A38000E80480806010078003BA2B101000084314000000000C45182950008601110C0422080C5400003";
    private const string Predictor5 = "FF0A38000E80480806010084003BA2B101000084314000000000C451829D0008601110C0422080C540000B820006";
    private const string Delta4 = "FF0A38000E80480806010088003BA2B101000084718000000000884311AC0440200088804000100281002006020100";
    private const string Delta5 = "FF0A38000E80480806010098003BA2B101000084718000000000884311EC044020008880400010028100200602014010040200";
    private const string Mixed4 = "FF0A38000E80480806010080003BA2B101000084314000000000C451829500086011100800422080C540200000";
    private const string Mixed5 = "FF0A38000E8048080601008C003BA2B101000084314000000000C451829D00086011100800422080C540200008820006";
    private const string Mixed4Plain3 = "FF0A38000E804808060100A4003BA2B101000084314000000000C45182AD00086011100800422000C4400008820016058100200C0200";
    private const string P4And28 = "FF0A38000E804808060100F8003BA2B101000084314000000000C45182770880001601012C0402580C04302040800001020408102040800001020408102040800001020408102040800001";
    private const string P4And29 = "FF0A38000E804808060100FC003BA2B101000084314000000000C451827F0880001601012C0402580C0430204080000102040810204080000102040810204080000102040810204080000102";
    private const string D4And28 = "FF0A38000E80480806010008013BA2B101000084718000000000884311BC43000402800808040021100800622010000001020408102040800001020408102040800001020408102040800001020408";
    private const string D4And29 = "FF0A38000E8048080601000C013BA2B101000084718000000000884311FC4300040280080804002110080062201000000102040810204080000102040810204080000102040810204080000102040810";

    // Images of 129 x 8 of two groups: 4 palettes with a predictor in the global stream and 4 in each group, or 5 in each group.
    private const string Groups4 = "FF0A38000081480800010078000000800338003BA2B101000084314000000000C45182950008601110C0422080C54000032B0110C02220808540008B8100062B0110C02220808540008B810006";
    private const string Groups5 = "FF0A38000081480800010050000000400444003BA2B101000084314000000000C451820B8000003B0110C02220808540008B81001604010C3B0110C02220808540008B81001604010C";

    // An image of 1 x 8 with a squeeze that makes a channel 0 wide, and 31 or 32 palettes of no colours for that channel.
    private const string EmptyChannel31Times = "FF0A380000804808060100F8013BA2B101000084718000000000884311BC83C180080000210000620000040100880200100600200E004001000054000040090000D400004011000054010040190000D401004021000054020040290000D402004031000054030040390000D403004041000054040040490000D404004051000054050040590000D4050000";
    private const string EmptyChannel32Times = "FF0A38000080480806010008023BA2B101000084718000000000884311FC83C180080000210000620000040100880200100600200E004001000054000040090000D400004011000054010040190000D401004021000054020040290000D402004031000054030040390000D403004041000054040040490000D404004051000054050040590000D405004061000000";

    // An image of 8 x 8 and three channels, so 192 samples, with a palette of 4,288 or 4,289 colours for one channel.
    private const string ColoursPaletteAtTheLimit = "FF0A38000E80480800010054003BA2B1010000847180000000008843115C00811700";
    private const string ColoursPaletteOverTheLimit = "FF0A38000E80480800010054003BA2B1010000847180000000008843115C00831700";

    // The same with 1,429 or 1,430 colours for all three channels, which is 4,287 or 4,290 samples.
    private const string ChannelsPaletteAtTheLimit = "FF0A38000E80480800010054003BA2B1010000847180000000008843115C202B0100";
    private const string ChannelsPaletteOverTheLimit = "FF0A38000E80480800010054003BA2B1010000847180000000008843115C202D0100";

    // The same with 4,280 colours, and 8 or 9 delta entries.
    private const string DeltasPaletteAtTheLimit = "FF0A38000E80480800010058003BA2B1010000847180000000008843115C0071B70300";
    private const string DeltasPaletteOverTheLimit = "FF0A38000E80480800010058003BA2B1010000847180000000008843115C0071370400";

    // The same with palettes of two channels, of 4,000 colours and 288 or 289.
    private const string SumPaletteAtTheLimit = "FF0A38000E80480800010064003BA2B1010000847180000000008843112C0410548108810000";
    private const string SumPaletteOverTheLimit = "FF0A38000E80480800010064003BA2B1010000847180000000008843112C0410548108850000";

    // The same, but the second palette is for the samples of the first, which do not add to those of the stream.
    private const string OfPalettePaletteAtTheLimit = "FF0A38000E80480800010064003BA2B1010000847180000000008843112C0410548100810000";
    private const string OfPalettePaletteOverTheLimit = "FF0A38000E80480800010064003BA2B1010000847180000000008843112C0410548100850000";

    // An image of 16 x 16, so 768 samples, with a palette of 4,864 or 4,865 colours after a squeeze.
    private const string SqueezePaletteAtTheLimit = "FF0A78001E80480800010058003BA2B1010000847180000000008843112C4800011C00";
    private const string SqueezePaletteOverTheLimit = "FF0A78001E80480800010058003BA2B1010000847180000000008843112C4800031C00";

    // An image of 129 x 8 of two groups, so 3,096 samples, with a palette of 7,192 or 7,193 colours in the global stream.
    private const string GlobalPaletteAtTheLimit = "FF0A38000081480800010054000000400004003BA2B1010000847180000000008843115C80310E000303";
    private const string GlobalPaletteOverTheLimit = "FF0A38000081480800010054000000400004003BA2B1010000847180000000008843115C80330E000303";

    // The same with a palette of 4,120 or 4,121 colours in each group: the second group has only 24 samples.
    private const string GroupPaletteAtTheLimit = "FF0A38000081480800010044000000400114003BA2B1010000847180000000008843110C17408C050017408C0500";
    private const string GroupPaletteOverTheLimit = "FF0A38000081480800010044000000400114003BA2B1010000847180000000008843110C17C08C050017C08C0500";

    // An image of one pixel, so 3 samples, with a palette of 4,099 or 4,100 colours.
    private const string OnePixelPaletteAtTheLimit = "FF0A00000080480800010054003BA2B1010000847180000000008843115C00071600";
    private const string OnePixelPaletteOverTheLimit = "FF0A00000080480800010054003BA2B1010000847180000000008843115C00091600";

    // An image of 8 x 8 with palettes of as many colours, delta entries and channels as can be coded.
    private const string LargestPalettes = "FF0A38000E804808000100A4003BA2B1010000847180000000008843116C04FEFFFFFFFFFF0F81FFFFFFFFFFFF43E0FFFFFFFFFFFF00";

    // The samples of a palette are its colours and delta entries, for each of its channels.
    [Theory]
    [InlineData(ColoursPaletteAtTheLimit)]
    [InlineData(ChannelsPaletteAtTheLimit)]
    [InlineData(DeltasPaletteAtTheLimit)]
    [InlineData(SumPaletteAtTheLimit)]
    [InlineData(OfPalettePaletteAtTheLimit)]
    [InlineData(SqueezePaletteAtTheLimit)]
    [InlineData(GlobalPaletteAtTheLimit)]
    [InlineData(GroupPaletteAtTheLimit)]
    [InlineData(OnePixelPaletteAtTheLimit)]
    public Task Decode_PaletteSamplesAtTheLimit_MatchesDjxl(string codestream)
        => AssertMatchesDjxl(Convert.FromHexString(codestream), "palettes" + codestream.GetHashCode(StringComparison.Ordinal));

    // The last pixel is the one that djxl v0.12.0 decodes.
    [Theory]
    [InlineData(ColoursPaletteAtTheLimit, 16, 15, 15)]
    [InlineData(ChannelsPaletteAtTheLimit, 16, 17, 18)]
    [InlineData(DeltasPaletteAtTheLimit, 16, 15, 15)]
    [InlineData(SumPaletteAtTheLimit, 17, 15, 15)]
    [InlineData(OfPalettePaletteAtTheLimit, 17, 15, 15)]
    [InlineData(SqueezePaletteAtTheLimit, 0, 0, 0)]
    [InlineData(GlobalPaletteAtTheLimit, 9, 8, 8)]
    [InlineData(GroupPaletteAtTheLimit, 9, 8, 8)]
    [InlineData(OnePixelPaletteAtTheLimit, 2, 1, 1)]
    public void Load_PaletteSamplesAtTheLimit_Decodes(string codestream, byte r, byte g, byte b)
    {
        using MemoryStream stream = new(Convert.FromHexString(codestream));
        using Image<Rgb24> image = Image.Load<Rgb24>(stream);

        Assert.Equal(new Rgb24(r, g, b), image[image.Width - 1, image.Height - 1]);
    }

    [Theory]
    [InlineData(ColoursPaletteOverTheLimit)]
    [InlineData(ChannelsPaletteOverTheLimit)]
    [InlineData(DeltasPaletteOverTheLimit)]
    [InlineData(SumPaletteOverTheLimit)]
    [InlineData(OfPalettePaletteOverTheLimit)]
    [InlineData(SqueezePaletteOverTheLimit)]
    [InlineData(GlobalPaletteOverTheLimit)]
    [InlineData(GroupPaletteOverTheLimit)]
    [InlineData(OnePixelPaletteOverTheLimit)]
    [InlineData(LargestPalettes)]
    public void Load_PaletteSamplesOverTheLimit_Throws(string codestream)
    {
        using MemoryStream stream = new(Convert.FromHexString(codestream));

        Assert.Contains(PaletteSamplesMessage, Assert.Throws<InvalidImageContentException>(() => Image.Load(stream, new JxlDecoder())).Message);
    }

    // As many colours as pixels, which is the largest palette that an encoder has a use for.
    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 2)]
    [InlineData(16, 16)]
    [InlineData(1, 300)]
    [InlineData(129, 129)]
    [InlineData(257, 2)]
    public void EncodeAndLoad_EveryPixelOfAnotherColour_GivesThePixels(int width, int height)
    {
        using Image<Rgba32> image = new(width, height);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = (y * width) + x;
                image[x, y] = new Rgba32((byte)(i * 7), (byte)(i >> 8), (byte)(i * 31), (byte)(255 - (i % 5)));
            }
        }

        foreach (JxlEffort effort in Enum.GetValues<JxlEffort>())
        {
            using MemoryStream stream = new();
            image.Save(stream, new JxlEncoder { Distance = 0, Effort = effort });
            stream.Position = 0;
            using Image<Rgba32> loaded = Image.Load<Rgba32>(stream);

            ImageComparer.Exact.VerifySimilarity(image, loaded);
        }
    }

    [Theory]
    [InlineData(ColourTransforms32)]
    [InlineData(PaletteEach)]
    [InlineData(PaletteEachAnd32)]
    [InlineData(FirstChannel35Times)]
    [InlineData(EmptyChannel31Times)]
    [InlineData(Predictor4)]
    [InlineData(Delta4)]
    [InlineData(Mixed4)]
    [InlineData(Mixed4Plain3)]
    [InlineData(P4And28)]
    [InlineData(D4And28)]
    [InlineData(Groups4)]
    public void Load_TransformsWithinTheLimit_Decodes(string codestream)
    {
        using MemoryStream stream = new(Convert.FromHexString(codestream));
        using Image image = Image.Load(stream, new JxlDecoder());

        Assert.Equal(8, image.Height);
    }

    [Theory]
    [InlineData(ColourTransforms33)]
    [InlineData(PaletteEachAnd33)]
    [InlineData(FirstChannel36Times)]
    [InlineData(P4And29)]
    [InlineData(D4And29)]
    [InlineData(ManyColoursEach)]
    [InlineData(EmptyChannel32Times)]
    [InlineData(Predictor5, DeltaMessage)]
    [InlineData(Delta5, DeltaMessage)]
    [InlineData(Mixed5, DeltaMessage)]
    [InlineData(Groups5, DeltaMessage)]
    public void Load_TransformsOverTheLimit_ThrowsAndIdentifyDoesNot(string codestream, string message = Message)
    {
        using MemoryStream stream = new(Convert.FromHexString(codestream));

        Assert.Equal(8, new JxlDecoder().Identify(Configuration.Default, stream, TestContext.Current.CancellationToken).Height);
        stream.Position = 0;
        Assert.Contains(message, Assert.Throws<InvalidImageContentException>(() => Image.Load(stream, new JxlDecoder())).Message);
    }

    [Theory]
    [InlineData(PaletteEach)]
    [InlineData(PaletteEachAnd32)]
    [InlineData(FirstChannel35Times)]
    [InlineData(EmptyChannel31Times)]
    [InlineData(Predictor4)]
    [InlineData(Delta4)]
    [InlineData(Mixed4)]
    [InlineData(Mixed4Plain3)]
    [InlineData(P4And28)]
    [InlineData(D4And28)]
    [InlineData(Groups4)]
    public Task Decode_TransformsWithinTheLimit_MatchesDjxl(string codestream)
        => AssertMatchesDjxl(Convert.FromHexString(codestream), "within" + codestream.GetHashCode(StringComparison.Ordinal));

    // 40 channels of 60 values each, spread over 16 bits. cjxl writes a palette for each channel at every effort, and
    // at effort 3 a colour transform too.
    [Theory]
    [InlineData(3)]
    [InlineData(7)]
    public async Task Decode_FileOfCjxlWithAPaletteForEachChannel_MatchesDjxl(int effort)
    {
        const int size = 64;
        const int channels = 40;
        Random random = new(1);
        int[][] values = Enumerable.Range(0, channels).Select(_ => Enumerable.Range(0, 60).Select(_ => random.Next(65536)).ToArray()).ToArray();
        using MemoryStream pam = new();
        string extra = string.Concat(Enumerable.Repeat("TUPLTYPE Optional\n", channels - 3));
        pam.Write(Encoding.ASCII.GetBytes($"P7\nWIDTH {size}\nHEIGHT {size}\nDEPTH {channels}\nMAXVAL 65535\nTUPLTYPE RGB\n{extra}ENDHDR\n"));
        byte[] sample = new byte[2];
        for (int i = 0; i < size * size * channels; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(sample, (ushort)values[i % channels][random.Next(60)]);
            pam.Write(sample);
        }

        string directory = TestEnvironment.CreateOutputDirectory("Jxl", nameof(JxlTransformLimitTests));
        string input = Path.Combine(directory, $"channels_e{effort}.pam");
        string output = Path.Combine(directory, $"channels_e{effort}.jxl");
        await File.WriteAllBytesAsync(input, pam.ToArray(), TestContext.Current.CancellationToken);
        await JxlTools.RunAsync("cjxl", TestContext.Current.CancellationToken, input, output, "-d", "0", "-e", $"{effort}");

        await AssertMatchesDjxl(await File.ReadAllBytesAsync(output, TestContext.Current.CancellationToken), $"channels_e{effort}");
    }

    private static async Task AssertMatchesDjxl(byte[] codestream, string name)
    {
        string directory = TestEnvironment.CreateOutputDirectory("Jxl", nameof(JxlTransformLimitTests));
        string input = Path.Combine(directory, name + "_djxl.jxl");
        string output = Path.Combine(directory, name + "_djxl.npy");
        await File.WriteAllBytesAsync(input, codestream, TestContext.Current.CancellationToken);
        await JxlTools.RunAsync("djxl", TestContext.Current.CancellationToken, input, output);

        using MemoryStream stream = new(codestream);
        using JxlDecodedImage decoded = new JxlDecoderCore(Configuration.Default).DecodeToPlanes(stream, TestContext.Current.CancellationToken);
        JxlConformanceComparer.AssertMatchesDjxl(NpyArray.Load(output), JxlConformanceImages.ToNpy(decoded));
    }
}
