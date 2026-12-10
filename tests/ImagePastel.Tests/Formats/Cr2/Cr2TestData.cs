// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;

namespace PinataLabs.ImagePastel.Tests.Formats.Cr2;

internal static class Cr2TestData
{
    public const string RequiredVariable = "CR2_CORPUS";

    public static bool IsRequired => Environment.GetEnvironmentVariable(RequiredVariable) == "1";

    public static string CacheDirectory => Path.Combine(TestEnvironment.SolutionDirectoryFullPath, "tests", "Images", "External", "Cr2", ".cache");
}
