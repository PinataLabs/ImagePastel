// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using SharpFuzz;

namespace PinataLabs.ImagePastel.Fuzz;

/// <summary>
/// The libFuzzer harness for the JPEG 2000 decoder. <c>IMAGEPASTEL_FUZZ_TARGET</c> picks the target. With
/// <c>IMAGEPASTEL_FUZZ_REPLAY</c> set to a file or folder, it runs those inputs through the same target and groups the
/// failures, instead of fuzzing. <c>fuzz.ps1</c> drives both.
/// </summary>
internal static class Program
{
    public static int Main()
    {
        string target = Environment.GetEnvironmentVariable("IMAGEPASTEL_FUZZ_TARGET") ?? FuzzTargets.Codestream;
        if (!FuzzTargets.IsKnown(target))
        {
            Console.Error.WriteLine($"IMAGEPASTEL_FUZZ_TARGET must be one of: {string.Join(", ", FuzzTargets.All)}.");
            return 2;
        }

        string replay = Environment.GetEnvironmentVariable("IMAGEPASTEL_FUZZ_REPLAY");
        return string.IsNullOrWhiteSpace(replay) ? Fuzz(target) : Replay(target, replay);
    }

    // SharpFuzz instruments PinataLabs.ImagePastel.dll to report coverage into a buffer that Run allocates. Instrumented code
    // that runs before Run kills the process at startup, so Main must not reference the library, even through
    // inlining.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Fuzz(string target)
    {
        Fuzzer.LibFuzzer.Run(data => FuzzTargets.Run(target, data));
        return 0;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Replay(string target, string path)
    {
        string[] files = Directory.Exists(path) ? Directory.GetFiles(path).OrderBy(f => f, StringComparer.Ordinal).ToArray() : [path];
        if (files.Length == 0)
        {
            Console.Error.WriteLine($"No inputs found at {path}.");
            return 2;
        }

        Dictionary<string, int> outcomes = new(StringComparer.Ordinal);
        foreach (string file in files)
        {
            byte[] bytes = File.ReadAllBytes(file);
            string signature;
            try
            {
                string outcome = FuzzTargets.Run(target, bytes);
                signature = "no failure";
                Console.WriteLine($"{Path.GetFileName(file)}\t{bytes.Length} bytes\t{outcome}");
            }
            catch (Exception exception)
            {
                signature = Signature(exception);
                Console.WriteLine($"{Path.GetFileName(file)}\t{bytes.Length} bytes\t{exception.GetType().FullName}\t{exception.Message}");
                Console.WriteLine($"    {FirstLibraryFrame(exception)}");
            }

            outcomes[signature] = outcomes.GetValueOrDefault(signature) + 1;
        }

        Console.WriteLine();
        Console.WriteLine($"{files.Length} input(s), {outcomes.Count} distinct outcome(s):");
        foreach (KeyValuePair<string, int> outcome in outcomes.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            Console.WriteLine($"  {outcome.Key}  x{outcome.Value}");
        }

        return 0;
    }

    // The message carries input-derived text, so it would split one defect into many groups.
    private static string Signature(Exception exception) => $"{exception.GetType().FullName} {FirstLibraryFrame(exception)}";

    // The outermost frame in the library, as a precondition raised through a BCL helper puts the helper on top.
    private static string FirstLibraryFrame(Exception exception)
    {
        string[] frames = (exception.StackTrace ?? string.Empty).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
        return frames.FirstOrDefault(f => f.Contains("PinataLabs.ImagePastel.", StringComparison.Ordinal) && !f.Contains(".Fuzz.", StringComparison.Ordinal))
            ?? frames.FirstOrDefault()
            ?? "(no stack)";
    }
}
