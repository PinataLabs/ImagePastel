// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;

namespace PinataLabs.ImagePastel.Formats.Ico;

/// <summary>
/// The file layout is described in "Icons" by John Hornick (Microsoft, 1995) and in Raymond Chen's series
/// "The evolution of the ICO file format" (2010).
/// </summary>
internal static class IcoConstants
{
    /// <summary>
    /// The length of the file header: a reserved zero, the file type and the entry count, 2 bytes each.
    /// </summary>
    public const int FileHeaderSize = 6;

    /// <summary>
    /// The length of the directory record of one entry.
    /// </summary>
    public const int DirectoryRecordSize = 16;

    /// <summary>
    /// The largest width and height that the directory can hold.
    /// </summary>
    public const int MaxSize = 256;

    /// <summary>
    /// The file type of an icon.
    /// </summary>
    public const ushort IconFileType = 1;

    /// <summary>
    /// The file type of a cursor.
    /// </summary>
    public const ushort CursorFileType = 2;

    /// <summary>
    /// The MIME types of an icon. The first is the one registered with IANA.
    /// </summary>
    public static readonly IEnumerable<string> IcoMimeTypes = new[] { "image/vnd.microsoft.icon", "image/x-icon" };

    /// <summary>
    /// The file extensions of an icon.
    /// </summary>
    public static readonly IEnumerable<string> IcoFileExtensions = new[] { "ico" };

    /// <summary>
    /// The MIME types of a cursor. None is registered with IANA.
    /// </summary>
    public static readonly IEnumerable<string> CurMimeTypes = new[] { "image/x-win-bitmap" };

    /// <summary>
    /// The file extensions of a cursor.
    /// </summary>
    public static readonly IEnumerable<string> CurFileExtensions = new[] { "cur" };
}
