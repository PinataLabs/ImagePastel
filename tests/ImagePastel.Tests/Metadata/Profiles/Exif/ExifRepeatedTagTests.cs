// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using PinataLabs.ImagePastel.Formats;
using PinataLabs.ImagePastel.Formats.Jpeg;
using PinataLabs.ImagePastel.Formats.Jxl;
using PinataLabs.ImagePastel.Formats.Png;
using PinataLabs.ImagePastel.Formats.Tiff;
using PinataLabs.ImagePastel.Formats.Webp;
using PinataLabs.ImagePastel.Metadata.Profiles.Exif;
using PinataLabs.ImagePastel.PixelFormats;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.Metadata.Profiles.Exif;

/// <summary>
/// Tests for removing and setting a tag that a file has more than once.
/// </summary>
public class ExifRepeatedTagTests
{
    private static readonly Dictionary<string, IImageEncoder> Encoders = new()
    {
        { "jpeg", new JpegEncoder() },
        { "png", new PngEncoder() },
        { "webp lossy", new WebpEncoder { FileFormat = WebpFileFormatType.Lossy } },
        { "webp lossless", new WebpEncoder { FileFormat = WebpFileFormatType.Lossless } },
        { "jxl", new JxlEncoder() },
        { "tiff", new TiffEncoder() },
    };

    public enum Clearing
    {
        RemoveValue,
        SetNull,
        SetEmpty,
        ClearFirstValue,
    }

    public static IEnumerable<object[]> ClearedSaves
        => from format in Encoders.Keys
           from onFrame in new[] { false, true }
           from clearing in Enum.GetValues<Clearing>()
           select new object[] { format, onFrame, clearing };

    public static IEnumerable<object[]> Saves
        => from format in Encoders.Keys
           from onFrame in new[] { false, true }
           select new object[] { format, onFrame };

    [Theory]
    [MemberData(nameof(ClearedSaves))]
    public void Save_ClearedTag_HasNoneOfItsValues(string format, bool onFrame, Clearing clearing)
    {
        ExifProfile profile = CreateProfile("Artist-1", "Artist-2", "abc", "Artist-3");
        switch (clearing)
        {
            case Clearing.RemoveValue:
                Assert.True(profile.RemoveValue(ExifTag.Artist));
                break;
            case Clearing.SetNull:
                profile.SetValue(ExifTag.Artist, null);
                break;
            case Clearing.SetEmpty:
                profile.SetValue(ExifTag.Artist, string.Empty);
                break;
            case Clearing.ClearFirstValue:
                profile.GetValue(ExifTag.Artist).Value = null;
                break;
        }

        byte[] saved = Save(profile, format, onFrame);

        Assert.False(Contains(saved, "Artist-"));
        ExifProfile loaded = LoadExif(saved);
        Assert.Equal("Canon", loaded.GetValue(ExifTag.Make)?.Value);
        Assert.DoesNotContain(loaded.Values, value => value.Tag == ExifTag.Artist);
    }

    [Theory]
    [MemberData(nameof(Saves))]
    public void Save_TagThatWasSet_HasOnlyTheNewValue(string format, bool onFrame)
    {
        ExifProfile profile = CreateProfile("Artist-1", "Artist-2", "abc", "Artist-3");

        profile.SetValue(ExifTag.Artist, "Jane");

        byte[] saved = Save(profile, format, onFrame);
        Assert.False(Contains(saved, "Artist-"));
        Assert.Equal("Jane", Assert.Single(LoadExif(saved).Values, value => value.Tag == ExifTag.Artist).GetValue());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void SaveAsTiff_TagRemovedFromOneFrame_StaysInTheOther(int frame)
    {
        using var image = new Image<Rgba32>(4, 4);
        image.Frames.CreateFrame();
        image.Frames[0].Metadata.ExifProfile = CreateProfile("Artist-1", "Artist-2");
        image.Frames[1].Metadata.ExifProfile = CreateProfile("Artist-1", "Artist-2");

        image.Frames[frame].Metadata.ExifProfile.RemoveValue(ExifTag.Artist);

        using var loaded = Image.Load<Rgba32>(Save(image, "tiff"));
        Assert.Null(loaded.Frames[frame].Metadata.ExifProfile.GetValue(ExifTag.Artist));
        Assert.Equal("Artist-1", loaded.Frames[1 - frame].Metadata.ExifProfile.GetValue(ExifTag.Artist)?.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RemoveValue_LeavesNoValueAndTellsWhetherThereWasOne(bool clone)
    {
        ExifProfile profile = CreateProfile("Artist-1", "Artist-2", "Artist-3");
        profile = clone ? profile.DeepClone() : profile;
        IReadOnlyList<IExifValue> values = profile.Values;

        Assert.True(profile.RemoveValue(ExifTag.Artist));
        Assert.False(profile.RemoveValue(ExifTag.Artist));
        Assert.False(profile.RemoveValue(ExifTag.Copyright));

        Assert.Null(profile.GetValue(ExifTag.Artist));
        Assert.Equal(ExifTag.Make, Assert.Single(profile.Values).Tag);
        Assert.Equal(ExifTag.Make, Assert.Single(values).Tag);
    }

    [Fact]
    public void RemoveValue_AfterOtherChanges_KeepsTheOtherValuesInOrder()
    {
        ExifProfile profile = CreateProfile("Artist-1", "Artist-2");

        profile.RemoveValue(ExifTag.Artist);
        profile.SetValue(ExifTag.Model, "EOS");
        profile.SetValue(ExifTag.Artist, "Jane");
        profile.SetValue(ExifTag.Software, "software");
        Assert.True(profile.RemoveValue(ExifTag.Model));
        Assert.True(profile.RemoveValue(ExifTag.Artist));
        profile.SetValue(ExifTag.Artist, "John");

        Assert.Equal(["Canon", "software", "John"], profile.Values.Select(value => (string)value.GetValue()));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(20, false)]
    [InlineData(20, true)]
    public void RemoveValue_SeveralTags_KeepsTheOtherValues(int repeats, bool readBetween)
    {
        var profile = new ExifProfile(
            Enumerable.Range(0, repeats * 4).Select(i => (IExifValue)new ExifShort((ExifTagValue)(0xE000 + (i % 4))) { Value = (ushort)i }).ToList(),
            Array.Empty<ExifTag>());

        foreach (int tag in new[] { 0xE002, 0xE000, 0xE003 })
        {
            Assert.True(profile.RemoveValue(new UnkownExifTag((ExifTagValue)tag)));
            if (readBetween)
            {
                Assert.DoesNotContain(profile.Values, value => (ushort)value.Tag == tag);
            }

            Assert.False(profile.RemoveValue(new UnkownExifTag((ExifTagValue)tag)));
        }

        Assert.Equal(Enumerable.Range(0, repeats).Select(i => (ushort)((i * 4) + 1)), profile.Values.Select(value => (ushort)value.GetValue()));
    }

    [Fact]
    public void SetValue_RepeatedTag_KeepsThePlaceOfTheFirstValue()
    {
        ExifProfile profile = CreateProfile("Artist-1", "Artist-2");

        profile.SetValue(ExifTag.Artist, null);

        Assert.Equal([null, "Canon"], profile.Values.Select(value => (string)value.GetValue()));
    }

    [Theory]
    [MemberData(nameof(Saves))]
    public void Save_FirstUserCommentSetToEmptyText_HasNoOtherUserComment(string format, bool onFrame)
    {
        ExifProfile profile = CreateProfileWithUserComments("Comment-1", "Comment-2");

        profile.GetValue(ExifTag.UserComment).Value = new EncodedString(string.Empty);

        byte[] saved = Save(profile, format, onFrame);
        Assert.False(Contains(saved, "Comment-"));
        Assert.DoesNotContain(LoadExif(saved).Values, value => value.Tag == ExifTag.UserComment && ((EncodedString)value.GetValue()).Text.Length > 0);
    }

    [Fact]
    public void ToByteArray_OnlyUserCommentIsEmptyText_StillHasIt()
    {
        var loaded = new ExifProfile(CreateProfileWithUserComments(string.Empty).ToByteArray());

        Assert.Equal(string.Empty, loaded.GetValue(ExifTag.UserComment)?.Value.Text);
    }

    // Reads used to finish the removals, so the first read after them made a new list.
    [Fact]
    public void Values_AfterRemovals_AreReadWithoutAnyWork()
    {
        ReadAfterRemovals();

        (long allocated, int count, ExifTag first) = ReadAfterRemovals();

        Assert.Equal(2, count);
        Assert.Equal(ExifTag.Make, first);
        Assert.Equal(0, allocated);

        static (long Allocated, int Count, ExifTag First) ReadAfterRemovals()
        {
            ExifProfile profile = CreateProfileOfSeveralTags();
            profile.RemoveValue(ExifTag.Artist);
            profile.RemoveValue(ExifTag.Copyright);

            long before = GC.GetAllocatedBytesForCurrentThread();
            int count = profile.Values.Count;
            ExifTag first = profile.Values[0].Tag;
            return (GC.GetAllocatedBytesForCurrentThread() - before, count, first);
        }
    }

    // A save in one thread could write the values that another thread had not finished removing.
    [Fact]
    public void ParallelReadsAndSaves_AfterRemovals_HaveNoRemovedValue()
    {
        const int Rounds = 20_000;
        const int Threads = 4;
        int leaks = 0;
        ExifProfile profile = null;
        using var start = new Barrier(Threads, _ =>
        {
            ExifProfile next = CreateProfileOfSeveralTags();
            next.RemoveValue(ExifTag.Artist);
            next.RemoveValue(ExifTag.Copyright);
            profile = next;
        });
        Exception[] errors = new Exception[Threads];
        Thread[] threads = Enumerable.Range(0, Threads).Select(index => new Thread(() => Run(index))).ToArray();

        Array.ForEach(threads, thread => thread.Start());
        Array.ForEach(threads, thread => thread.Join());

        Assert.All(errors, Assert.Null);
        Assert.Equal(0, leaks);

        void Run(int index)
        {
            try
            {
                for (int round = 0; round < Rounds; round++)
                {
                    start.SignalAndWait();
                    bool leaked = index % 2 == 0
                        ? profile.Values.Any(value => value.Tag == ExifTag.Artist || value.Tag == ExifTag.Copyright)
                        : Contains(profile.ToByteArray(), "secret");
                    if (leaked)
                    {
                        Interlocked.Increment(ref leaks);
                    }
                }
            }
            catch (Exception exception)
            {
                errors[index] = exception;
                start.RemoveParticipant();
            }
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void RemoveValueAndSetValue_AnyOrder_GiveTheValuesOfASimpleList(int seed)
    {
        ExifTag<ushort>[] tags =
        [
            ExifTag.Orientation, ExifTag.ResolutionUnit, ExifTag.Compression, ExifTag.PhotometricInterpretation,
            ExifTag.Thresholding, ExifTag.FillOrder, ExifTag.SamplesPerPixel, ExifTag.PlanarConfiguration,
        ];
        var random = new Random(seed);
        for (int profiles = 0; profiles < 50; profiles++)
        {
            List<(ExifTag<ushort> Tag, ushort Value)> expected = Enumerable.Range(0, random.Next(300))
                .Select(i => (tags[random.Next(tags.Length)], (ushort)i))
                .ToList();
            var source = expected.Select(entry => (IExifValue)new ExifShort(entry.Tag) { Value = entry.Value }).ToList();
            var profile = new ExifProfile(source, Array.Empty<ExifTag>());
            source.Clear();

            for (int change = 0; change < 20; change++)
            {
                ExifTag<ushort> tag = tags[random.Next(tags.Length)];
                int first = expected.FindIndex(entry => entry.Tag == tag);
                if (random.Next(2) == 0)
                {
                    Assert.Equal(first >= 0, profile.RemoveValue(tag));
                    expected.RemoveAll(entry => entry.Tag == tag);
                }
                else
                {
                    ushort value = (ushort)(1000 + change);
                    profile.SetValue(tag, value);
                    expected.RemoveAll(entry => entry.Tag == tag);
                    expected.Insert(first < 0 ? expected.Count : first, (tag, value));
                }

                Assert.Equal(expected.Select(entry => ((ExifTag)entry.Tag, entry.Value)), profile.Values.Select(value => (value.Tag, (ushort)value.GetValue())));
                Assert.Equal(expected.Count, profile.Values.Count);
            }
        }
    }

    [Fact]
    public void Values_ChangedThroughACast_Throws()
    {
        ExifProfile profile = CreateProfileOfSeveralTags();
        var values = (IList<IExifValue>)profile.Values;

        Assert.Throws<NotSupportedException>(() => values.RemoveAt(0));
        Assert.Throws<NotSupportedException>(() => values[0] = values[1]);
        Assert.Equal(4, profile.Values.Count);
    }

    [Fact]
    public void RemoveValue_Null_RemovesNothing()
    {
        var profile = new ExifProfile([new ExifShort(ExifTagValue.Unknown) { Value = 1 }], Array.Empty<ExifTag>());

        Assert.False(profile.RemoveValue(null));
        Assert.Null(profile.GetValue<ushort>(null));
        Assert.Single(profile.Values);
    }

    private static ExifProfile CreateProfileWithUserComments(params string[] texts)
    {
        List<IExifValue> values = texts
            .Select(text => (IExifValue)new ExifEncodedString(ExifTag.UserComment) { Value = new EncodedString(EncodedString.CharacterCode.ASCII, text) })
            .ToList();
        values.Add(new ExifString(ExifTag.Make) { Value = "Canon" });
        return new ExifProfile(values, Array.Empty<ExifTag>());
    }

    private static ExifProfile CreateProfileOfSeveralTags()
    {
        var profile = new ExifProfile();
        profile.SetValue(ExifTag.Artist, "secret-1");
        profile.SetValue(ExifTag.Make, "Canon");
        profile.SetValue(ExifTag.Copyright, "secret-2");
        profile.SetValue(ExifTag.Model, "EOS");
        return profile;
    }

    /// <summary>
    /// Creates a profile from the bytes of a file. The main directory has the first two texts, and the others are in the Exif directory.
    /// </summary>
    private static ExifProfile CreateProfile(params string[] artists)
    {
        // The writer chooses the directory by the tag, so the pointer and the second directory are made here.
        var main = artists.Take(2).Append("Canon").ToList();
        var exif = artists.Skip(2).ToList();
        int exifOffset = 8 + 2 + ((main.Count + 1) * 12) + 4;
        int dataOffset = exifOffset + 2 + (exif.Count * 12) + 4;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        using var data = new MemoryStream();

        writer.Write(Encoding.ASCII.GetBytes("II*\0"));
        writer.Write(8);
        writer.Write((ushort)(main.Count + 1));
        main.ForEach(WriteText);
        WriteEntry(ExifTagValue.SubIFDOffset, ExifDataType.Long, 1, BitConverter.GetBytes(exifOffset));
        writer.Write(0);
        writer.Write((ushort)exif.Count);
        exif.ForEach(WriteText);
        writer.Write(0);
        writer.Write(data.ToArray());
        return new ExifProfile(stream.ToArray());

        void WriteText(string text)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(text + '\0');
            byte[] field = bytes;
            if (bytes.Length > 4)
            {
                field = BitConverter.GetBytes(dataOffset + (int)data.Length);
                data.Write(bytes);
            }

            WriteEntry(text == "Canon" ? ExifTagValue.Make : ExifTagValue.Artist, ExifDataType.Ascii, bytes.Length, field);
        }

        void WriteEntry(ExifTagValue tag, ExifDataType type, int count, byte[] field)
        {
            writer.Write((ushort)tag);
            writer.Write((ushort)type);
            writer.Write(count);
            writer.Write(field);
        }
    }

    private static byte[] Save(ExifProfile profile, string format, bool onFrame)
    {
        using var image = new Image<Rgba32>(4, 4);
        if (onFrame)
        {
            image.Frames.RootFrame.Metadata.ExifProfile = profile;
        }
        else
        {
            image.Metadata.ExifProfile = profile;
        }

        return Save(image, format);
    }

    private static byte[] Save(Image image, string format)
    {
        using var stream = new MemoryStream();
        image.Save(stream, Encoders[format]);
        return stream.ToArray();
    }

    private static ExifProfile LoadExif(byte[] file)
    {
        using var image = Image.Load<Rgba32>(file);
        return image.Metadata.ExifProfile ?? image.Frames.RootFrame.Metadata.ExifProfile;
    }

    private static bool Contains(byte[] file, string text) => file.AsSpan().IndexOf(Encoding.ASCII.GetBytes(text)) >= 0;
}
