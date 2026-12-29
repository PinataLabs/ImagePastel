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
/// The libFuzzer harness for the JPEG 2000, CR2, CR3, lossless JPEG and icon decoders. <c>IMAGEPASTEL_FUZZ_TARGET</c> picks the target. With
/// <c>IMAGEPASTEL_FUZZ_REPLAY</c> set to a file or folder, it runs those inputs through the same target and groups the
/// failures, instead of fuzzing. The arguments <c>seed-cr2</c>, <c>seed-cr2-fields</c>, <c>seed-cr3</c> and
/// <c>seed-ico</c> write the seeds of those targets. <c>fuzz.ps1</c> drives all of it.
/// </summary>
internal static class Program
{
    public static int Main(string[] args)
    {
        switch (args)
        {
            case ["seed-cr2", string samples, string corpus]:
                return SeedCr2(samples, corpus);
            case ["seed-cr2-fields", string corpus]:
                Cr2Patcher.WriteSeeds(corpus);
                return 0;
            case ["seed-ico", string corpus]:
                return SeedIco(corpus);
            case ["seed-cr3", string corpus, .. string[] samples] when samples.Length > 0:
                return SeedCr3(corpus, samples);
        }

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
    private static int SeedCr2(string samples, string corpus)
    {
        Cr2SeedGenerator.Write(samples, corpus);
        return 0;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SeedIco(string corpus)
    {
        IcoSeedGenerator.Write(corpus);
        return 0;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SeedCr3(string corpus, string[] samples)
    {
        Cr3SeedGenerator.Write(corpus, samples);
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
            if (target == FuzzTargets.Cr2Fields)
            {
                // The CR2 file that the input stands for, which is what a regression test needs. It is not written below the
                // folder of the input, because libFuzzer reads all folders in a corpus.
                string expanded = Path.GetDirectoryName(Path.GetFullPath(file)) + "-expanded";
                Directory.CreateDirectory(expanded);
                File.WriteAllBytes(Path.Combine(expanded, Path.GetFileName(file) + ".cr2"), Cr2Patcher.Apply(bytes));
            }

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

    private static string Signature(Exception exception) => $"{exception.GetType().FullName} {FirstLibraryFrame(exception)}";

    private static string FirstLibraryFrame(Exception exception)
    {
        string[] frames = (exception.StackTrace ?? string.Empty).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
        return frames.FirstOrDefault(f => f.Contains("PinataLabs.ImagePastel.", StringComparison.Ordinal) && !f.Contains(".Fuzz.", StringComparison.Ordinal))
            ?? frames.FirstOrDefault()
            ?? "(no stack)";
    }
}
