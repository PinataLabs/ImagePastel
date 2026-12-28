// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Reflection;
using System.Runtime.Versioning;
using Xunit;

namespace PinataLabs.ImagePastel.Tests;

public class LibraryTargetFrameworkTests
{
    /// <summary>
    /// A test run with <c>-p:TestNetStandardLibrary=true</c> proves nothing if another build of the library loads.
    /// </summary>
    [Fact]
    public void TheLoadedLibraryIsTheBuildUnderTest()
    {
        string framework = typeof(Image).Assembly.GetCustomAttribute<TargetFrameworkAttribute>().FrameworkName;

#if NETSTANDARD_LIBRARY
        Assert.Equal(".NETStandard,Version=v2.1", framework);
#else
        Assert.Equal(typeof(LibraryTargetFrameworkTests).Assembly.GetCustomAttribute<TargetFrameworkAttribute>().FrameworkName, framework);
#endif
    }
}
