// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

internal static class Cr2Samples
{
    /// <summary>Names a directory of extra CR2 files to test with, for a developer's machine.</summary>
    public const string DirectoryVariable = "CR2_SAMPLE_DIR";

    public static string CommittedDirectory => Path.Combine(TestEnvironment.InputImagesDirectoryFullPath, "Cr2");

    public static IReadOnlyList<string> Find()
    {
        var directories = new List<string> { CommittedDirectory };
        string extra = Environment.GetEnvironmentVariable(DirectoryVariable);
        if (!string.IsNullOrEmpty(extra))
        {
            directories.Add(extra);
        }

        return directories
            .Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, "*.cr2", SearchOption.AllDirectories))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}
